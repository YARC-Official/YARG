using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.ListMenu;
using YARG.Menu.Navigation;
using YARG.Settings;
using YARG.Venue.Characters;
using YARG.Venue.Instruments;

namespace YARG.Menu.Content.InstrumentSelect
{
    public class InstrumentSelectMenu : ListMenu<InstrumentViewType, InstrumentView>
    {
        private const int PREVIEW_LOAD_DEBOUNCE_MILLISECONDS = 120;

        [SerializeField]
        private InstrumentPreviewPanel _previewPanel;
        [SerializeField]
        private Transform _previewWorldContainer;
        [SerializeField]
        private InstrumentPreviewWorld _previewWorldPrefab;
        [SerializeField]
        private InstrumentAssignPopupMenu _assignPopup;

        [Space]
        [SerializeField]
        private GameObject _bannerContainer;
        [SerializeField]
        private TextMeshProUGUI _bannerText;
        [SerializeField]
        private GameObject _emptyStateContainer;
        [SerializeField]
        private ColoredButton _emptyStateOpenFolderButton;

        private readonly List<InstrumentDescriptor> _allInstruments = new();

        private CancellationTokenSource _lifecycleCts;
        private CancellationTokenSource _previewCts;
        private InstrumentPreviewWorld   _previewWorld;
        private InstrumentDescriptor     _previewDescriptor;
        private bool                     _schemePushed;
        private bool                     _refreshOnFocus;
        private int                      _loadGeneration;
        private int                      _previewGeneration;

        protected override int ExtraListViewPadding => 10;

        protected override void Awake()
        {
            base.Awake();

            if (_emptyStateOpenFolderButton != null)
            {
                _emptyStateOpenFolderButton.OnClick.AddListener(OpenInstrumentFolder);
            }

            if (_assignPopup != null)
            {
                _assignPopup.Changed += OnAssignmentChanged;
                _assignPopup.Closed += OnAssignmentChanged;
            }
        }

        protected override void OnEnable()
        {
            base.OnEnable();

            _allInstruments.Clear();
            RequestViewListUpdate();

            UpdateNavigationScheme();

            _lifecycleCts = new CancellationTokenSource();

            // The list reload can complete synchronously (no remote content), and it asks for a preview as soon as it
            // has a selection, so the world has to exist first
            CreatePreviewWorld();
            ReloadInstrumentsAsync().Forget();
        }

        protected override void OnDisable()
        {
            base.OnDisable();

            CancelLifecycle();
            CancelPreview();
            DestroyPreviewWorld();
            _previewDescriptor = null;
            CloseAssignPopup();
            PopNavigationScheme();

            if (_previewPanel != null)
            {
                _previewPanel.Clear();
            }
        }

        private void OnDestroy()
        {
            if (_emptyStateOpenFolderButton != null)
            {
                _emptyStateOpenFolderButton.OnClick.RemoveListener(OpenInstrumentFolder);
            }

            if (_assignPopup != null)
            {
                _assignPopup.Changed -= OnAssignmentChanged;
                _assignPopup.Closed -= OnAssignmentChanged;
            }

            CancelLifecycle();
            CancelPreview();
            DestroyPreviewWorld();
            PopNavigationScheme();
        }

        protected override void OnSelectedIndexChanged()
        {
            base.OnSelectedIndexChanged();

            UpdatePreview();
            UpdateNavigationScheme();
        }

        protected override List<InstrumentViewType> CreateViewList()
        {
            var viewList = new List<InstrumentViewType>();

            foreach (var role in InstrumentRegistry.SELECTABLE_ROLES)
            {
                bool headerAdded = false;
                foreach (var instrument in _allInstruments)
                {
                    if (instrument.Role != role)
                    {
                        continue;
                    }

                    if (!headerAdded)
                    {
                        viewList.Add(new InstrumentHeaderViewType(InstrumentHeaderViewType.GetRoleTitle(role)));
                        headerAdded = true;
                    }

                    viewList.Add(new InstrumentViewType(instrument, GetPinState(instrument, role), OnRowClicked));
                }
            }

            return viewList;
        }

        /// <summary>
        /// Filled pin when the instrument is the global assignment for the role, outline pin when only profiles hold
        /// it, no pin when it applies to nobody. Mirrors the venue menu's pinned-venue indicator.
        /// </summary>
        private static InstrumentPinState GetPinState(InstrumentDescriptor instrument,
            VenueCharacter.CharacterType role)
        {
            if (InstrumentRegistry.IsHeldByGlobal(instrument.Info, role))
            {
                return InstrumentPinState.Global;
            }

            return InstrumentRegistry.GetPlayersHolding(instrument.Info, role).Count > 0
                ? InstrumentPinState.Profile
                : InstrumentPinState.None;
        }

