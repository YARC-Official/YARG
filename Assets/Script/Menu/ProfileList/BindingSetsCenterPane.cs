using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Input;
using YARG.Input.Bindings;
using YARG.Localization;
using YARG.Menu.Persistent;
using YARG.Menu.ProfileInfo;
using YARG.Player;

namespace YARG.Menu.ProfileList
{
    public class BindingSetsCenterPane : MonoBehaviour
    {
        [SerializeField]
        private ProfilesMenu _profilesMenu;

        public ProfilesMenu ProfilesMenu => _profilesMenu;

        [SerializeField]
        private DummyControllerRecordDialogMenu _quickBindDialog;
        [SerializeField]
        private GameObject _contents;
        [SerializeField]
        private Transform _bindsList;
        [SerializeField]
        private TextMeshProUGUI _name;

        [Space]
        [SerializeField]
        private ReusableButtonBindGroup _buttonGroupPrefab;
        [SerializeField]
        private ReusableAxisBindGroup _axisGroupPrefab;
        [SerializeField]
        private ReusableIntegerBindGroup _integerGroupPrefab;

        [Space]
        [SerializeField]
        private TMP_Dropdown _dummyControllerDropdown;

        public ReusableBindingSet BindingSet { get; private set; }

        [Space]
        [SerializeField]
        private GameObject _nameContainer;
        [SerializeField]
        private GameObject _editNameContainer;
        [SerializeField]
        private TMP_InputField _nameInput;
        [SerializeField]
        private Button _nameEditButton;

        [Space]
        [SerializeField]
        private Button _exportButton;

        [Space]
        [SerializeField]
        private BindingsCenterPaneSettingsPanel _settingsPanel;
        private InputDevice _dummyController;

        public InputDevice DummyController {
            get => _dummyController;
            private set {
                if (value != _dummyController)
                {
                    _dummyController = value;
                    DummyControllerChanged?.Invoke();
                    _settingsPanel.Refresh();
                    UpdateDummyControllerMenuSuppression();
                }
            }
        }

        private List<InputDevice> _availableDummyControllers = new();

        private bool _showLeftyNames;
        public bool ShowLeftyNames
        {
            get => _showLeftyNames;
            set
            {
                _showLeftyNames = value;
                HandednessChanged?.Invoke(value);
            }
        }

        public event Action DummyControllerChanged;
        public event Action<bool> HandednessChanged;

        private static readonly JsonSerializerSettings _serializationSettings = new()
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore
        };

        public void HideContents()
        {
            _contents.SetActive(false);
        }

        public void ShowContents()
        {
            _contents.SetActive(true);
            RefreshDummyControllers();
        }

        public void OnEnable()
        {
            InputManager.DeviceAdded += OnControllerAdded;
            InputManager.DeviceRemoved += OnControllerRemoved;
            UpdateDummyControllerMenuSuppression();
        }

        public void OnDisable()
        {
            InputManager.DeviceAdded -= OnControllerAdded;
            InputManager.DeviceRemoved -= OnControllerRemoved;
            HideContents();
            foreach (var player in PlayerContainer.Players)
            {
                player.DeviceInfo.UnsuppressDummyControllerMenuInputs();
            }
        }

        public async void ShowQuickBind()
        {
            bool canEdit = !BindingSet.IsHardcoded && !_settingsPanel.Locked;
            if (!canEdit)
            {
                return;
            }

            if (BindingSet.Mode.IsQuickBindable())
            {
                var dialog = DialogManager.Instance.ShowFriendlyBindingDialog(BindingSet, DummyController, _showLeftyNames);

                if (dialog is not null)
                {
                    await dialog.WaitUntilClosed();
                    RefreshFromBindingSet(BindingSet);
                }
            }
            else
            {
                var dialog = DialogManager.Instance.ShowMessage("Unsupported Instrument Type",
                    "Quick binding is currently only supported for Drums and Keys.");

                if (dialog is not null)
                {
                    await dialog.WaitUntilClosed();
                }
            }
        }

        private void OnControllerAdded(InputDevice controller)
        {
            RefreshDummyControllers();
        }

        private void OnControllerRemoved(InputDevice controller)
        {
            if (controller == DummyController)
            {
                DummyController = null;
            }
            RefreshDummyControllers();
        }

        public void ClearBindingSet()
        {
            SelectBindingSet(null);
        }

#nullable enable
        public void SelectBindingSet(ReusableBindingSet? bindingSet)
        {
            BindingSet = bindingSet;
            _settingsPanel.UnsetExplicitUnlock();

            if (BindingSet is null)
            {
                HideContents();
                return;
            }

            ShowContents();

            RefreshFromBindingSet(BindingSet);
        }
#nullable disable

        public void SetDummyController()
        {
            var idx = _dummyControllerDropdown.value;

            if (idx < 0 || idx >= _availableDummyControllers.Count)
            {
                DummyController = null;
                return;
            }

            DummyController = _availableDummyControllers[idx];
        }

        public void JumpTo(ReusableBindingSet bindingSet, InputDevice dummyController, bool lefty)
        {
            var controllerIdx = _availableDummyControllers.IndexOf(dummyController);
            if (controllerIdx > 0)
            {
                DummyController = dummyController;
            } else
            {
                // Belt-and-suspenders; should never fail to find it
                DummyController = null;
            }

            SelectBindingSet(bindingSet);
            ShowLeftyNames = lefty;
        }

