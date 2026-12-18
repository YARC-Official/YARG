using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using YARG.Assets.Script.Menu.ProfileList;
using YARG.Helpers;
using YARG.Input.Bindings;
using YARG.Menu.ProfileInfo;

namespace YARG.Menu.ProfileList
{
    public class ReusableSingleAxisBindView : ReusableSingleBindView<ReusableAxisBinding, float, ReusableSingleAxisBinding, float>
    {
        private const string MIDI_PITCH_BEND_PATH = "pitchBend";

        [SerializeField]
        private AxisDisplay _rawValueDisplay;
        [SerializeField]
        private AxisDisplay _calibratedValueDisplay;

        [Space]
        [SerializeField]
        private Toggle _invertToggle;
        [SerializeField]
        private ValueSlider _maxValueSlider;
        [SerializeField]
        private ValueSlider _minValueSlider;
        [SerializeField]
        private ValueSlider _upperDeadzoneSlider;
        [SerializeField]
        private ValueSlider _lowerDeadzoneSlider;

        public override void Init(
            ReusableBindGroup bindGroup,
            ReusableAxisBinding binding,
            ReusableSingleAxisBinding singleBinding,
            List<ControlItemInfo> controls,
            ProfilesMenu profilesMenu,
            BindingSetsCenterPane centerPane,
            DummyControllerRecordDialogMenu quickBindDialog,
            bool interactable
        )
        {
            base.Init(bindGroup, binding, singleBinding, controls, profilesMenu, centerPane, quickBindDialog, interactable);

            // Set with notify for value corrections and propogation to other components
            _invertToggle.isOn = singleBinding.Inverted;
            _maxValueSlider.Value = singleBinding.Maximum;
            _minValueSlider.Value = singleBinding.Minimum;
            _upperDeadzoneSlider.Value = singleBinding.UpperDeadzone;
            _lowerDeadzoneSlider.Value = singleBinding.LowerDeadzone;

            _invertToggle.interactable = interactable;
            _minValueSlider.SetInteractable(interactable);
            _maxValueSlider.SetInteractable(interactable);
            _upperDeadzoneSlider.SetInteractable(interactable);
            _lowerDeadzoneSlider.SetInteractable(interactable);
        }

        public override void OnUnlocked()
        {
            base.OnUnlocked();
            _invertToggle.interactable = true;
            _minValueSlider.SetInteractable(true);
            _maxValueSlider.SetInteractable(true);
            _upperDeadzoneSlider.SetInteractable(true);
            _lowerDeadzoneSlider.SetInteractable(true);
        }

        public void OnInvertChanged()
        {
            SingleBinding.Inverted = _invertToggle.isOn;
        }

        public void OnMaxValueChanged()
        {
            var value = _maxValueSlider.Value;

            SingleBinding.Maximum = value;
            _rawValueDisplay.Maximum = value;
            _calibratedValueDisplay.Maximum = value;

            if (value < SingleBinding.Minimum)
                _minValueSlider.Value = value;

            if (value < SingleBinding.UpperDeadzone)
                _upperDeadzoneSlider.Value = value;

            if (value < SingleBinding.LowerDeadzone)
                _lowerDeadzoneSlider.Value = value;
        }

        public void OnMinValueChanged()
        {
            var value = _minValueSlider.Value;

            SingleBinding.Minimum = value;
            _rawValueDisplay.Minimum = value;
            _calibratedValueDisplay.Minimum = value;

            if (value > SingleBinding.Maximum)
                _maxValueSlider.Value = value;

            if (value > SingleBinding.LowerDeadzone)
                _lowerDeadzoneSlider.Value = value;

            if (value > SingleBinding.UpperDeadzone)
                _upperDeadzoneSlider.Value = value;
        }