        private async UniTaskVoid ReloadInstrumentsAsync()
        {
            var cts = _lifecycleCts;
            if (cts == null)
            {
                return;
            }

            int generation = ++_loadGeneration;

            List<InstrumentDescriptor> local = null;
            List<InstrumentDescriptor> remote = null;
            try
            {
                local = InstrumentRegistry.GetLocalInstruments();
                remote = await InstrumentRegistry.GetAddressableInstrumentsAsync();
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to load instruments for the Instrument Select menu.");
            }

            // The menu was closed, or a newer load took over while this one was in flight
            if (cts.IsCancellationRequested || generation != _loadGeneration)
            {
                return;
            }

            _allInstruments.Clear();

            if (local != null)
            {
                _allInstruments.AddRange(local);
            }

            if (remote != null)
            {
                _allInstruments.AddRange(remote);
            }

            RefreshInstruments(false);
        }

        private void RefreshInstruments(bool preserveSelection)
        {
            var previous = preserveSelection ? CurrentSelection?.Descriptor : null;

            RequestViewListUpdate();

            if (previous == null || !SetIndexTo(view => ReferenceEquals(view.Descriptor, previous)))
            {
                // A filter change or a refresh must never leave a header selected
                if (!SetIndexTo(view => view.IsSelectable))
                {
                    SelectedIndex = 0;
                }
            }

            UpdateBanner();
            UpdateEmptyState();
            UpdatePreview();
            UpdateNavigationScheme();
        }

        private void OnRowClicked(InstrumentDescriptor instrument)
        {
            SetIndexTo(view => ReferenceEquals(view.Descriptor, instrument));
        }

        private void UpdateBanner()
        {
            string bannerKey = InstrumentRegistry.CanUseRemoteInstruments()
                ? null
                : "Menu.Content.InstrumentSelect.Banners.RemoteDisabled";

            _bannerContainer.SetActive(bannerKey != null);
            if (bannerKey != null)
            {
                _bannerText.text = Localize.Key(bannerKey);
            }
        }

        private void UpdateEmptyState()
        {
            _emptyStateContainer.SetActive(_allInstruments.Count == 0);
        }

        private void UpdatePreview()
        {
            var descriptor = CurrentSelection?.Descriptor;

            // Don't rebuild the preview if the selection didn't change
            if (ReferenceEquals(descriptor, _previewDescriptor))
            {
                return;
            }

            CancelPreview();
            _previewGeneration++;
            _previewDescriptor = descriptor;

            _previewWorld?.Teardown();

            if (_previewPanel == null)
            {
                return;
            }

            if (descriptor == null)
            {
                _previewPanel.Clear();
                return;
            }

            _previewPanel.ShowLoading(descriptor);

            var cts = new CancellationTokenSource();
            _previewCts = cts;
            BuildPreviewAsync(descriptor, _previewGeneration, cts).Forget();
        }

        private async UniTaskVoid BuildPreviewAsync(InstrumentDescriptor descriptor, int generation,
            CancellationTokenSource cts)
        {
            try
            {
                await UniTask.Delay(PREVIEW_LOAD_DEBOUNCE_MILLISECONDS, cancellationToken: cts.Token);
                await UniTask.DelayFrame(2, cancellationToken: cts.Token);

                if (generation != _previewGeneration)
                {
                    return;
                }

                var world = _previewWorld;
                if (world == null)
                {
                    // Nothing is showing, so let the next request try again
                    _previewDescriptor = null;
                    return;
                }

                string error = await world.ShowAsync(descriptor,
                    _previewPanel != null ? _previewPanel.PreviewAspect : 16f / 9f, cts.Token);

                if (cts.IsCancellationRequested || generation != _previewGeneration)
                {
                    return;
                }

                _previewPanel?.Show(descriptor, error);
            }
            catch (OperationCanceledException)
            {
                // Selection changed or the menu closed while the preview was being built
            }
        }

