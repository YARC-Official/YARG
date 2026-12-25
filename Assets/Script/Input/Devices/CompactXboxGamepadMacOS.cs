#if UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.XInput;

namespace YARG.Input.Devices
{
    internal static class CompactXboxGamepadMacOS
    {
        public const string Layout = nameof(CompactXboxGamepadMacOS);
        public const string BaseLayout = nameof(XboxOneGampadMacOSWireless);

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#else
        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.BeforeSceneLoad)]
#endif
        internal static void Initialize()
        {
            InputSystem.RegisterLayout($@"{{
                ""extend"": ""{BaseLayout}"",
                ""controls"": [
                    {{ ""name"": ""buttonWest"",      ""offset"": 14, ""bit"": 2 }},
                    {{ ""name"": ""buttonNorth"",     ""offset"": 14, ""bit"": 3 }},
                    {{ ""name"": ""leftShoulder"",    ""offset"": 14, ""bit"": 4 }},
                    {{ ""name"": ""rightShoulder"",   ""offset"": 14, ""bit"": 5 }},
                    {{ ""name"": ""select"",          ""offset"": 14, ""bit"": 6 }},
                    {{ ""name"": ""start"",           ""offset"": 14, ""bit"": 7 }},
                    {{ ""name"": ""leftStickPress"",  ""offset"": 15, ""bit"": 0 }},
                    {{ ""name"": ""rightStickPress"", ""offset"": 15, ""bit"": 1 }}
                ]
            }}", name: Layout, matches: new InputDeviceMatcher()
                .WithInterface("HID")
                .WithProduct("Xbox.*Wireless Controller")
                .WithCapability("vendorId", 0x045E)
                .WithCapability("productId", 0x02E0)
                .WithCapability("inputReportSize", 16));
        }
    }
}
#endif