        public void OnUpperDeadzoneChanged()
        {
            var value = _upperDeadzoneSlider.Value;

            SingleBinding.UpperDeadzone = value;
            _rawValueDisplay.UpperDeadzone = value;
            _calibratedValueDisplay.UpperDeadzone = value;

            if (value > SingleBinding.Maximum)
                _maxValueSlider.Value = value;

            if (value < SingleBinding.Minimum)
                _minValueSlider.Value = value;

            if (value < SingleBinding.LowerDeadzone)
                _lowerDeadzoneSlider.Value = value;
        }

        public void OnLowerDeadzoneChanged()
        {
            var value = _lowerDeadzoneSlider.Value;

            SingleBinding.LowerDeadzone = value;
            _rawValueDisplay.LowerDeadzone = value;
            _calibratedValueDisplay.LowerDeadzone = value;

            if (value < SingleBinding.Minimum)
                _minValueSlider.Value = value;

            if (value > SingleBinding.Maximum)
                _maxValueSlider.Value = value;

            if (value > SingleBinding.UpperDeadzone)
                _upperDeadzoneSlider.Value = value;
        }

        protected override void PopulateControlDropdown()
        {
            base.PopulateControlDropdown();

            // Organize available controls by how likely they are to be relevant to an axis binding; we don't want to frontload
            // a bunch of buttons when the player is more likely to want a pitchwheel, accelerometer, CC dial, etc.
            var midiPitchControls = new List<DropdownControl>();
            var axisControls = new List<DropdownControl>();
            var midiAxisControls = new List<DropdownControl>();
            var integerControls = new List<DropdownControl>();
            var buttonControls = new List<DropdownControl>();
            var keyControls = new List<DropdownControl>();
            var otherControls = new List<DropdownControl>();


            foreach (var control in _allControls)
            {
                var relevantList = control.Layout switch
                {
                    LayoutStrings.MIDI_AXIS when IsMidiPitchBend(control) => midiPitchControls,
                    LayoutStrings.AXIS => axisControls,
                    LayoutStrings.MIDI_AXIS => midiAxisControls,
                    LayoutStrings.INTEGER => integerControls,
                    LayoutStrings.BUTTON => buttonControls,
                    LayoutStrings.KEY => keyControls,
                    _ => otherControls
                };

                relevantList.Add(new(control));
            }

            _dropdownControls = midiPitchControls
                .Concat(axisControls)
                .Concat(midiAxisControls)
                .Concat(integerControls)
                .Concat(buttonControls)
                .Concat(keyControls)
                .Concat(otherControls)
                .ToList();

            foreach (var control in _dropdownControls)
            {
                _controlDropdown.options.Add(new(control.KnownControl is null ?
                    control.DisplayName :
                    DisambiguateDisplayName(control.KnownControl.Value)
                ));
            }
        }

        private static bool IsMidiPitchBend(ControlItemInfo control)
        {
            return string.Equals(control.ControlPath, MIDI_PITCH_BEND_PATH, StringComparison.OrdinalIgnoreCase);
        }

        // Unsure if this is too hacky/hardcoded
        // Also should really be localized
        protected override string DisambiguateDisplayName(ControlItemInfo item)
        {
            switch (item.ParentLayout)
            {
                case LayoutStrings.DPAD:
                    return $"D-Pad {item.DisplayName}";
                case LayoutStrings.STICK:
                    return $"Joystick {item.DisplayName}";
            }

            return item.DisplayName;
        }

        protected override float UpdateDummyInputVisuals(InputControl<float> dummyInput)
        {
            _rawValueDisplay.Value = dummyInput.value;

            var calibrated = BindingSetHelper.CalculateCalibratedAxisValue(
                dummyInput.value,
                SingleBinding.Minimum,
                SingleBinding.Maximum,
                SingleBinding.UpperDeadzone,
                SingleBinding.LowerDeadzone,
                SingleBinding.Inverted
            );

            _calibratedValueDisplay.Value = calibrated;
            return calibrated;
        }
    }
}