        /// <summary>
        /// Moves the selection one row in <paramref name="direction"/>, skipping the role headers. The list's own setter
        /// cannot do that when walking up to index 0, so a header would stay selected.
        /// </summary>
        private void StepSelection(int direction, bool wrap)
        {
            var viewList = ViewList;
            int count = viewList?.Count ?? 0;
            if (count == 0)
            {
                return;
            }

            SetWrapAroundState(wrap);
            wrap &= SettingsManager.Settings.WrapAroundNavigation.Value;

            int index = SelectedIndex;
            for (int step = 0; step < count; step++)
            {
                index += direction;

                if (index < 0 || index >= count)
                {
                    if (!wrap)
                    {
                        return;
                    }

                    index = (index + count) % count;
                }

                if (viewList[index].IsSelectable)
                {
                    SelectedIndex = index;
                    return;
                }
            }
        }

        private void UpdateNavigationScheme()
        {
            if (!isActiveAndEnabled)
            {
                return;
            }

            // The popup owns the scheme while it is open
            if (_assignPopup != null && _assignPopup.IsOpen)
            {
                return;
            }

            PopNavigationScheme();

            var navigator = Navigator.Instance;
            if (navigator == null)
            {
                return;
            }

            var entries = new List<NavigationScheme.Entry>
            {
                new(MenuAction.Up, "Menu.Common.Up", ctx => StepSelection(-1, !ctx.IsRepeat)),
                new(MenuAction.Down, "Menu.Common.Down", ctx => StepSelection(1, !ctx.IsRepeat)),
            };

            var selected = CurrentSelection?.Descriptor;
            if (selected != null)
            {
                entries.Add(new NavigationScheme.Entry(MenuAction.Green,
                    "Menu.Content.InstrumentSelect.Actions.Assign", AssignSelected));

                // Nothing to unset: omit the action rather than opening an empty popup
                if (InstrumentRegistry.CanUnset(selected.Info, selected.Role))
                {
                    entries.Add(new NavigationScheme.Entry(MenuAction.Orange,
                        "Menu.Content.InstrumentSelect.Actions.Unset", UnsetSelected));
                }
            }
            entries.Add(new NavigationScheme.Entry(MenuAction.Yellow,
                "Menu.Content.InstrumentSelect.Actions.OpenFolder", OpenInstrumentFolder));
            entries.Add(new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Back));

            _ = navigator.PushScheme(new NavigationScheme(entries, true));
            _schemePushed = true;
        }

        private void PopNavigationScheme()
        {
            if (!_schemePushed)
            {
                return;
            }

            _schemePushed = false;
            Navigator.Instance?.PopScheme();
        }

        private void AssignSelected()
        {
            var descriptor = CurrentSelection?.Descriptor;
            if (descriptor == null || _assignPopup == null)
            {
                return;
            }

            _assignPopup.OpenAssign(descriptor);
        }

        private void UnsetSelected()
        {
            var descriptor = CurrentSelection?.Descriptor;
            if (descriptor == null || _assignPopup == null)
            {
                return;
            }

            _assignPopup.OpenUnset(descriptor);
        }

        private void OnAssignmentChanged()
        {
            RefreshInstruments(true);
        }

        private void OpenInstrumentFolder()
        {
            FileExplorerHelper.OpenFolder(InstrumentRegistry.InstrumentFolder);

            // Picking up newly dropped files must not require leaving and re-entering the menu
            _refreshOnFocus = true;
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus || !_refreshOnFocus || !isActiveAndEnabled)
            {
                return;
            }

            _refreshOnFocus = false;
            ReloadInstrumentsAsync().Forget();
        }

        private void Back()
        {
            MenuManager.Instance.PopMenu();
        }

        private void CreatePreviewWorld()
        {
            if (_previewWorldContainer == null || _previewWorldPrefab == null)
            {
                return;
            }

            _previewWorld = Instantiate(_previewWorldPrefab, _previewWorldContainer);
            _previewWorld.Initialize();

            _previewPanel?.BindTexture();
        }

        private void DestroyPreviewWorld()
        {
            if (_previewWorld == null)
            {
                return;
            }

            Destroy(_previewWorld.gameObject);
            _previewWorld = null;
        }

        private void CloseAssignPopup()
        {
            if (_assignPopup != null && _assignPopup.IsOpen)
            {
                _assignPopup.Close();
            }
        }

        private void CancelLifecycle()
        {
            if (_lifecycleCts == null)
            {
                return;
            }

            _lifecycleCts.Cancel();
            _lifecycleCts.Dispose();
            _lifecycleCts = null;
        }

        private void CancelPreview()
        {
            if (_previewCts == null)
            {
                return;
            }

            _previewCts.Cancel();
            _previewCts.Dispose();
            _previewCts = null;
        }
    }
}
