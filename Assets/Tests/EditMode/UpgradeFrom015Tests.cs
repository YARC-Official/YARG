using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Checks that data saved by the 0.15 stable release still means the same thing after upgrading.
    /// </summary>
    public class UpgradeFrom015Tests
    {
        private const BindingFlags STATIC = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Type SettingsMigration = Production("YARG.Settings.SettingsMigration");
        private static readonly Type SortAttribute = Production("YARG.Song.SortAttribute");
        private static readonly Type BindingSerialization =
            Production("YARG.Input.Serialization.BindingSerialization");

        private static readonly Type Json = Production("Newtonsoft.Json.Linq.JObject");

        private static readonly Dictionary<string, string> KeyboardMenu = new()
        {
            { "Menu.Start", "enter" },
            { "Menu.Select", "backspace" },
            { "Menu.Green", "1" },
            { "Menu.Red", "2" },
            { "Menu.Yellow", "3" },
            { "Menu.Blue", "4" },
            { "Menu.Orange", "5" },
            { "Menu.Up", "upArrow" },
            { "Menu.Down", "downArrow" },
            { "Menu.Left", "leftArrow" },
            { "Menu.Right", "rightArrow" },
        };

        private static readonly Dictionary<string, string> KeyboardVocals = new()
        {
            { "Vocals.Hit", "backspace" },
            { "Vocals.StarPower", "space" },
        };

        private static readonly Dictionary<string, string> GuitarHeroGuitar = new()
        {
            { "FiveFret.Green", "greenFret" },
            { "FiveFret.Red", "redFret" },
            { "FiveFret.Yellow", "yellowFret" },
            { "FiveFret.Blue", "blueFret" },
            { "FiveFret.Orange", "orangeFret" },
            { "Guitar.StrumUp", "dpad/up" },
            { "Guitar.StrumDown", "dpad/down" },
            { "Guitar.Whammy", "whammy" },
            { "Guitar.StarPower", "spPedal,selectButton,tilt:1" },
        };

        private static readonly Dictionary<string, string> FourLaneDrumMenu = new()
        {
            { "Menu.Start", "startButton" },
            { "Menu.Select", "selectButton" },
            { "Menu.Green", "buttonSouth,greenPad,greenCymbal" },
            { "Menu.Red", "buttonEast,redPad" },
            { "Menu.Yellow", "buttonNorth,yellowCymbal" },
            { "Menu.Blue", "buttonWest,blueCymbal" },
            { "Menu.Orange", "kick1" },
            { "Menu.Up", "yellowPad,dpad/up" },
            { "Menu.Down", "bluePad,dpad/down" },
            { "Menu.Left", "dpad/left" },
            { "Menu.Right", "dpad/right" },
        };

        private static readonly Dictionary<string, string> FiveLaneDrums = new()
        {
            { "Drums.Kick", "kick" },
            { "FiveDrums.RedPad", "redPad" },
            { "FiveDrums.BluePad", "bluePad" },
            { "FiveDrums.GreenPad", "greenPad" },
            { "FiveDrums.YellowCymbal", "yellowCymbal" },
            { "FiveDrums.OrangeCymbal", "orangeCymbal" },
        };

        private static readonly Dictionary<string, string> GamepadGuitar = new()
        {
            { "FiveFret.Green", "leftTrigger" },
            { "FiveFret.Red", "leftShoulder" },
            { "FiveFret.Yellow", "rightShoulder" },
            { "FiveFret.Blue", "rightTrigger" },
            { "FiveFret.Orange", "buttonSouth" },
            { "Guitar.StrumUp", "dpad/up" },
            { "Guitar.StrumDown", "dpad/down" },
            { "Guitar.StarPower", "select" },
            { "Guitar.Whammy", "leftStick/x" },
        };

        [TestCase(0, 0, 0)]
        [TestCase(1, 0, 1)]
        [TestCase(2, 1, 0)]
        [TestCase(3, 1, 1)]
        public void BestPlayChoiceIsKept(int saved, int criteria, int searchArea)
        {
            var settings = MigrateSettings($"{{ 'HighScoreHistory': {saved} }}");

            Assert.That(Number(settings, "BestPlayBy"), Is.EqualTo(criteria));
            Assert.That(Number(settings, "BestPlayFrom"), Is.EqualTo(searchArea));
        }

        [TestCase(1, "Name")]
        [TestCase(14, "Stars")]
        [TestCase(15, "Playable")]
        [TestCase(18, "FiveFretGuitar")]
        [TestCase(30, "EliteDrums")]
        [TestCase(31, "ProGuitar_17")]
        [TestCase(35, "ProKeys")]
        [TestCase(38, "Band")]
        public void LibrarySortIsKept(int saved, string expected)
        {
            var settings = MigrateSettings($"{{ 'LibrarySort': {saved}, 'PreviousLibrarySort': {saved} }}");

            Assert.That(Enum.GetName(SortAttribute, Number(settings, "LibrarySort")), Is.EqualTo(expected));
            Assert.That(Enum.GetName(SortAttribute, Number(settings, "PreviousLibrarySort")), Is.EqualTo(expected));
        }

        [Test]
        public void SettingsFromNewerBuildsAreNotRenumbered()
        {
            var settings = MigrateSettings("{ 'AllowRemoteContent': true, 'HighScoreHistory': 3, 'LibrarySort': 18 }");

            Assert.That(Number(settings, "BestPlayBy"), Is.EqualTo(1));
            Assert.That(Number(settings, "BestPlayFrom"), Is.EqualTo(0));
            Assert.That(Number(settings, "LibrarySort"), Is.EqualTo(18));
        }

        private static IEnumerable<TestCaseData> UntouchedLayouts()
        {
            yield return Layout("KeyboardMenu", "Keyboard", "Menu", KeyboardMenu);
            yield return Layout("KeyboardVocals", "Keyboard", "Vocals", KeyboardVocals);
            yield return Layout("GuitarHeroGuitar", "GuitarHeroGuitar", "FiveFretGuitar", GuitarHeroGuitar);
            yield return Layout("FourLaneDrumMenu", "FourLaneDrumkit", "Menu", FourLaneDrumMenu);
            yield return Layout("FiveLaneDrums", "FiveLaneDrumkit", "FiveLaneDrums", FiveLaneDrums);
        }

        [TestCaseSource(nameof(UntouchedLayouts))]
        public void UntouchedLayoutGetsTheNewDefault(string layout, string mode, Dictionary<string, string> bindings)
        {
            Assert.That(MigratedSets(layout, mode, bindings), Is.Empty);
        }

        private static IEnumerable<TestCaseData> LayoutsWithDifferentNewDefaults()
        {
            yield return Layout("GamepadGuitar", "Gamepad", "FiveFretGuitar", GamepadGuitar);
        }

        [TestCaseSource(nameof(LayoutsWithDifferentNewDefaults))]
        public void LayoutIsKeptWhenTheNewDefaultWouldRebindIt(string layout, string mode,
            Dictionary<string, string> bindings)
        {
            var set = MigratedSets(layout, mode, bindings).Single();

            foreach (var (action, controls) in bindings)
            {
                Assert.That(ControlsFor(set, action), Is.EquivalentTo(controls.Split(',')), action);
            }
        }

        [Test]
        public void ChangedLayoutIsKept()
        {
            var changed = new Dictionary<string, string>(KeyboardMenu) { ["Menu.Orange"] = "6" };

            var set = MigratedSets("Keyboard", "Menu", changed).Single();

            Assert.That(ControlsFor(set, "Menu.Orange"), Is.EqualTo(new[] { "6" }));
        }

        private static TestCaseData Layout(string name, string layout, string mode, Dictionary<string, string> bindings)
        {
            return new TestCaseData(layout, mode, bindings).SetName($"{{m}}({name})");
        }

        private static object MigrateSettings(string json)
        {
            var settings = Parse(json);
            Assert.That(SettingsMigration.GetMethod("TryMigrate", STATIC).Invoke(null, new[] { settings }), Is.True);
            return settings;
        }

        private static int Number(object settings, string key)
        {
            var value = Json.GetMethod("GetValue", new[] { typeof(string) }).Invoke(settings, new object[] { key });
            return int.Parse(value.ToString());
        }

        private static object Parse(string json) =>
            Json.GetMethod("Parse", new[] { typeof(string) }).Invoke(null, new object[] { json });

        private static List<object> MigratedSets(string layout, string mode, Dictionary<string, string> bindings)
        {
            var collection = SavedCollection(layout, bindings);
            var mappings = mode == "Menu"
                ? $"'ModeMappings': {{}}, 'MenuMappings': {collection}"
                : $"'ModeMappings': {{ '{mode}': {collection} }}, 'MenuMappings': null";
            var saved = Parse($@"{{ 'Version': 2, 'Profiles': {{ '{Guid.NewGuid()}': {{
                'Devices': [{{ 'Layout': '{layout}', 'Hash': '0' }}], {mappings} }} }} }}");

            var migrated = BindingSerialization.GetMethod("DeserializeBindingsV2", STATIC)
                .Invoke(null, new[] { saved });
            var sets = (IEnumerable) migrated.GetType().GetField("ReusableBindingSets").GetValue(migrated);

            return sets.Cast<object>().Select(entry => entry.GetType().GetProperty("Value").GetValue(entry)).ToList();
        }

        private static string SavedCollection(string layout, Dictionary<string, string> bindings)
        {
            var saved = bindings.Select(binding => $"'{binding.Key}': {{ 'Controls': [" +
                string.Join(", ", binding.Value.Split(',').Select(control => SavedControl(layout, control))) + "] }");

            return $"{{ 'Bindings': {{ {string.Join(", ", saved)} }} }}";
        }

        private static string SavedControl(string layout, string control)
        {
            var parts = control.Split(':');
            var parameters = parts.Length > 1 ? $", 'Parameters': {{ 'PressPoint': '{parts[1]}' }}" : "";

            return $"{{ 'DeviceIndex': 0, 'ControlPath': '/<{layout}>/{parts[0]}'{parameters} }}";
        }

        private static IEnumerable<string> ControlsFor(object set, string action)
        {
            var bindings = (IDictionary) set.GetType().GetField("Bindings").GetValue(set);
            var binding = bindings[action];
            var controls = (IEnumerable) binding.GetType().GetField("Controls").GetValue(binding);

            return controls.Cast<object>()
                .Select(control => (string) control.GetType().GetField("ControlName").GetValue(control));
        }

        private static Type Production(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(name)).First(type => type != null);
    }
}
