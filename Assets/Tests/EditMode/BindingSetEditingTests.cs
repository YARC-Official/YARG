using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using YARG.Core;
using Object = UnityEngine.Object;

namespace YARG.Tests.EditMode
{
    public class BindingSetEditingTests
    {
        private const BindingFlags STATIC = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Type Templates = Production("YARG.Input.Bindings.ReusableBindingSetTemplates");
        private static readonly Type Container = Production("YARG.Input.Bindings.BindingsContainer");
        private static readonly Type BindingSet = Production("YARG.Input.Bindings.ReusableBindingSet");
        private static readonly Type AxisBinding = Production("YARG.Input.Bindings.ReusableSingleAxisBinding");
        private static readonly Type Family = Production("YARG.Menu.ProfileList.ControllerFamily");

        private CultureInfo _originalCulture;

        [SetUp]
        public void SetUp() => _originalCulture = CultureInfo.CurrentCulture;

        [TearDown]
        public void TearDown() => CultureInfo.CurrentCulture = _originalCulture;

        [Test]
        public void ABlankSetCanBeMadeForEveryMode([Values] GameMode mode)
        {
            var set = MakeBlankSet(mode);
            var template = (ICollection) Templates.GetMethod("GetTemplate", STATIC).Invoke(null, new object[] { mode });

            Assert.That(Bindings(set).Count(), Is.EqualTo(template.Count));
        }

        [Test]
        public void BindingChoicesKeepTheirIdentityWhenReorderedOrRemoved()
        {
            const string PATH = "Assets/Prefabs/Menu/ProfileList/ControllerEntry.prefab";
            var row = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PATH));
            try
            {
                var view = row.GetComponent(Production("YARG.Menu.ProfileList.ControllerEntryView"));
                var dropdown = ProductionObjects.GetMember(view, "_gameplayBindingSetDropdown");
                var sets = (IList) Activator.CreateInstance(typeof(List<>).MakeGenericType(BindingSet));
                var first = MakeBlankSet(GameMode.FourLaneDrums);
                var second = MakeBlankSet(GameMode.FourLaneDrums);
                sets.Add(first);
                sets.Add(second);

                void Rebuild() => ProductionObjects.Call(
                    target: view.GetType(),
                    name: "PopulateBindingSets",
                    arguments: new[] { dropdown, sets, second, "None", "Unavailable" });

                Rebuild();
                Assert.That(Member(view, "GameplayBindingSet"), Is.SameAs(second));
                Assert.That(Member(dropdown, "value"), Is.EqualTo(2));
                sets.Remove(first);
                Rebuild();
                Assert.That(Member(view, "GameplayBindingSet"), Is.SameAs(second));
                Assert.That(Member(dropdown, "value"), Is.EqualTo(1));
                sets.Clear();
                Rebuild();
                Assert.That(Member(view, "GameplayBindingSet"), Is.Null);
                Assert.That(Member(dropdown, "interactable"), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(row);
            }
        }

        [Test]
        public void CopiesOfTheSameSetGetDifferentNames()
        {
            var original = MakeBlankSet(GameMode.FourLaneDrums);
            var first = Activator.CreateInstance(BindingSet, original);
            Container.GetMethod("AddBindingSet", STATIC).Invoke(null, new[] { first });

            try
            {
                var second = Activator.CreateInstance(BindingSet, original);

                Assert.That(Name(second), Is.Not.EqualTo(Name(first)));
            }
            finally
            {
                Container.GetMethod("DeleteBindingSet", STATIC).Invoke(null, new[] { first });
            }
        }

        [TestCase("control004", null, "cc004")]
        [TestCase("control004", "MidiDevice", "cc004")]
        [TestCase("note036", null, "note036")]
        [TestCase(null, "MidiDevice", null)]
        [TestCase(null, null, null)]
        public void LoadingAMidiSetRenamesOldControlNames(string savedName, string sourceLayout, string expectedName)
        {
            var serialization = Production("YARG.Input.Serialization.MidiControlNameMigration");
            var setType = Production("YARG.Input.Serialization.SerializedReusableBindingSet");
            var bindingType = Production("YARG.Input.Serialization.SerializedReusableControlBinding");
            var singleType = Production("YARG.Input.Serialization.SerializedSingleBinding");
            var midi = Enum.Parse(Family, "MidiDevice");
            var set = Activator.CreateInstance(setType, "Test", midi, GameMode.EliteDrums, "");
            var binding = Activator.CreateInstance(bindingType);
            var single = Activator.CreateInstance(singleType, savedName, sourceLayout);
            ((IList) bindingType.GetField("Controls").GetValue(binding)).Add(single);
            ((IDictionary) setType.GetField("Bindings").GetValue(set)).Add("Drums.Kick", binding);

            serialization.GetMethod("Apply", new[] { setType }).Invoke(null, new[] { set });

            Assert.That(singleType.GetField("ControlName").GetValue(single), Is.EqualTo(expectedName));
        }

