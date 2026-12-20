using System;
using YARG.Core.Audio;
using YARG.Localization;

namespace YARG.Settings.Types
{
    /// <summary>
    /// Selects the output buffer size and shows values supported by the active audio driver.
    /// </summary>
    public sealed class OutputBufferSizeSetting : DropdownSetting<int>
    {
        private int  _preferredLength;
        private bool _isDriverControlled;

        public OutputBufferSizeSetting(int value, Action<int> onChange = null) : base(value, onChange, localizable: false)
        {
        }

        public override void UpdateValues()
        {
            _possibleValues.Clear();
            _preferredLength = 0;
            _isDriverControlled = false;

            if (GlobalAudioHandler.GetOutputBufferInfo() is not { } info)
            {
                _possibleValues.Add(_value);
                return;
            }

            _preferredLength = info.PreferredLength;
            _isDriverControlled = info.IsDriverControlled;
            if (!_isDriverControlled)
            {
                _possibleValues.AddRange(info.SupportedLengths);
            }

            if (!_possibleValues.Contains(_value))
            {
                _value = _preferredLength;
            }

            if (!_possibleValues.Contains(_value))
            {
                _possibleValues.Insert(0, _value);
            }
        }

        public override string ValueToString(int value)
        {
            if (_isDriverControlled)
            {
                return Localize.KeyFormat("Settings.Setting.AsioBufferSize.DriverControlledWithSize", value);
            }

            if (value == 0)
            {
                return Localize.Key("Settings.Setting.AsioBufferSize.DriverDefault");
            }

            if (value == _preferredLength)
            {
                return Localize.KeyFormat("Settings.Setting.AsioBufferSize.DriverDefaultWithSize", value);
            }

            return Localize.KeyFormat("Settings.Setting.AsioBufferSize.Samples", value);
        }
    }
}
