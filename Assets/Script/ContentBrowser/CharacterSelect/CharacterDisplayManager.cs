using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using YARG.Core.Input;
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
        private CharacterSelectionList _selectionList;
        [SerializeField]
        private TextMeshProUGUI _detailsName;
        [SerializeField]
        private TextMeshProUGUI _detailsAuthor;

        [Header("Lights")]
        [SerializeField]
        private Light _spotlight;

        [Header("Locations")]
        [SerializeField]
        private Transform _selectedLocation;
        [SerializeField]
        private Transform _leftLocation;
        [SerializeField]
        private Transform _rightLocation;

        private Podium _leftPodium;
        private Podium _selectedPodium;
        private Podium _rightPodium;

        private const float SPOTLIGHT_INTENSITY = 15.0f;

        public class CharacterInfo
        {
            public GameObject Prefab;
            public string     Name;
            public string     Author;
            public string     Identifier;
            public bool       IsAddressable;
            public AsyncOperationHandle<GameObject> Handle;

            public CustomCharacterInfo AssignmentKey => new()
            {
                Source = IsAddressable ? CustomCharacterSource.Addressable : CustomCharacterSource.File,
                Identifier = Identifier,
            };
        }

        private readonly CharacterBrowserLoader _loader = new();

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

        private const float ACTION_FEEDBACK_DURATION = 0.8f;
        private NavigationScheme _navigationScheme;

        private void Awake()
        {
            _chrome.BackRequested += Exit;
            _selectionList.SelectionChanged += ShowSelection;
        }

        private async UniTaskVoid Start()
        {
            _detailsName.text = string.Empty;
            _detailsAuthor.text = string.Empty;
            var cancellationToken = this.GetCancellationTokenOnDestroy();
            var loading = new LoadingContext();
            loading.SetLoadingText("Loading characters...");
            var load = _loader.LoadAsync(context: loading, ct: cancellationToken).Preserve();
            try
            {
                await UniTask.WaitUntil(predicate: _loader.AreInitialSlotsReady, cancellationToken: cancellationToken);
            }
            finally
            {
                _loader.DismissProgress();
                loading.Dispose();
            }

            CreatePodiums();
            RefreshCharacterList();
            if (_loader.IsFinished)
            {
                return;
            }

            await load;
            if (!cancellationToken.IsCancellationRequested)
            {
                RefreshCharacterList();
            }
        }

        private void CreatePodiums()
        {
            _selectedPodium = Instantiate(_displayPrefab, _selectedLocation).GetComponent<Podium>();
            _leftPodium = Instantiate(_displayPrefab, _leftLocation).GetComponent<Podium>();
            _rightPodium = Instantiate(_displayPrefab, _rightLocation).GetComponent<Podium>();
        }

        private void RefreshCharacterList() => _selectionList.ShowCharacters(_loader.LoadedCharacters());

        private void ShowSelection()
        {
            var selected = PrimaryCharacter;
            var left = _selectionList.GetNeighbor(-1);
            var right = _selectionList.GetNeighbor(1);
            ShowPodium(podium: _selectedPodium, character: selected);
            ShowPodium(podium: _leftPodium, character: left);
            ShowPodium(podium: _rightPodium, character: right == left ? null : right);

            _detailsName.text = selected?.Name ?? Localize.Key("Menu.Content.CharacterSelect.NoCharacters");
            _detailsAuthor.text = selected?.Author ?? Localize.Key("Menu.Content.CharacterSelect.NoCharactersSubtext");
            _spotlight.color = GetSelectionLightColor(selected);
            UpdateNavigationScheme();
        }

        private static void ShowPodium(Podium podium, CharacterInfo character)
        {
            podium.gameObject.SetActive(character != null);
            if (podium.CharacterInfo != character)
            {
                podium.SetCharacter(character);
            }
        }

        private void UpdateNavigationScheme()
        {
            PopNavigationScheme();

            var assignEntry = new NavigationScheme.Entry(MenuAction.Green,
                "Menu.Content.CharacterSelect.Assign", OpenAssignPopup);
            var unhideEntry = new NavigationScheme.Entry(MenuAction.Orange, "Menu.Content.CharacterSelect.Unhide", Unhide);
            var hideEntry = new NavigationScheme.Entry(MenuAction.Orange, "Menu.Content.CharacterSelect.Hide", Hide);
            var unsetEntry = new NavigationScheme.Entry(MenuAction.Orange, "Menu.Content.CharacterSelect.Unset", OpenUnsetPopup);

            var navigationEntries = new List<NavigationScheme.Entry>
            {
                BackEntry(),
            };

            if (PrimaryCharacter != null && _assignPopup != null)
            {
                // TODO: When we have compatibility requirements, re-enable this guard together with the filter in CharacterSelectPopupMenu.
                // if (CanSelectForSlot(PrimaryCharacter, _selectedSlot))
                navigationEntries.Insert(0, assignEntry);
                navigationEntries.Add(new NavigationScheme.Entry(
                    action: MenuAction.Up,
                    localizationKey: "Menu.Common.Up",
                    handler: context => _selectionList.MoveSelection(offset: -1, allowWrap: !context.IsRepeat)));
                navigationEntries.Add(new NavigationScheme.Entry(
                    action: MenuAction.Down,
                    localizationKey: "Menu.Common.Down",
                    handler: context => _selectionList.MoveSelection(offset: 1, allowWrap: !context.IsRepeat)));

                // Secondary action goes right after Back
                var secondaryIndex = navigationEntries.Count - 2;

                if (IsSelected(PrimaryCharacter))
                {
                    navigationEntries.Insert(secondaryIndex, unsetEntry);
                }
                else if (IsHidden(PrimaryCharacter))
                {
                    navigationEntries.Insert(secondaryIndex, unhideEntry);
                }
                else if (PrimaryCharacter.IsAddressable)
                {
                    navigationEntries.Insert(secondaryIndex, hideEntry);
                }
            }

            PushNavigationScheme(new NavigationScheme(navigationEntries, true));
        }

        private void PushNavigationScheme(NavigationScheme scheme)
        {
            _navigationScheme = scheme;
            Navigator.Instance.PushSchemeImmediate(scheme);
        }

        private void PopNavigationScheme()
        {
            Navigator.Instance?.RemoveScheme(_navigationScheme);
            _navigationScheme = null;
        }

        private NavigationScheme.Entry BackEntry() => new(
            action: MenuAction.Red,
            localizationKey: "Menu.Common.Back",
            handler: Exit,
            hide: true);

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
            RefreshPodiumLight(_leftPodium);
            RefreshPodiumLight(_selectedPodium);
            RefreshPodiumLight(_rightPodium);
            _spotlight.color = GetSelectionLightColor(PrimaryCharacter);
        }

        private static void RefreshPodiumLight(Podium podium)
        {
            if (podium != null && podium.CharacterInfo != null)
            {
                podium.SetLightColor(color: GetSelectionLightColor(podium.CharacterInfo), duration: 0f);
            }
        }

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

        public CharacterInfo PrimaryCharacter => _selectionList.SelectedCharacter;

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
            if (PrimaryCharacter == null || _assignPopup == null)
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
            if (PrimaryCharacter == null)
            {
                return;
            }

            // Slot compatibility is intentionally not enforced while non-native assignments
            // are being tested. Re-enable this together with the popup's filter.
            //
            // if (!CanSelectForSlot(PrimaryCharacter, slot))
            // {
            //     YargLogger.LogFormatWarning("Character {0} cannot be assigned to the {1} slot",
            //         PrimaryCharacter.Name, slot);
            //     return;
            // }

            _selectedSlot = slot;

            var characterInfo = GetPrimaryCharacterInfo();

            if (SettingsManager.Settings.HiddenCharacters.Contains(characterInfo))
            {
                SettingsManager.Settings.HiddenCharacters.Remove(characterInfo);
            }

            SettingsManager.Settings.CustomCharacters[slot] = characterInfo;
            _selectionList.RefreshAssignments();

            FlashAssigned();

            ToastManager.ToastSuccess(Localize.KeyFormat("Menu.Content.CharacterSelect.AssignedToSlot",
                slot.ToLocalizedName()));
        }

        /// <summary>
        /// Assigns the character currently on the front podium to a connected player's profile.
        /// </summary>
        public void AssignToPlayer(YargPlayer player)
        {
            if (PrimaryCharacter == null || player == null)
            {
                return;
            }

            var characterInfo = GetPrimaryCharacterInfo();

            if (SettingsManager.Settings.HiddenCharacters.Contains(characterInfo))
            {
                SettingsManager.Settings.HiddenCharacters.Remove(characterInfo);
            }

            ProfileCustomization.SetCharacter(player.Profile, characterInfo);
            _selectionList.RefreshAssignments();

            FlashAssigned();

            ToastManager.ToastSuccess(Localize.KeyFormat("Menu.Content.CharacterSelect.AssignedToPlayer",
                player.Profile.Name));
        }

        private CustomCharacterInfo GetPrimaryCharacterInfo() => PrimaryCharacter.AssignmentKey;

        // Turn the spotlight gold or something
        private void FlashAssigned()
        {
            _spotlight.DOColor(Color.gold, ACTION_FEEDBACK_DURATION * 0.333f);
            _selectedPodium.SetLightColor(Color.gold, ACTION_FEEDBACK_DURATION * 0.333f);

            FadePreviousAssignment(_leftPodium);
            FadePreviousAssignment(_rightPodium);
        }

        private static void FadePreviousAssignment(Podium podium)
        {
            if (podium.Light.color == Color.gold)
            {
                podium.SetLightColor(color: Color.white, duration: ACTION_FEEDBACK_DURATION * 0.333f);
            }
        }

        /// <summary>
        /// Clears the given band slot's character.
        /// </summary>
        public void UnsetGlobal(VenueCharacter.CharacterType slot)
        {
            SettingsManager.Settings.CustomCharacters.Remove(slot);
            _selectionList.RefreshAssignments();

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
            _selectionList.RefreshAssignments();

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

            if (!IsSelected(PrimaryCharacter))
            {
                ToastManager.ToastInformation(Localize.Key("Menu.Content.CharacterSelect.NothingToUnset"));
                return;
            }

            _assignPopup.OpenUnset();
        }

        private void Hide()
        {
            if (PrimaryCharacter == null)
            {
                return;
            }

            var characterInfo = new CustomCharacterInfo
            {
                Source = PrimaryCharacter.IsAddressable
                    ? CustomCharacterSource.Addressable
                    : CustomCharacterSource.File,
                Identifier = PrimaryCharacter.Identifier,
            };

            if (!SettingsManager.Settings.HiddenCharacters.Contains(characterInfo))
            {
                SettingsManager.Settings.HiddenCharacters.Add(characterInfo);
            }

            _spotlight.DOColor(Color.darkRed, ACTION_FEEDBACK_DURATION * 0.333f);
            _selectedPodium.SetLightColor(Color.darkRed, ACTION_FEEDBACK_DURATION * 0.333f);

            UpdateNavigationScheme();
        }

        private void Unhide()
        {
            if (PrimaryCharacter == null)
            {
                return;
            }

            var characterInfo = new CustomCharacterInfo
            {
                Source = PrimaryCharacter.IsAddressable
                    ? CustomCharacterSource.Addressable
                    : CustomCharacterSource.File,
                Identifier = PrimaryCharacter.Identifier,
            };

            if (SettingsManager.Settings.HiddenCharacters.Contains(characterInfo))
            {
                SettingsManager.Settings.HiddenCharacters.Remove(characterInfo);
            }

            _spotlight.DOColor(Color.white, ACTION_FEEDBACK_DURATION * 0.333f);
            _selectedPodium.SetLightColor(Color.white, ACTION_FEEDBACK_DURATION * 0.333f);

            UpdateNavigationScheme();
        }

        private void Exit()
        {
            if (!Navigator.Instance.DisableMenuInputs)
            {
                GlobalVariables.Instance.LoadScene(SceneIndex.Menu);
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
            _selectionList.SelectionChanged -= ShowSelection;

            _loader.Dispose();

            Resources.UnloadUnusedAssets();
        }
    }
}