        [TestCase("note036", null)]
        [TestCase("note036", "MidiDevice")]
        [TestCase(null, null)]
        public void AnExportedSetCanBeImportedAgain(string controlPath, string sourceLayout)
        {
            var buttonType = Production("YARG.Input.Bindings.ReusableSingleButtonBinding");
            var centerPane = Production("YARG.Menu.ProfileList.BindingSetsCenterPane");
            var serialization = Production("YARG.Input.Serialization.BindingSerialization");
            var button = Activator.CreateInstance(buttonType);
            buttonType.GetProperty("ControlPath").SetValue(button, controlPath);
            buttonType.GetProperty("SourceLayout").SetValue(button, sourceLayout);
            var set = MakeBlankSet(GameMode.EliteDrums, "MidiDevice");
            var kick = Kick(set);
            kick.GetType().GetMethod("AddBinding", new[] { buttonType }).Invoke(kick, new[] { button });
            var settings = centerPane.GetField("_serializationSettings", STATIC).GetValue(null);
            var toJson = settings.GetType().Assembly.GetType("Newtonsoft.Json.JsonConvert")
                .GetMethod("SerializeObject", new[] { typeof(object), settings.GetType() });
            var exported = BindingSet.GetMethod("Serialize").Invoke(set, new object[] { true });
            string path = Path.GetTempFileName();

            try
            {
                File.WriteAllText(path, (string) toJson.Invoke(null, new[] { exported, settings }));

                var import = serialization.GetMethod("DeserializeImport", STATIC).Invoke(null, new object[] { path });
                var imported = Activator.CreateInstance(BindingSet, import);
                var importedButton = ((IEnumerable) Member(Kick(imported), "Bindings")).Cast<object>().Single();

                Assert.That(Member(importedButton, "ControlPath") ?? "", Is.EqualTo(controlPath ?? ""));
                Assert.That(Member(importedButton, "SourceLayout"), Is.EqualTo(sourceLayout));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [TestCase("de-DE", "en-US")]
        [TestCase("en-US", "de-DE")]
        [TestCase("de-DE", "de-DE")]
        public void DecimalSettingsSurviveAChangeOfRegion(string savedIn, string loadedIn)
        {
            var binding = Activator.CreateInstance(AxisBinding);
            AxisBinding.GetProperty("Maximum").SetValue(binding, 0.35f);

            CultureInfo.CurrentCulture = new CultureInfo(savedIn);
            var serialized = AxisBinding.GetMethod("Serialize").Invoke(binding, null);

            Assert.That(LoadMaximum(serialized, loadedIn), Is.EqualTo(0.35f));
        }

        [Test]
        public void DecimalSettingsAlreadySavedWithACommaStillLoad([Values("de-DE", "en-US")] string loadedIn)
        {
            var serialized = AxisBinding.GetMethod("Serialize").Invoke(Activator.CreateInstance(AxisBinding), null);
            var parameters = (Dictionary<string, string>) Member(serialized, "Parameters");
            parameters["Maximum"] = "0,35";

            Assert.That(LoadMaximum(serialized, loadedIn), Is.EqualTo(0.35f));
        }

        private static float LoadMaximum(object serialized, string culture)
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            var loaded = Activator.CreateInstance(AxisBinding, serialized);
            return (float) AxisBinding.GetProperty("Maximum").GetValue(loaded);
        }

        private static object MakeBlankSet(GameMode mode, string family = "Gamepad")
        {
            var controllerFamily = Enum.Parse(Family, family);
            return Templates.GetMethod("MakeBlankBindingSet", STATIC).Invoke(null, new[] { mode, controllerFamily });
        }

        private static object Kick(object set)
        {
            var bindings = Member(set, "Bindings");
            return bindings.GetType().GetProperty("Item").GetValue(bindings, new object[] { "Drums.Kick" });
        }

        private static IEnumerable<object> Bindings(object set) => ((IEnumerable) Member(set, "Bindings")).Cast<object>();

        private static string Name(object set) => (string) Member(set, "Name");

        private static object Member(object target, string name)
        {
            var type = target.GetType();
            return type.GetProperty(name)?.GetValue(target) ?? type.GetField(name)?.GetValue(target);
        }

        private static Type Production(string name) => Type.GetType($"{name}, Assembly-CSharp", throwOnError: true);
    }
}
