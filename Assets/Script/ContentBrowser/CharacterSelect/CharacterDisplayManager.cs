using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UniVRM10;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Settings;
using YARG.Settings.Customization;
using YARG.Venue.Characters;

namespace YARG.ContentBrowser.CharacterSelect
{
    public class CharacterDisplayManager : MonoBehaviour
    {
        [SerializeField]
        private GameObject _displayPrefab;
        [SerializeField]
        private CharacterSelectPopupMenu _assignPopup;
        [SerializeField]
        private CharacterSelectChrome _chrome;
        [SerializeField]
        private TextMeshPro _characterName;
        [SerializeField]
        private TextMeshPro _characterCredits;

        [Header("Lights")]
        [SerializeField]
        private Light _spotlight;
        [SerializeField]
        private Light _leftLight;
        [SerializeField]
        private Light _rightLight;

        [Header("Locations")]
        [SerializeField]
        private Transform _selectedLocation;
        [SerializeField]
        private Transform _leftLocation;
        [SerializeField]
        private Transform _rightLocation;
        [SerializeField]
        private Transform _hiddenLocation;

        // We will have up to 3 characters displayed at once, plus one hidden
        private readonly Podium[] _podiums = new Podium[4];

        private GameObject _instance;

        private const float SPOTLIGHT_INTENSITY = 15.0f;

        public class CharacterInfo
        {
            public GameObject Prefab;
            public string     Name;
            public string     Author;
            public string     Identifier;
            public bool       IsAddressable;
            public AsyncOperationHandle<GameObject> Handle;
        }

        private enum SlotState
        {
            Pending,
            Loaded,
            Failed,
        }

        // A position in the carousel. Slots are created up front in a deterministic order so
        // that the order of finished loads can never reorder the carousel.
        private sealed class CharacterSlot
        {
            public SlotState State = SlotState.Pending;
            public CharacterInfo Info;
        }

        private readonly List<CharacterSlot> _slots = new();
        private int _currentCharacterIndex = 0;

        private bool _loadingFinished = false;
        private bool _loadingOverlayDismissed = false;
        private bool _isWaitingForSlot = false;

        // The character currently at the front of the carousel
        private CharacterInfo _primaryCharacter;

        // The currently selected character
        private CharacterInfo _selectedCharacter;

        // The band slot that Select/Unselect/IsSelected operate on
        private static VenueCharacter.CharacterType _selectedSlot = VenueCharacter.CharacterType.Vocals;
        private static readonly VenueCharacter.CharacterType[] SlotOrder =
        {
            VenueCharacter.CharacterType.Vocals,
            VenueCharacter.CharacterType.Guitar,
            VenueCharacter.CharacterType.Bass,
            VenueCharacter.CharacterType.Drums,
            VenueCharacter.CharacterType.Keys,
        };

        public static VenueCharacter.CharacterType SelectedSlot => _selectedSlot;

        // Rotation stuffs
        private const float MOVE_DURATION = 0.8f;
        private       float _currentAngle = 0f;
        private       Tween _rotationTween;
        private bool  _schemePushed;

        private void Awake()
        {
            _chrome.BackRequested += Exit;
        }

        // Start is called once before the first execution of Update after the MonoBehaviour is created
        private async UniTaskVoid Start()
        {
            // Clear text until we have a character
            _characterName.text = string.Empty;
            _characterCredits.text = string.Empty;

            var loading = new LoadingContext();
            loading.SetLoadingText("Loading characters...");

            // Kick off background loading and wait until either everything is loaded, or the
            // slots we are about to display are. The remaining slots keep loading in the background.
            var cts = this.GetCancellationTokenOnDestroy();
            _ = LoadAllCharacters(loading, cts);
            try
            {
                await UniTask.WaitUntil(AreInitialSlotsReady, cancellationToken: cts);
            }
            finally
            {
                _loadingOverlayDismissed = true;
                loading.Dispose();
            }

            // Set a navigation scheme
            if (_slots.Count > 0)
            {
                PushNavigationScheme(new NavigationScheme(new()
                {
                    new NavigationScheme.Entry(MenuAction.Green,
                        "Menu.Content.CharacterSelect.Assign", OpenAssignPopup),
                    new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Exit),
                    new NavigationScheme.Entry(MenuAction.Left, "Menu.Common.Scroll", Left),
                    new NavigationScheme.Entry(MenuAction.Right, "Menu.Common.Scroll", Right),
                }, true));
            }
            else
            {
                PushNavigationScheme(new NavigationScheme(new()
                {
                    new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Exit),
                }, true));
                _characterName.SetText(Localize.Key("Menu.Content.CharacterSelect.NoCharacters"));
                _characterCredits.SetText(Localize.Key("Menu.Content.CharacterSelect.NoCharactersSubtext"));
            }

