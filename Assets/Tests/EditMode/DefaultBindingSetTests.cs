using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace YARG.Tests.EditMode
{
    public class DefaultBindingSetTests
    {
        private const BindingFlags STATIC = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Type Defaults = Production("YARG.Input.Bindings.ReusableBindingSetDefaults");
        private static readonly Type Templates = Production("YARG.Input.Bindings.ReusableBindingSetTemplates");

        private static IEnumerable<string> DefaultSets() => Defaults.GetFields(STATIC)
            .Where(field => field.FieldType.Name == "ReusableBindingSet").Select(field => field.Name);

        private static IEnumerable<string> TemplateNames() => Templates.GetFields(STATIC)
            .Where(field => field.FieldType.IsGenericType &&
                field.FieldType.GetGenericArguments().Last().Name == "InputActionInfo")
            .Select(field => field.Name);

        [Test]
        public void EveryDefaultSetAndTemplateIsFound()
        {
            Assert.That(DefaultSets(), Is.Not.Empty);
            Assert.That(TemplateNames(), Is.Not.Empty);
        }

        [TestCaseSource(nameof(DefaultSets))]
        public void DefaultSetFilesEachBindingUnderItsOwnAction(string set)
        {
            AssertFiledUnderOwnKey(DefaultBindings(set));
        }

        // RuntimeBindingSet.Add throws on a repeated key or action, which stops the set being used at all
        [TestCaseSource(nameof(DefaultSets))]
        public void DefaultSetBindsEachActionOnce(string set)
        {
            AssertNoRepeats(DefaultBindings(set));
        }

        [TestCaseSource(nameof(TemplateNames))]
        public void TemplateFilesEachActionUnderItsOwnKeyOnce(string template)
        {
            var actions = Entries(Templates.GetField(template, STATIC).GetValue(null))
                .Select(entry => (entry.Key, Info: entry.Value)).ToList();

            AssertFiledUnderOwnKey(actions);
            AssertNoRepeats(actions);
        }

        private static List<(string Key, object Info)> DefaultBindings(string set)
        {
            var bindingSet = Defaults.GetField(set, STATIC).GetValue(null);
            var bindings = bindingSet.GetType().GetProperty("Bindings").GetValue(bindingSet);

            return Entries(bindings).Select(entry => (entry.Key, Get(entry.Value, "Info"))).ToList();
        }

        private static void AssertFiledUnderOwnKey(List<(string Key, object Info)> actions)
        {
            var misfiled = actions.Where(action => (string) Get(action.Info, "Key") != action.Key)
                .Select(action => $"{action.Key} holds {Get(action.Info, "Key")}");

            Assert.That(misfiled, Is.Empty);
        }

        private static void AssertNoRepeats(List<(string Key, object Info)> actions)
        {
            Assert.That(Repeats(actions, action => Get(action.Info, "Key")), Is.Empty, "repeated keys");
            Assert.That(Repeats(actions, action => Get(action.Info, "Action")), Is.Empty, "repeated actions");
        }

        private static IEnumerable<string> Repeats(List<(string Key, object Info)> actions,
            Func<(string Key, object Info), object> selector)
        {
            return actions.GroupBy(selector).Where(group => group.Count() > 1)
                .Select(group => $"{group.Key}: {string.Join(", ", group.Select(action => action.Key))}");
        }

        private static IEnumerable<(string Key, object Value)> Entries(object dictionary)
        {
            foreach (var entry in (IEnumerable) dictionary)
            {
                yield return ((string) Get(entry, "Key"), Get(entry, "Value"));
            }
        }

        private static object Get(object target, string property) =>
            target.GetType().GetProperty(property).GetValue(target);

        // The game's scripts are in the predefined assembly, which a test assembly cannot reference
        private static Type Production(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(name)).First(type => type != null);
    }
}