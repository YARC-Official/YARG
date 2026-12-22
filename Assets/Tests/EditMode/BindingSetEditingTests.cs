using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using YARG.Core;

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

        private static object MakeBlankSet(GameMode mode)
        {
            var gamepad = Enum.Parse(Family, "Gamepad");
            return Templates.GetMethod("MakeBlankBindingSet", STATIC).Invoke(null, new[] { mode, gamepad });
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