            // Instantiate all CharacterDisplays first, then assign them front-first so that the
            // layout matches the rotation direction (Left = +1, Right = -1):
            // index 0 (Left)  = _currentCharacterIndex + 1 (wrapping if necessary)
            // index 1 (Front) = _currentCharacterIndex
            // index 2 (Right) = _currentCharacterIndex - 1 (wrapping if necessary)
            // index 3 (Hidden) is left empty and is only populated while rotating
            for (int i = 0; i < _podiums.Length; i++)
            {
                var instance = Instantiate(_displayPrefab, GetDisplayLocation(i));
                _podiums[i] = instance.GetComponent<Podium>();
            }

            var assignedCharacters = new HashSet<CharacterInfo>();
            _podiums[1].SetCharacter(GetUniqueCharacterInfo(0, assignedCharacters));
            _podiums[0].SetCharacter(GetUniqueCharacterInfo(1, assignedCharacters));
            _podiums[2].SetCharacter(GetUniqueCharacterInfo(-1, assignedCharacters));

            _podiums[3].gameObject.SetActive(false);

            UpdatePrimaryCharacter();
        }

        private bool AreInitialSlotsReady()
        {
            if (_loadingFinished)
            {
                return true;
            }

            int count = _slots.Count;
            if (count < 5)
            {
                return false;
            }

            // The front podium and its direct neighbours, plus the first hidden candidates
            return _slots[0].State == SlotState.Loaded
                && _slots[1].State == SlotState.Loaded
                && _slots[2].State == SlotState.Loaded
                && _slots[count - 2].State == SlotState.Loaded
                && _slots[count - 1].State == SlotState.Loaded;
        }

        private void UpdateNavigationScheme()
        {
            if (_slots.Count == 0 || _spotlight == null || _podiums[1] == null)
            {
                return;
            }

            PopNavigationScheme();

            var assignEntry = new NavigationScheme.Entry(MenuAction.Green,
                "Menu.Content.CharacterSelect.Assign", OpenAssignPopup);
            var unhideEntry = new NavigationScheme.Entry(MenuAction.Orange, "Menu.Content.CharacterSelect.Unhide", Unhide);
            var hideEntry = new NavigationScheme.Entry(MenuAction.Orange, "Menu.Content.CharacterSelect.Hide", Hide);
            var unsetEntry = new NavigationScheme.Entry(MenuAction.Orange, "Menu.Content.CharacterSelect.Unset", OpenUnsetPopup);

            var navigationEntries = new List<NavigationScheme.Entry>
            {
                new (MenuAction.Red, "Menu.Common.Back", Exit),
                new (MenuAction.Left, "Menu.Common.Scroll", Left),
                new (MenuAction.Right, "Menu.Common.Scroll", Right),
            };

            if (_primaryCharacter != null && _assignPopup != null)
            {
                // TODO: When we have compatibility requirements, re-enable this guard together with the filter in CharacterSelectPopupMenu.
                // if (CanSelectForSlot(_primaryCharacter, _selectedSlot))
                navigationEntries.Insert(0, assignEntry);

                // Secondary action goes right after Back
                var secondaryIndex = navigationEntries.Count - 2;

                if (IsSelected(_primaryCharacter))
                {
                    navigationEntries.Insert(secondaryIndex, unsetEntry);
                }
                else if (IsHidden(_primaryCharacter))
                {
                    navigationEntries.Insert(secondaryIndex, unhideEntry);
                }
                else if (_primaryCharacter.IsAddressable)
                {
                    navigationEntries.Insert(secondaryIndex, hideEntry);
                }
            }

            PushNavigationScheme(new NavigationScheme(navigationEntries, true));
        }

        private void PushNavigationScheme(NavigationScheme scheme)
        {
            _ = Navigator.Instance.PushScheme(scheme);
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

        private Transform GetDisplayLocation(int index)
        {
            return index switch
            {
                0 => _leftLocation,
                1 => _selectedLocation,
                2 => _rightLocation,
                3 => _hiddenLocation,
                _ => throw new ArgumentOutOfRangeException(nameof(index), index, null)
            };
        }

        private CharacterInfo GetUniqueCharacterInfo(int offset, HashSet<CharacterInfo> assigned)
        {
            var characterInfo = GetCharacterInfo(offset);
            if (characterInfo == null || !assigned.Add(characterInfo))
            {
                return null;
            }

            return characterInfo;
        }

        private CharacterInfo GetCharacterInfo(int offset)
        {
            if (_slots.Count == 0)
            {
                return null;
            }

            var index = WrapCharacterIndex(_currentCharacterIndex + offset);
            if (index >= _slots.Count || _slots[index].State != SlotState.Loaded)
            {
                return null;
            }

            return _slots[index].Info;
        }

        private int WrapCharacterIndex(int index)
        {
            int count = _slots.Count;
            if (count == 0)
            {
                return 0;
            }

            return ((index % count) + count) % count;
        }

        private void UpdatePrimaryCharacter()
        {
            if (_slots.Count == 0)
            {
                return;
            }

            var selectedPodium = _podiums[1];

            if (selectedPodium == null || selectedPodium.CharacterInfo == null)
            {
                // An empty podium is in front, so nothing can be confirmed/hidden/unselected
                _primaryCharacter = null;
                _characterName.SetText(string.Empty);
                _characterCredits.SetText(string.Empty);
                _spotlight.color = GetSelectionLightColor(null);

                UpdateNavigationScheme();
                return;
            }

            _primaryCharacter = selectedPodium.CharacterInfo;
            _characterName.SetText(selectedPodium.Name);
            _characterCredits.SetText(selectedPodium.Credits);

            _spotlight.color = GetSelectionLightColor(_primaryCharacter);

            UpdateNavigationScheme();
        }

        /// <summary>
        /// Changes which band slot the character select screen assigns characters to.
        /// </summary>
        public void SetSelectedSlot(VenueCharacter.CharacterType slot)
        {
            if (_selectedSlot == slot)
            {
                return;
            }

            _selectedSlot = slot;
            RefreshSelectionLights();
            UpdateNavigationScheme();
        }

        /// <summary>
        /// Cycles to the next (or previous) band slot.
        /// </summary>
        public void CycleSelectedSlot(bool forward = true)
        {
            var index = Array.IndexOf(SlotOrder, _selectedSlot);
            if (index < 0)
            {
                index = 0;
            }

            index = (index + (forward ? 1 : SlotOrder.Length - 1)) % SlotOrder.Length;
            SetSelectedSlot(SlotOrder[index]);
        }

        private void RefreshSelectionLights()
        {
            if (_slots.Count == 0 || _spotlight == null || _podiums[1] == null)
            {
                return;
            }

            foreach (var podium in _podiums)
            {
                if (podium == null || podium.CharacterInfo == null)
                {
                    continue;
                }

                podium.SetLightColor(GetSelectionLightColor(podium.CharacterInfo), 0f);
            }

            _spotlight.color = GetSelectionLightColor(_primaryCharacter);
        }

        /// <summary>
        /// Role-agnostic characters can fill any slot, but characters with bespoke animations only fit their baked type.
        /// </summary>
        public static bool CanSelectForSlot(CharacterInfo characterInfo, VenueCharacter.CharacterType slot)
        {
            if (characterInfo == null)
            {
                return false;
            }

            if (characterInfo.Prefab == null)
            {
                return true;
            }

            var venueCharacter = characterInfo.Prefab.GetComponent<VenueCharacter>();
            if (venueCharacter is VRMCharacter { UseCustomAnimations: true })
            {
                return venueCharacter.Type == slot;
            }

            return true;
        }

        public CharacterInfo PrimaryCharacter => _primaryCharacter;

        public static bool IsSlotOccupied(VenueCharacter.CharacterType slot)
        {
            return IsGlobalSlotOccupied(slot)
                || ProfileCustomization.GetCharacterForSlot(slot) != null;
        }

        public static bool IsGlobalSlotOccupied(VenueCharacter.CharacterType slot)
        {
            return SettingsManager.Settings.CustomCharacters.ContainsKey(slot);
        }

        public static bool IsAssignedToAnyPlayer(CharacterInfo characterInfo)
        {
            return GetPlayersWithCharacter(characterInfo).Count > 0;
        }

        /// <summary>
        /// The connected players that currently have the given character assigned.
        /// </summary>
        public static List<YargPlayer> GetPlayersWithCharacter(CharacterInfo characterInfo)
        {
            var players = new List<YargPlayer>();
            if (characterInfo == null)
            {
                return players;
            }

            foreach (var player in ProfileCustomization.GetAssignablePlayers())
            {
                if (ProfileCustomization.GetCharacter(player.Profile) is { } playerInfo &&
                    playerInfo.Identifier == characterInfo.Identifier)
                {
                    players.Add(player);
                }
            }

            return players;
        }

        /// <summary>
        /// Re-pushes the character select navigation scheme after a popup consumed it.
        /// </summary>
        public void RefreshNavigationSchemeAfterPopup()
        {
            UpdateNavigationScheme();
        }

        private void OpenAssignPopup()
        {
            if (_primaryCharacter == null || _assignPopup == null)
            {
                return;
            }

            _assignPopup.OpenAssign();
        }

        /// <summary>
        /// Assigns the character currently on the front podium to the given band slot.
        /// </summary>
        public void AssignToSlot(VenueCharacter.CharacterType slot)
        {
            if (_primaryCharacter == null)
            {
                return;
            }

            // Slot compatibility is intentionally not enforced while non-native assignments
            // are being tested. Re-enable this together with the popup's filter.
            //
            // if (!CanSelectForSlot(_primaryCharacter, slot))
            // {
            //     YargLogger.LogFormatWarning("Character {0} cannot be assigned to the {1} slot",
            //         _primaryCharacter.Name, slot);
            //     return;
            // }

            _selectedSlot = slot;

            var characterInfo = GetPrimaryCharacterInfo();

            if (SettingsManager.Settings.HiddenCharacters.Contains(characterInfo))
            {
                SettingsManager.Settings.HiddenCharacters.Remove(characterInfo);
            }

            SettingsManager.Settings.CustomCharacters[slot] = characterInfo;

            FlashAssigned();

            ToastManager.ToastSuccess(Localize.KeyFormat("Menu.Content.CharacterSelect.AssignedToSlot",
                slot.ToLocalizedName()));
        }

        /// <summary>
        /// Assigns the character currently on the front podium to a connected player's profile.
        /// </summary>
        public void AssignToPlayer(YargPlayer player)
        {
            if (_primaryCharacter == null || player == null)
            {
                return;
            }

            var characterInfo = GetPrimaryCharacterInfo();

            if (SettingsManager.Settings.HiddenCharacters.Contains(characterInfo))
            {
                SettingsManager.Settings.HiddenCharacters.Remove(characterInfo);
            }

            ProfileCustomization.SetCharacter(player.Profile, characterInfo);

            FlashAssigned();

            ToastManager.ToastSuccess(Localize.KeyFormat("Menu.Content.CharacterSelect.AssignedToPlayer",
                player.Profile.Name));
        }

        private CustomCharacterInfo GetPrimaryCharacterInfo()
        {
            return new CustomCharacterInfo
            {
                Source = _primaryCharacter.IsAddressable
                    ? CustomCharacterSource.Addressable
                    : CustomCharacterSource.File,
                Identifier = _primaryCharacter.Identifier,
            };
        }

        // Turn the spotlight gold or something
        private void FlashAssigned()
        {
            _spotlight.DOColor(Color.gold, MOVE_DURATION * 0.333f);
            _podiums[1].SetLightColor(Color.gold, MOVE_DURATION * 0.333f);

            for (var i = 0; i < _podiums.Length; i++)
            {
                var podium = _podiums[i];
                if (i != 1 && podium.Light.color == Color.gold)
                {
                    podium.SetLightColor(Color.white, MOVE_DURATION * 0.333f);
                }
            }
        }

        /// <summary>
        /// Clears the given band slot's character.
        /// </summary>
        public void UnsetGlobal(VenueCharacter.CharacterType slot)
        {
            SettingsManager.Settings.CustomCharacters.Remove(slot);

            RefreshSelectionLights();

            ToastManager.ToastSuccess(Localize.KeyFormat("Menu.Content.CharacterSelect.UnsetGlobal",
                slot.ToLocalizedName()));
        }

        /// <summary>
        /// Clears a connected player's custom character.
        /// </summary>
        public void UnsetPlayer(YargPlayer player)
        {
            if (player == null)
            {
                return;
            }

            ProfileCustomization.SetCharacter(player.Profile, null);

            RefreshSelectionLights();

            ToastManager.ToastSuccess(Localize.KeyFormat("Menu.Content.CharacterSelect.UnsetPlayer",
                player.Profile.Name));
        }

        private void OpenUnsetPopup()
        {
            if (_assignPopup == null)
            {
                return;
            }

            if (!IsSelected(_primaryCharacter))
            {
                ToastManager.ToastInformation(Localize.Key("Menu.Content.CharacterSelect.NothingToUnset"));
                return;
            }

            _assignPopup.OpenUnset();
        }

        private void Hide()
        {
            if (_primaryCharacter == null)
            {
                return;
            }

            var characterInfo = new CustomCharacterInfo
            {
                Source = _primaryCharacter.IsAddressable
                    ? CustomCharacterSource.Addressable
                    : CustomCharacterSource.File,
                Identifier = _primaryCharacter.Identifier,
            };

            if (!SettingsManager.Settings.HiddenCharacters.Contains(characterInfo))
            {
                SettingsManager.Settings.HiddenCharacters.Add(characterInfo);
            }

            _spotlight.DOColor(Color.darkRed, MOVE_DURATION * 0.333f);
            _podiums[1].SetLightColor(Color.darkRed, MOVE_DURATION * 0.333f);

            UpdateNavigationScheme();
        }

        private void Unhide()
        {
            if (_primaryCharacter == null)
            {
                return;
            }

            var characterInfo = new CustomCharacterInfo
            {
                Source = _primaryCharacter.IsAddressable
                    ? CustomCharacterSource.Addressable
                    : CustomCharacterSource.File,
                Identifier = _primaryCharacter.Identifier,
            };

            if (SettingsManager.Settings.HiddenCharacters.Contains(characterInfo))
            {
                SettingsManager.Settings.HiddenCharacters.Remove(characterInfo);
            }

            _spotlight.DOColor(Color.white, MOVE_DURATION * 0.333f);
            _podiums[1].SetLightColor(Color.white, MOVE_DURATION * 0.333f);

            UpdateNavigationScheme();
        }

        private void Right()
        {
            RotateStepAsync(false).Forget();
        }

        private void Left()
        {
            RotateStepAsync(true).Forget();
        }

        private async UniTaskVoid RotateStepAsync(bool clockwise)
        {
            if (_slots.Count == 0 || _isWaitingForSlot || (_rotationTween != null && _rotationTween.IsPlaying()))
            {
                return;
            }

            var step = clockwise ? 1 : -1;
            var hiddenIndex = -1;

            if (_slots.Count >= _podiums.Length)
            {
                var ct = this.GetCancellationTokenOnDestroy();

                _isWaitingForSlot = true;
                try
                {
                    while (_slots.Count >= _podiums.Length)
                    {
                        var slotIndex = WrapCharacterIndex(_currentCharacterIndex + (step * 2));
                        var slot = _slots[slotIndex];

                        if (slot.State == SlotState.Loaded)
                        {
                            hiddenIndex = slotIndex;
                            break;
                        }

                        // The user scrolled faster than loading; wait for the hidden slot
                        await UniTask.WaitUntil(() => slot.State != SlotState.Pending, cancellationToken: ct);

                        if (ct.IsCancellationRequested)
                        {
                            return;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                finally
                {
                    _isWaitingForSlot = false;
                }
            }

            _currentCharacterIndex = WrapCharacterIndex(_currentCharacterIndex + step);
            var nextPrimary = clockwise ? _podiums[0].CharacterInfo : _podiums[2].CharacterInfo;

            var hidden = _podiums[3];

            // Activate before assigning the character, otherwise the Animator trigger is dropped
            hidden.gameObject.SetActive(true);

            if (hiddenIndex >= 0)
            {
                var targetInfo = _slots[hiddenIndex].Info;
                if (hidden.CharacterInfo != targetInfo)
                {
                    hidden.SetCharacter(targetInfo);
                }
            }

            Rotate(clockwise, nextPrimary, () =>
            {
                OnRotateComplete(clockwise);
            });
        }

        private void OnRotateComplete(bool clockwise)
        {
            var rotated = new Podium[_podiums.Length];

            for (var i = 0; i < _podiums.Length; i++)
            {
                var newIndex = clockwise
                    ? WrapPodiumIndex(i + 1)
                    : WrapPodiumIndex(i - 1);

                rotated[newIndex] = _podiums[i];
            }

            for (var i = 0; i < _podiums.Length; i++)
            {
                _podiums[i] = rotated[i];
            }

            _podiums[3].gameObject.SetActive(false);

            _currentAngle = 0f;
            UpdatePodiumPositions(_currentAngle);
            UpdatePrimaryCharacter();
        }

        private int WrapPodiumIndex(int index)
        {
            return (index + _podiums.Length) % _podiums.Length;
        }

        private void Exit()
        {
            PopNavigationScheme();
            GlobalVariables.Instance.LoadScene(SceneIndex.Menu);
        }

        private async UniTask LoadAllCharacters(LoadingContext context, CancellationToken ct)
        {
            AsyncOperationHandle<IList<IResourceLocation>> locationsHandle = default;

            try
            {
                // Enumerate local files
                var folder = Path.Combine(CustomContentManager.CustomizationDirectory, "characters");
                string[] files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.yargchar") : Array.Empty<string>();
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                // Ask addressables if there are any remote characters
                locationsHandle = Addressables.LoadResourceLocationsAsync("character");
                await locationsHandle.Task;
                if (ct.IsCancellationRequested) return;

                var locations = new List<IResourceLocation>();
                if (locationsHandle.Status == AsyncOperationStatus.Succeeded && locationsHandle.Result != null)
                {
                    locations.AddRange(locationsHandle.Result);
                    locations.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.PrimaryKey, b.PrimaryKey));
                }

                var totalCount = files.Length + locations.Count;

                var slots = new CharacterSlot[totalCount];
                _slots.Clear();
                for (int i = 0; i < totalCount; i++)
                {
                    slots[i] = new CharacterSlot();
                    _slots.Add(slots[i]);
                }

                var loadedCount = 0;

                async UniTask LoadSlotAsync(CharacterSlot slot, int index)
                {
                    var loadTask = index < files.Length
                        ? LoadLocalCharacter(files[index], ct)
                        : LoadRemoteCharacter(locations[index - files.Length], ct);

                    CharacterInfo info;
                    try
                    {
                        info = await loadTask;
                    }
                    catch (Exception e)
                    {
                        YargLogger.LogError($"Error loading character: {e.Message}");
                        info = null;
                    }

                    if (ct.IsCancellationRequested)
                    {
                        ReleaseCharacterInfo(info);
                        return;
                    }

                    if (info == null)
                    {
                        slot.State = SlotState.Failed;

                        var removedIndex = _slots.IndexOf(slot);
                        if (removedIndex >= 0)
                        {
                            _slots.RemoveAt(removedIndex);

                            if (removedIndex < _currentCharacterIndex)
                            {
                                _currentCharacterIndex--;
                            }
                        }
                    }
                    else
                    {
                        slot.Info = info;
                        slot.State = SlotState.Loaded;
                    }

                    int current = Interlocked.Increment(ref loadedCount);
                    if (!_loadingOverlayDismissed && !_loadingFinished)
                    {
                        context.SetSubText($"Loading characters ({current}/{totalCount})");
                    }
                }

                var tasks = new List<UniTask>(totalCount);

                if (totalCount > 0)
                {
                    tasks.Add(LoadSlotAsync(slots[0], 0));
                }

                // This ensures that async calls are dispatched in an order that doesn't cause unnecessary waiting for
                // the initially visible set of characters
                for (int left = 1, right = totalCount - 1; left <= right; left++, right--)
                {
                    tasks.Add(LoadSlotAsync(slots[left], left));
                    if (right != left)
                    {
                        tasks.Add(LoadSlotAsync(slots[right], right));
                    }
                }

                await UniTask.WhenAll(tasks);
            }
            catch (Exception e)
            {
                YargLogger.LogError($"Error loading characters: {e.Message}");
            }
            finally
            {
                _loadingFinished = true;

                if (locationsHandle.IsValid())
                {
                    Addressables.Release(locationsHandle);
                }
            }
        }

        private async UniTask<CharacterInfo> LoadLocalCharacter(string file, CancellationToken ct)
        {
            var bundles = new List<AssetBundle>();

            try
            {
                var result = await CharacterPrefabLoader.LoadAsync(file, ct, bundles);
                if (result.Prefab == null)
                {
                    return null;
                }

                string name = result.Metadata.Name;
                string author = string.IsNullOrEmpty(result.Metadata.Author) ? Localize.Key("Menu.Content.CharacterSelect.UnspecifiedAuthor") : result.Metadata.Author;

                // A bare bundle from before .yargchar carried metadata only has the model's own credit
                if (result.Metadata.IsLegacy)
                {
                    var instance = Instantiate(result.Prefab);
                    try
                    {
                        var vrmInstance = instance.GetComponent<Vrm10Instance>();
                        var meta = vrmInstance != null && vrmInstance.Vrm != null ? vrmInstance.Vrm.Meta : null;

                        if (meta != null && !string.IsNullOrWhiteSpace(meta.Name))
                        {
                            name = meta.Name;
                        }

                        var authors = meta?.Authors;
                        author = authors is { Count: > 0 }
                            ? string.Join(", ", authors)
                            : Localize.Key("Menu.Content.CharacterSelect.UnspecifiedAuthor");
                    }
                    finally
                    {
                        Destroy(instance);
                    }
                }

                return new CharacterInfo
                {
                    Prefab = result.Prefab,
                    Identifier = file,
                    Name = name,
                    Author = author,
                    IsAddressable = false
                };
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            finally
            {
                foreach (var bundle in bundles)
                {
                    bundle?.Unload(false);
                }
            }
        }

        private async UniTask<CharacterInfo> LoadRemoteCharacter(IResourceLocation result, CancellationToken ct)
        {
            var key = result.PrimaryKey;
            var handle = Addressables.LoadAssetAsync<GameObject>(result);
            var prefab = await handle.Task;

            if (ct.IsCancellationRequested || handle.Status != AsyncOperationStatus.Succeeded)
            {
                if (handle.IsValid())
                {
                    Addressables.Release(handle);
                }

                return null;
            }

            GameObject instance = null;

            // The handle only transfers ownership to the returned CharacterInfo on success
            var handleTransferred = false;

            try
            {
                instance = await Addressables.InstantiateAsync(key);
                if (instance == null)
                {
                    YargLogger.LogError($"Error loading character: failed to instantiate '{key}'");
                    return null;
                }

                instance.gameObject.SetActive(false);

                string name;
                string author;

                var vrmInstance = instance.GetComponent<Vrm10Instance>();
                if (vrmInstance != null && vrmInstance.Vrm != null && vrmInstance.Vrm.Meta != null)
                {
                    name = vrmInstance.Vrm.Meta.Name;
                    var authors = vrmInstance.Vrm.Meta.Authors;

                    author = authors.Count switch
                    {
                        0 => "",
                        1 => authors[0],
                        _ => string.Join(", ", authors)
                    };
                }
                else
                {
                    // Name fallback is the last component
                    var index = key.LastIndexOf('/');
                    name = key[(index + 1)..];
                    author = string.Empty;
                }

                if (ct.IsCancellationRequested)
                {
                    return null;
                }

                var info = new CharacterInfo {
                    Prefab = prefab,
                    Identifier = key,
                    Name = name,
                    Author = author,
                    IsAddressable = true,
                    Handle = handle
                };

                handleTransferred = true;
                return info;
            }
            catch (Exception e)
            {
                YargLogger.LogError($"Error loading character: {e.Message}");
                return null;
            }
            finally
            {
                if (instance != null)
                {
                    Addressables.ReleaseInstance(instance);
                }

                if (!handleTransferred && handle.IsValid())
                {
                    Addressables.Release(handle);
                }
            }
        }

        private static void ReleaseCharacterInfo(CharacterInfo info)
        {
            if (info == null)
            {
                return;
            }

            if (info.IsAddressable && info.Handle.IsValid())
            {
                Addressables.Release(info.Handle);
            }

            info.Prefab = null;
        }

        private void Rotate(bool clockwise, CharacterInfo nextPrimary, Action onRotationComplete)
        {
            if (_rotationTween != null && _rotationTween.IsPlaying())
            {
                _rotationTween.Complete();
            }

            var textHidden = false;
            var textUpdated = false;

            float target = _currentAngle + (clockwise ? 90f : -90f);

            _rotationTween = DOTween.To(() => _currentAngle, x => _currentAngle = x, target, MOVE_DURATION)
                .SetEase(Ease.InOutCubic)
                .OnUpdate(() =>
                {
                    UpdatePodiumPositions(_currentAngle);

                    var progress = _rotationTween.ElapsedPercentage();
                    if (_slots.Count > 0)
                    {
                        if (!textHidden && progress > 0.2f)
                        {
                            _characterName.SetText(string.Empty);
                            _characterCredits.SetText(string.Empty);
                            _spotlight.DOIntensity(0f, MOVE_DURATION * 0.333f)
                                .OnComplete(() => _spotlight.color = Color.white);
                            textHidden = true;
                        }

                        if (!textUpdated && progress > 0.8f)
                        {
                            if (nextPrimary != null)
                            {
                                _characterName.SetText(nextPrimary.Name);
                                _characterCredits.SetText(nextPrimary.Author);
                                _spotlight.color = GetSelectionLightColor(nextPrimary);
                                _spotlight.DOIntensity(SPOTLIGHT_INTENSITY, MOVE_DURATION * 0.333f);
                            }

                            textUpdated = true;
                        }
                    }
                })
                .OnComplete(() =>
                {
                    onRotationComplete?.Invoke();
                    _rotationTween = null;
                });
        }

        private void UpdatePodiumPositions(float angle)
        {
            var radius = Mathf.Abs(_leftLocation.position.x);
            for (int i = 0; i < _podiums.Length; i++)
            {
                if (_podiums[i] == null)
                {
                    continue;
                }

                var baseAngle = i * (360f / _podiums.Length);
                var totalRadians = (baseAngle + angle) * Mathf.Deg2Rad;

                var x = Mathf.Cos(totalRadians) * radius;
                var z = (Mathf.Sin(totalRadians) * radius) - radius;

                _podiums[i].transform.position = new Vector3(x, _podiums[i].transform.position.y, z);
            }
        }

        /// <summary>
        /// Whether the given character is assigned to the given band slot.
        /// </summary>
        public static bool IsAssignedToSlot(CharacterInfo characterInfo, VenueCharacter.CharacterType slot)
        {
            return characterInfo != null
                && SettingsManager.Settings.CustomCharacters.TryGetValue(slot, out var slotInfo)
                && slotInfo.Identifier == characterInfo.Identifier;
        }

        /// <summary>
        /// Whether the given character is assigned to any band slot.
        /// </summary>
        public static bool IsAssignedToAnySlot(CharacterInfo characterInfo)
        {
            if (characterInfo == null)
            {
                return false;
            }

            foreach (var slotInfo in SettingsManager.Settings.CustomCharacters.Values)
            {
                if (slotInfo.Identifier == characterInfo.Identifier)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether the given character is assigned to a band slot or a player.
        /// </summary>
        public static bool IsSelected(CharacterInfo characterInfo)
        {
            return IsAssignedToAnySlot(characterInfo) || IsAssignedToAnyPlayer(characterInfo);
        }

        public static Color GetSelectionLightColor(CharacterInfo characterInfo)
        {
            if (characterInfo == null)
            {
                return Color.white;
            }

            if (IsSelected(characterInfo))
            {
                return Color.gold;
            }

            return IsHidden(characterInfo) ? Color.darkRed : Color.white;
        }

        public static bool IsHidden(CharacterInfo characterInfo)
        {
            var customInfo = new CustomCharacterInfo
            {
                Source = characterInfo.IsAddressable ? CustomCharacterSource.Addressable : CustomCharacterSource.File,
                Identifier = characterInfo.Identifier
            };

            return SettingsManager.Settings.HiddenCharacters.Contains(customInfo);
        }

        private void OnDestroy()
        {
            _chrome.BackRequested -= Exit;
            PopNavigationScheme();
            _rotationTween?.Kill();

            foreach (var slot in _slots)
            {
                ReleaseCharacterInfo(slot.Info);
            }

            foreach (var podium in _podiums)
            {
                if (podium != null)
                {
                    Destroy(podium.gameObject);
                }
            }

            Resources.UnloadUnusedAssets();
        }
    }
}
