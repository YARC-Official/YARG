using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Reaches types and members in the predefined Assembly-CSharp assembly, which this test
    /// assembly cannot reference.
    /// </summary>
    internal static class ProductionObjects
    {
        private const BindingFlags ANY_MEMBER = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        public static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(name))
            .First(type => type != null);

        public static object GetMember(object target, string name)
        {
            var type = target as Type ?? target.GetType();
            var instance = target is Type ? null : target;
            var field = FindField(type, name);
            return field != null
                ? field.GetValue(instance)
                : FindInHierarchy(type, owner => owner.GetProperty(name, ANY_MEMBER)).GetValue(instance);
        }

        public static void SetMember(object target, string name, object value)
        {
            var type = target as Type ?? target.GetType();
            FindField(type, name).SetValue(target is Type ? null : target, value);
        }

        public static object Call(object target, string name, params object[] arguments)
        {
            var type = target as Type ?? target.GetType();
            var method = FindInHierarchy(type, owner => owner.GetMethods(ANY_MEMBER)
                .FirstOrDefault(candidate => candidate.Name == name &&
                    candidate.GetParameters().Length == arguments.Length));
            try
            {
                return method.Invoke(target is Type ? null : target, arguments);
            }
            catch (TargetInvocationException exception)
            {
                throw exception.InnerException;
            }
        }

        public static void SetSetting(object settings, string name, object value)
        {
            var setting = GetMember(settings, name);
            var property = setting.GetType().GetProperty("Value");
            property.SetValue(setting, value is string text ? Enum.Parse(property.PropertyType, text) : value);
        }

        public static void FillEmptyComponents(Component component)
        {
            for (var type = component.GetType(); type != typeof(MonoBehaviour); type = type.BaseType)
            {
                foreach (var field in type.GetFields(ANY_MEMBER))
                {
                    bool isEmptyComponent = !field.IsStatic &&
                        typeof(Component).IsAssignableFrom(field.FieldType) &&
                        !field.FieldType.IsAbstract &&
                        (Component) field.GetValue(component) == null;
                    if (isEmptyComponent)
                    {
                        var child = new GameObject(field.Name, typeof(RectTransform));
                        child.SetActive(false);
                        child.transform.SetParent(component.transform);
                        var filled = typeof(Transform).IsAssignableFrom(field.FieldType)
                            ? child.transform
                            : child.AddComponent(field.FieldType);
                        field.SetValue(component, filled);
                    }
                }
            }
        }

        private static FieldInfo FindField(Type type, string name) =>
            FindInHierarchy(type, owner => owner.GetField(name, ANY_MEMBER)) ??
            FindInHierarchy(type, owner => owner.GetField($"<{name}>k__BackingField", ANY_MEMBER));

        private static T FindInHierarchy<T>(Type type, Func<Type, T> find) where T : class
        {
            for (var owner = type; owner != null; owner = owner.BaseType)
            {
                var found = find(owner);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }
    }
}
