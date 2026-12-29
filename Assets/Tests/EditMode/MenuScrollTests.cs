using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using static YARG.Tests.EditMode.ProductionObjects;
using Object = UnityEngine.Object;

namespace YARG.Tests.EditMode
{
    public class MenuScrollTests
    {
        private static readonly Type Updater = Find("YARG.Menu.Navigation.ScrollViewNavigationUpdater");
        private static readonly Type Navigatable = Find("YARG.Menu.Navigation.RuntimeNavigatable");
        private ScrollRect _scroll;

        [SetUp]
        public void SetUp()
        {
            var root = new GameObject("Menu", typeof(RectTransform), typeof(ScrollRect));
            _scroll = root.GetComponent<ScrollRect>();
            _scroll.viewport = (RectTransform) root.transform;
            _scroll.viewport.sizeDelta = new Vector2(400, 300);
            _scroll.content = CreateRow(parent: _scroll.viewport, top: 0, height: 1000);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_scroll.gameObject);

        [TestCase(0, false)]
        [TestCase(300, false)]
        [TestCase(300, true)]
        public void ReturningToFirstRowRevealsItsHeading(int top, bool nested)
        {
            CreateRow(parent: _scroll.content, top: top, height: 70);
            var hidden = CreateRow(parent: _scroll.content, top: top, height: 70);
            hidden.gameObject.SetActive(false);
            var row = CreateRow(parent: _scroll.content, top: top + 70, height: 98);
            var item = nested ? CreateRow(parent: row, top: 20, height: 50) : row;
            var selection = item.gameObject.AddComponent(Navigatable);
            _scroll.content.anchoredPosition = Vector2.up * (top + 70);

            Call(Updater, "ScrollToSelection", selection);

            Assert.That(_scroll.content.anchoredPosition.y, Is.EqualTo(top).Within(0.01f));
        }

        [TestCase(98, 98)]
        [TestCase(400, 98)]
        [TestCase(0, 0)]
        public void OrdinaryRowsScrollOnlyAsFarAsNeeded(int start, int expected)
        {
            var first = CreateRow(parent: _scroll.content, top: 0, height: 98);
            first.gameObject.AddComponent(Navigatable);
            var next = CreateRow(parent: _scroll.content, top: 98, height: 98);
            var selection = next.gameObject.AddComponent(Navigatable);
            _scroll.content.anchoredPosition = Vector2.up * start;

            Call(Updater, "ScrollToSelection", selection);

            Assert.That(_scroll.content.anchoredPosition.y, Is.EqualTo(expected).Within(0.01f));
        }

        [Test]
        public void OnlyNavigationAutomaticallyRevealsTheFirstHeading()
        {
            var updater = _scroll.gameObject.AddComponent(Updater);
            Call(updater, "Awake");
            var group = GetMember(updater, "_navigationGroup");
            var origin = Find("YARG.Menu.Navigation.SelectionOrigin");
            CreateRow(parent: _scroll.content, top: 0, height: 70);
            var first = CreateRow(parent: _scroll.content, top: 70, height: 98);
            var second = CreateRow(parent: _scroll.content, top: 168, height: 98);
            var firstControl = first.gameObject.AddComponent(Navigatable);
            var secondControl = second.gameObject.AddComponent(Navigatable);
            Call(group, "InsertNavigatable", 0, firstControl);
            Call(group, "InsertNavigatable", 1, secondControl);
            _scroll.content.anchoredPosition = Vector2.up * 70;

            Call(group, "SelectAt", 0, Enum.Parse(origin, "Mouse"));
            Call(group, "SelectAt", 1, Enum.Parse(origin, "Programmatically"));
            Assert.That(_scroll.content.anchoredPosition.y, Is.EqualTo(70).Within(0.01f));

            Call(group, "SelectAt", 0, Enum.Parse(origin, "Navigation"));
            Assert.That(_scroll.content.anchoredPosition.y, Is.Zero.Within(0.01f));
        }