        private void DestroyBindsList()
        {
            foreach (Transform t in _bindsList)
            {
                if (t != _settingsPanel.transform)
                {
                    Destroy(t.gameObject);
                }
            }
        }

        private void RefreshFromBindingSet(ReusableBindingSet bindingSet)
        {
            _nameEditButton.interactable = !bindingSet.IsHardcoded;
            _exportButton.interactable = !bindingSet.IsHardcoded;

            DestroyBindsList();

            // Update the lock state before building the bind groups, since they read it when created
            _settingsPanel.Refresh();

            var template = ReusableBindingSetTemplates.GetTemplate(bindingSet.Mode);
            var controls = LayoutHelper.GetAllControlsForControllerFamily(_profilesMenu.CurrentBindingSetFilter);

            foreach (var (action, info) in template)
            {
                switch (info.Type)
                {
                    case BindingType.Button or BindingType.Impulse or BindingType.Retrigger:
                        var buttonGroup = Instantiate(_buttonGroupPrefab, _bindsList);
                        buttonGroup.Init(
                            _profilesMenu,
                            this,
                            _settingsPanel,
                            _quickBindDialog,
                            bindingSet,
                            bindingSet.Bindings[action] as ReusableButtonBinding,
                            controls
                        );
                        break;
                    case BindingType.Axis:
                        var axisGroup = Instantiate(_axisGroupPrefab, _bindsList);
                        axisGroup.Init(
                            _profilesMenu,
                            this,
                            _settingsPanel,
                            _quickBindDialog,
                            bindingSet,
                            bindingSet.Bindings[action] as ReusableAxisBinding,
                            controls
                        );
                        break;
                    case BindingType.Integer:
                        var integerGroup = Instantiate(_integerGroupPrefab, _bindsList);
                        integerGroup.Init(
                            _profilesMenu,
                            this,
                            _settingsPanel,
                            _quickBindDialog,
                            bindingSet,
                            bindingSet.Bindings[action] as ReusableIntegerBinding,
                            controls
                        );
                        break;
                }
            }

            _name.text = bindingSet.Name;
        }

        public void RefreshDummyControllers()
        {
            _dummyControllerDropdown.options.Clear();
            var family = _profilesMenu.CurrentBindingSetFilter;

            if (InputSystem.devices.Any(controller => family == LayoutHelper.LayoutStringToControllerFamily(controller.layout)))
            {
                _dummyControllerDropdown.options.Add(new("<i>None</i>"));
                _dummyControllerDropdown.interactable = true;
            }
            else
            {
                _dummyControllerDropdown.options.Add(new($"<i><color=grey>No {family.ToLocalizedNamePluralSentence()} connected</color></i>"));
                _dummyControllerDropdown.interactable = false;
            }

            _availableDummyControllers.Clear();
            _availableDummyControllers.Add(null);


            foreach (var controller in InputSystem.devices)
            {
                if (family == LayoutHelper.LayoutStringToControllerFamily(controller.layout))
                {
                    _availableDummyControllers.Add(controller);
                    _dummyControllerDropdown.options.Add(new(DeviceIdentity.GetName(controller)));
                }
            }

            var currentIdx = _availableDummyControllers.IndexOf(DummyController);

            if (currentIdx is -1)
            {
                DummyController = null;
                currentIdx = 0;
            }


            _dummyControllerDropdown.SetValueWithoutNotify(currentIdx);
            _dummyControllerDropdown.RefreshShownValue();
        }

        public void SetHandedness(bool lefty)
        {
            ShowLeftyNames = lefty;
        }

        public void SetNameEditMode(bool editing)
        {
            _nameContainer.SetActive(!editing);
            _editNameContainer.SetActive(editing);

            if (editing)
            {
                _nameInput.text = BindingSet.Name;
                _nameInput.Select();
            }
            else
            {
                // Set the name. Make sure to record the name change in the scores.
                BindingSet.Name = ReusableBindingSet.SanitizeName(_nameInput.text);

                // Update the UI
                _name.text = BindingSet.Name;
                _profilesMenu.GetSelectedBindingSetView()?.UpdateDisplay(BindingSet);
            }
        }

        public void Export()
        {
            FileExplorerHelper.OpenSaveFile(null, BindingSet.Name, ProfilesMenu.YARGBINDS_EXTENSION, path =>
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                try
                {
                    var serializable = BindingSet.Serialize(export: true);
                    var text = JsonConvert.SerializeObject(
                        serializable,
                        _serializationSettings
                    );
                    File.WriteAllText(path, text);
                }
                catch (Exception) {
                    YargLogger.LogError("Failed to export binding set.");
                }
            });
        }

        private void UpdateDummyControllerMenuSuppression()
        {
            if (_dummyController is not null)
            {
                foreach (var player in PlayerContainer.Players)
                {
                    player.DeviceInfo.UnsuppressDummyControllerMenuInputs();

                    if (player.DeviceInfo.ContainsController(_dummyController))
                    {
                        player.DeviceInfo.SuppressDummyControllerMenuInputs(_dummyController);
                        return;
                    }
                }
            }
            else
            {
                foreach (var player in PlayerContainer.Players)
                {
                    player.DeviceInfo.UnsuppressDummyControllerMenuInputs();
                }
            }
        }
    }
}
