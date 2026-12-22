using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Game;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Input.Bindings;
using YARG.Localization;
using YARG.Player;

namespace YARG.Menu.ProfileList
{
    public class BindingsCenterPaneSettingsPanel : MonoBehaviour
    {
        [SerializeField]
        private GameObject _uneditableMessageGroup;
        [SerializeField]
        private RectTransform _dummyControllerDropdownRect;
        [SerializeField]
        private GameObject _inputCalibrationRow;
        [SerializeField]
        private TMP_InputField _inputCalibrationField;
        [SerializeField]
        private Button _quickBindButton;
        [SerializeField]
        private GameObject _leftyNamesGroup;
        [SerializeField]
        private Toggle _leftyToggle;
        [SerializeField]
        private GameObject _userCountGroup;
        [SerializeField]
        private Image _userCountBackground;
        [SerializeField]
        private TextMeshProUGUI _userCountText;
        [SerializeField]
        private GameObject _unlockButton;
        [SerializeField]
        private BindingSetsCenterPane _centerPane;

        private List<YargProfile> _allUsers = new();
        public IReadOnlyList<YargProfile> AllUsers => _allUsers;

        private List<YargProfile> _activeUsers = new();
        public IReadOnlyList<YargProfile> ActiveUsers => _activeUsers;

        public bool Locked { get; private set; }
        private bool _explicitlyUnlocked = false;
        public void UnsetExplicitUnlock()
        {
            _explicitlyUnlocked = false;
        }

        public void OnEnable()
        {
            Refresh();
        }

        public event Action Unlocked;

        public void Unlock()
        {
            Locked = false;
            _explicitlyUnlocked = true;
            Refresh();
            Unlocked?.Invoke();
        }

        public void OnChangeShowLeftyNames()
        {
            _centerPane.ShowLeftyNames = _leftyToggle.isOn;
        }

        public void Refresh()
        {
            // The Quick Bind button depends on Locked, so refresh it after the lock state is updated
            RefreshBindingSetInfo();
            RefreshQuickBindButton();
            RefreshCalibration();
            _centerPane.RequestRowBackgroundRefresh();
        }

        internal Action<int> GetNumericAdjustment(TMP_InputField input) =>
            input == _inputCalibrationField ? AdjustCalibration : null;

        private bool CanEditCalibration => _centerPane.BindingSet is { IsHardcoded: false } bindingSet &&
            bindingSet.Mode != GameMode.Menu && !Locked;

        private void RefreshCalibration()
        {
            var bindingSet = _centerPane.BindingSet;
            _inputCalibrationRow.SetActive(bindingSet != null && bindingSet.Mode != GameMode.Menu);
            _inputCalibrationField.interactable = CanEditCalibration;
            _inputCalibrationField.SetTextWithoutNotify((bindingSet?.InputCalibrationMilliseconds ?? 0).ToString());
        }

        public void ChangeInputCalibration(string text)
        {
            if (CanEditCalibration && long.TryParse(text, out long calibration))
                _centerPane.BindingSet.InputCalibrationMilliseconds = calibration;

            _inputCalibrationField.SetTextWithoutNotify((_centerPane.BindingSet?.InputCalibrationMilliseconds ?? 0).ToString());
        }

        private void AdjustCalibration(int direction)
        {
            if (!CanEditCalibration)
                return;

            long value = _centerPane.BindingSet.InputCalibrationMilliseconds;
            if ((direction > 0 && value < long.MaxValue) || (direction < 0 && value > long.MinValue))
                _centerPane.BindingSet.InputCalibrationMilliseconds = value + direction;

            _inputCalibrationField.SetTextWithoutNotify(_centerPane.BindingSet.InputCalibrationMilliseconds.ToString());
        }

        private void RefreshBindingSetInfo()
        {
            _leftyToggle.SetIsOnWithoutNotify(_centerPane.ShowLeftyNames);

            var bindingSet = _centerPane.BindingSet;

            if (bindingSet is null)
            {
                Locked = false;
                _leftyNamesGroup.SetActive(false);
                _userCountGroup.SetActive(false);
                return;
            }

            _leftyNamesGroup.SetActive(bindingSet.Mode.HasLeftyNames());

            if (bindingSet.IsHardcoded)
            {
                Locked = false;
                _userCountGroup.SetActive(false);
            }
            else
            {
                _userCountGroup.SetActive(true);

                (_allUsers, _activeUsers) = BindingSetHelper.GetUsersOfBindingSet(bindingSet);

                Locked = !_explicitlyUnlocked && _allUsers.Count > 1;

                const string localizationKeyPrefix = "Menu.ProfileList.UserCount.";

                _userCountText.text = _allUsers.Count switch
                {
                    0 => Localize.Key($"{localizationKeyPrefix}Zero"),
                    1 => Localize.KeyFormat($"{localizationKeyPrefix}One{(PlayerContainer.IsProfileTaken(_allUsers[0]) ? "Active" : "Inactive")}", _allUsers[0].Name),
                    _ => Localize.KeyFormat($"{localizationKeyPrefix}Multiple{(Locked ? "Locked" : "Unlocked")}", _allUsers.Count)
                };

                _unlockButton.SetActive(Locked);
                _userCountBackground.color = _userCountBackground.color.WithAlpha(Locked ? 1 : 0);
            }

            _uneditableMessageGroup.SetActive(bindingSet.IsHardcoded);
        }

        private void RefreshQuickBindButton()
        {
            if (_centerPane.BindingSet is not null && _centerPane.BindingSet.Mode.IsQuickBindable())
            {
                _quickBindButton.transform.parent.gameObject.SetActive(true);
                _dummyControllerDropdownRect.offsetMax = new Vector2(-75, _dummyControllerDropdownRect.offsetMax.y);

                // Same rules as manual binding: built-in and locked shared sets can't be edited
                bool isEditable = !_centerPane.BindingSet.IsHardcoded && !Locked;
                bool hasDummyController = _centerPane.DummyController is not null;
                _quickBindButton.interactable = isEditable && hasDummyController;
            } else
            {
                _quickBindButton.transform.parent.gameObject.SetActive(false);
                _dummyControllerDropdownRect.offsetMax = new Vector2(-25, _dummyControllerDropdownRect.offsetMax.y);
            }
        }
    }
}