        [Test]
        public void ReorderingControlsPreservesFocusUntilTheSelectedControlIsRemoved()
        {
            var group = _scroll.gameObject.AddComponent(Find("YARG.Menu.Navigation.NavigationGroup"));
            var first = CreateRow(parent: _scroll.content, top: 0, height: 80).gameObject.AddComponent(Navigatable);
            var second = CreateRow(parent: _scroll.content, top: 80, height: 80).gameObject.AddComponent(Navigatable);
            var controls = Array.CreateInstance(Navigatable, 2);
            controls.SetValue(first, 0);
            controls.SetValue(second, 1);
            Call(group, "RefreshNavigatables", controls);
            Call(group, "SelectLast", Enum.Parse(Find("YARG.Menu.Navigation.SelectionOrigin"), "Navigation"));

            Array.Reverse(controls);
            Call(group, "RefreshNavigatables", controls);
            Assert.That(GetMember(group, "SelectedBehaviour"), Is.SameAs(second));
            Assert.That(GetMember(group, "SelectedIndex"), Is.EqualTo(0));

            var remaining = Array.CreateInstance(Navigatable, 1);
            remaining.SetValue(first, 0);
            Call(group, "RefreshNavigatables", remaining);
            Assert.That(GetMember(group, "SelectedBehaviour"), Is.Null);
            Assert.That(GetMember(second, "NavigationGroup"), Is.Null);
        }

        [Test]
        public void RefocusingAGroupKeepsSelectionAndReusesButtonNavigation()
        {
            var group = _scroll.gameObject.AddComponent(Find("YARG.Menu.Navigation.NavigationGroup"));
            var controls = Find("YARG.Menu.Navigation.ControlNavigation");
            var first = CreateRow(parent: _scroll.content, top: 0, height: 80);
            var second = CreateRow(parent: _scroll.content, top: 80, height: 80);
            var button = second.gameObject.AddComponent<Button>();
            first.gameObject.AddComponent<Button>();
            CreateRow(parent: first, top: 0, height: 80).name = "Selection Outline";
            CreateRow(parent: second, top: 0, height: 80).name = "Selection Outline";
            int clicks = 0;
            button.onClick.AddListener(() => clicks++);

            try
            {
                Call(controls, "AddButtons", group, _scroll.content.gameObject, true);
                Call(group, "Focus");
                Assert.That(GetMember(group, "SelectedIndex"), Is.EqualTo(0));
                Call(group, "SelectLast", Enum.Parse(Find("YARG.Menu.Navigation.SelectionOrigin"), "Navigation"));
                var selected = GetMember(group, "SelectedBehaviour");
                Call(group, "Focus");
                Assert.That(GetMember(group, "SelectedBehaviour"), Is.SameAs(selected));
                button.interactable = false;
                Call(group, "ConfirmSelection");
                Assert.That(clicks, Is.Zero);

                Call(group, "ClearNavigatables");
                Call(controls, "AddButtons", group, _scroll.content.gameObject, true);
                Assert.That(GetMember(group, "Count"), Is.EqualTo(1));
                button.interactable = true;
                Assert.That(Call(controls, "ForButton", button, true), Is.SameAs(selected));
                Call(selected, "Confirm");
                Assert.That(clicks, Is.EqualTo(1));
            }
            finally
            {
                Call(group, "RemoveNavGroupFromStack");
            }
        }

        [Test]
        public void SelectionTakesPriorityWhenHeadingAndRowCannotFitTogether()
        {
            CreateRow(parent: _scroll.content, top: 0, height: 270);
            var row = CreateRow(parent: _scroll.content, top: 270, height: 100);
            var selection = row.gameObject.AddComponent(Navigatable);

            Call(Updater, "ScrollToSelection", selection);

            Assert.That(_scroll.content.anchoredPosition.y, Is.EqualTo(70).Within(0.01f));
        }

        private static RectTransform CreateRow(RectTransform parent, float top, float height)
        {
            var row = new GameObject("Row", typeof(RectTransform)).GetComponent<RectTransform>();
            row.SetParent(parent, false);
            row.anchorMin = row.anchorMax = row.pivot = Vector2.up;
            row.sizeDelta = new Vector2(400, height);
            row.anchoredPosition = Vector2.down * top;
            return row;
        }
    }
}
