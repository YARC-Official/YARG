using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Game;
using YARG.Helpers;
using YARG.Input.Bindings;
using YARG.Localization;
using YARG.Player;

namespace YARG.Menu.ProfileList
{
    public class ControllerEntryView : MonoBehaviour
    {
        private const float ROW_HEIGHT = 84f;

        [SerializeField]
        private TextMeshProUGUI _name;
        [SerializeField]
        private TMP_Dropdown _gameplayBindingSetDropdown;
        [SerializeField]
        private TMP_Dropdown _menuBindingSetDropdown;
        [SerializeField]
        private GameObject _drawer;
        [SerializeField]
        private Transform _arrow;
        [SerializeField]
        private LayoutElement _layoutElement;
        [SerializeField]
        private BindingsIndicator _gameplayIndicator;
        [SerializeField]
        private BindingsIndicator _menuIndicator;
        [SerializeField]
        private TextMeshProUGUI _gameplayBindingsTitle;
        [SerializeField]
        private TextMeshProUGUI _menuBindingsTitle;

        public YargProfile Profile { get; private set; }
        private ProfileView _profileView;
        private ProfileCenterPane _centerPane;
        public InputDevice Controller { get; private set; }

        public bool GameplayBindingSetsExist => _gameplayBindingSetDropdown.options.Count > 1; // Account for null entry
        public bool MenuBindingSetsExist => _menuBindingSetDropdown.options.Count > 1; // Account for null entry

#nullable enable
        public ReusableBindingSet? GameplayBindingSet => DropdownOption<ReusableBindingSet>.Selected(_gameplayBindingSetDropdown);
        public ReusableBindingSet? MenuBindingSet => DropdownOption<ReusableBindingSet>.Selected(_menuBindingSetDropdown);
#nullable disable

        public bool DrawerOpen => _drawer.activeSelf;

        internal bool IsHeaderButton(Selectable control) => control.transform == _name.transform.parent;

        public void Init(YargProfile profile, ProfileView profileView, ProfileCenterPane centerPane, InputDevice controller, bool drawerOpen)
        {
            _name.text = YARG.Input.DeviceIdentity.GetName(controller);
            Profile = profile;
            _profileView = profileView;
            _centerPane = centerPane;
            Controller = controller;
            PopulateDropdownOptions();
            SetDrawerOpen(drawerOpen);

            _gameplayBindingsTitle.text = Localize.Key("Menu.ProfileList.BindingsTitle", Profile.GameMode);
            _menuBindingsTitle.text = Localize.Key("Menu.ProfileList.BindingsTitle.Menu");
        }

        public void Remove()
        {
            var player = PlayerContainer.GetPlayerFromProfile(Profile);
            player.DeviceInfo.RemoveController(Controller);
            _centerPane.UpdateCenterPane(Profile, _profileView);
        }

        private void PopulateDropdownOptions()
        {
            var player = PlayerContainer.GetPlayerFromProfile(Profile);

            var family = LayoutHelper.InputDeviceToControllerFamily(Controller);

            PopulateBindingSets(
                dropdown: _gameplayBindingSetDropdown,
                sets: BindingsContainer.GetBindingSetsForControllerInMode(family, Profile.GameMode),
                selected: player.DeviceInfo.GetSelectedGameplayBindingsForController(Controller),
                none: "<i>No gameplay bindings</i>",
                unavailable: "<i><color=grey>No gameplay bindings available</color></i>");
            UpdateGameplayBindingsStatus();

            PopulateBindingSets(
                dropdown: _menuBindingSetDropdown,
                sets: BindingsContainer.GetBindingSetsForControllerInMode(family, GameMode.Menu),
                selected: player.DeviceInfo.GetActiveMenuBindingsForController(Controller),
                none: "<i>No menu bindings</i>",
                unavailable: "<i><color=grey>No menu bindings available</color></i>");
            UpdateMenuBindingsStatus();
        }

        private static void PopulateBindingSets(
            TMP_Dropdown dropdown,
            List<ReusableBindingSet> sets,
            ReusableBindingSet selected,
            string none,
            string unavailable)
        {
            bool available = sets.Count > 0;
            dropdown.options.Clear();
            dropdown.options.Add(new DropdownOption<ReusableBindingSet>(
                value: null,
                label: available ? none : unavailable));

            foreach (var set in sets)
            {
                dropdown.options.Add(new DropdownOption<ReusableBindingSet>(set, set.Name));
            }

            dropdown.interactable = available;
            DropdownOption<ReusableBindingSet>.SelectWithoutNotify(dropdown, selected);
        }

        public void ChangeGameplayBindingSet()
        {
            var player = PlayerContainer.GetPlayerFromProfile(Profile);
            player.DeviceInfo.SetGameplayBindingsForController(Controller, GameplayBindingSet);
            UpdateGameplayBindingsStatus();
        }

        public void ChangeMenuBindingSet()
        {
            var player = PlayerContainer.GetPlayerFromProfile(Profile);
            player.DeviceInfo.SetMenuBindingsForController(Controller, MenuBindingSet);
            UpdateMenuBindingsStatus();
        }

        private void UpdateGameplayBindingsStatus()
        {
            _gameplayIndicator.SetLit(GameplayBindingSet != null);
        }

        private void UpdateMenuBindingsStatus()
        {
            _menuIndicator.SetLit(MenuBindingSet != null);
        }

        // Lights the name while a button is held on the controller, to tell which one this is
        private static readonly Color _pressedColor = new(0.18f, 0.85f, 1f);
        private Color? _nameColor;

        private void Update()
        {
            if (Controller is null)
            {
                return;
            }

            _nameColor ??= _name.color;
            _name.color = YARG.Input.DeviceIdentity.IsAnyButtonPressed(Controller) ? _pressedColor : _nameColor.Value;
        }

        public void ToggleDrawer()
        {
            SetDrawerOpen(!DrawerOpen);
            _centerPane.RefreshRowBackgrounds();
        }

        private void SetDrawerOpen(bool open)
        {
            _drawer.SetActive(open);
            _arrow.localScale = _arrow.localScale.WithY(open ? -1f : 1f);
            _layoutElement.preferredHeight = ROW_HEIGHT * (open ? 3 : 1);
        }

        public void JumpToGameplayBindingSet() => JumpToBindingSet(GameplayBindingSet);

        public void JumpToMenuBindingSet() => JumpToBindingSet(MenuBindingSet);

        private void JumpToBindingSet(ReusableBindingSet bindingSet)
        {
            if (bindingSet == null)
            {
                _centerPane.ProfileMenu.JumpToBindingSetCategory(Controller.GetFamily());
                return;
            }

            _centerPane.ProfileMenu.JumpToBindingSet(
                bindingSet: bindingSet,
                dummyController: Controller,
                lefty: Profile.LeftyFlip);
        }
    }
}
