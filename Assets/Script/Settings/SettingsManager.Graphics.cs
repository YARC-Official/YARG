using System.Collections.Generic;
using Newtonsoft.Json;
using YARG.Settings.Types;

namespace YARG.Settings
{
    public enum GraphicsQuality
    {
        High,
        Low,
        Custom
    }

    public enum DetailLevel
    {
        High,
        Low
    }

    public enum MsaaMode
    {
        Off = 1,
        X2 = 2,
        X4 = 4,
        X8 = 8
    }

    public enum ShadowDistance
    {
        Off = 0,
        Near = 50,
        Medium = 100,
        Far = 150
    }

    public static partial class SettingsManager
    {
        public partial class SettingContainer
        {
            // Individual values are authoritative on load. A preset is a shortcut to set them together.
            [JsonIgnore]
            public DropdownSetting<GraphicsQuality> GraphicsPreset { get; } = new(GraphicsQuality.High)
            {
                GraphicsQuality.High, GraphicsQuality.Low, GraphicsQuality.Custom
            };

            public DropdownSetting<DetailLevel> SceneDetail { get; } = new(DetailLevel.High)
            {
                DetailLevel.High, DetailLevel.Low
            };

            public DropdownSetting<MsaaMode> Multisampling { get; } = new(MsaaMode.X4)
            {
                MsaaMode.Off, MsaaMode.X2, MsaaMode.X4, MsaaMode.X8
            };

            public DropdownSetting<ShadowDistance> ShadowRange { get; } = new(ShadowDistance.Far)
            {
                ShadowDistance.Off, ShadowDistance.Near, ShadowDistance.Medium, ShadowDistance.Far
            };

            public ToggleSetting SoftShadows { get; } = new(true);
            public SliderSetting HighwayRenderScale { get; } = new(100f, 50f, 100f, wholeNumbers: true)
            {
                DisplaySuffix = "%"
            };
            public ToggleSetting HighwayAmbientOcclusion { get; } = new(true);
            public ToggleSetting HighwayAntiAliasing { get; } = new(true);
            public DropdownSetting<DetailLevel> HighwayBloomQuality { get; } = new(DetailLevel.High)
            {
                DetailLevel.High, DetailLevel.Low
            };

            private readonly List<(ISettingType Setting, object High, object Low)> _graphicsOptions = new();

            internal void InitializeGraphics()
            {
                // Register after startup callbacks so loading cannot overwrite saved overrides.
                GraphicsPreset.OnChange = ApplyGraphicsPreset;
                SoftShadows.EditableWhen = () => ShadowRange.Value != ShadowDistance.Off;
                HighwayBloomQuality.EditableWhen = () => !DisableBloom.Value;

                _graphicsOptions.Clear();
                Register(SceneDetail, DetailLevel.High, DetailLevel.Low, global: true);
                Register(Multisampling, MsaaMode.X4, MsaaMode.Off, global: true);
                Register(ShadowRange, ShadowDistance.Far, ShadowDistance.Near, global: true);
                Register(SoftShadows, true, false, global: true);
                Register(HighwayRenderScale, 100f, 75f);
                Register(HighwayAmbientOcclusion, true, false);
                Register(HighwayAntiAliasing, true, false);
                Register(HighwayBloomQuality, DetailLevel.High, DetailLevel.Low);
                UpdateGraphics(global: true);
            }

            private void Register<T>(AbstractSetting<T> setting, T high, T low, bool global = false)
            {
                if (setting is DropdownSetting<T> dropdown && dropdown.CurrentIndex < 0)
                {
                    setting.SetValueWithoutNotify(high);
                }

                _graphicsOptions.Add((setting, high, low));
                setting.OnChange = _ => UpdateGraphics(global);
            }

            private void ApplyGraphicsPreset(GraphicsQuality preset)
            {
                if (preset == GraphicsQuality.Custom)
                {
                    return;
                }

                // Update the renderer once, after all preset values are in place.
                foreach (var (setting, high, low) in _graphicsOptions)
                {
                    setting.SetValueWithoutNotify(preset == GraphicsQuality.High ? high : low);
                }
                UpdateGraphics(global: true);
            }

            private void UpdateGraphics(bool global)
            {
                bool matchesHigh = true;
                bool matchesLow = true;
                foreach (var (setting, high, low) in _graphicsOptions)
                {
                    matchesHigh &= setting.ValueEquals(high);
                    matchesLow &= setting.ValueEquals(low);
                }
                GraphicsPreset.SetValueWithoutNotify(matchesHigh ? GraphicsQuality.High :
                    matchesLow ? GraphicsQuality.Low : GraphicsQuality.Custom);

                if (global && GraphicsManager.Instance != null)
                {
                    GraphicsManager.Instance.ApplyQuality(this);
                }
            }
        }
    }
}
