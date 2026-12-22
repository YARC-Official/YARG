using System;
using System.Linq;
using NUnit.Framework;

namespace YARG.Tests.EditMode
{
    // KeyboardModel lives in the predefined Assembly-CSharp assembly, which this test assembly cannot reference, so
    // it is driven through reflection like OvershellLogicTests does.
    public class OnScreenKeyboardTests
    {
        private static readonly Type ModelType = Production("YARG.Menu.OnScreenKeyboard.KeyboardModel");
        private static readonly Type KeyType = Production("YARG.Menu.OnScreenKeyboard.KeyboardKey");
        private static readonly Type CaseModeType = Production("YARG.Menu.OnScreenKeyboard.CaseMode");
        private static readonly Type LayoutType = Production("YARG.Menu.OnScreenKeyboard.KeyboardLayout");

        private sealed class Keyboard
        {
            private readonly object _model;

            public Keyboard(string text = "", int maxLength = 0, string caseMode = "Lower")
            {
                _model = Activator.CreateInstance(ModelType, text, maxLength, Enum.Parse(CaseModeType, caseMode));
            }

            public string Text => (string) Get("Text");
            public string View => Get("View").ToString();
            public int Row => (int) Get("Row");
            public int Column => (int) Get("Column");
            public string Group => (string) Get("Group");

            public string Press(params string[] keys)
            {
                string result = "None";
                foreach (var key in keys)
                {
                    result = ModelType.GetMethod("Apply")
                        .Invoke(_model, new[] { Enum.Parse(KeyType, key), (object) false })
                        .ToString();
                }

                return result;
            }

            public void TypeCapital(int index)
            {
                ModelType.GetMethod("Type").Invoke(_model, new object[] { index, true });
            }

            private object Get(string property) => ModelType.GetProperty(property).GetValue(_model);
        }

        [Test]
        public void TypesAWordWithTheFretsAndTheBottomRow()
        {
            var keyboard = new Keyboard(caseMode: "Words");
            keyboard.Press("Yellow");                  // letters
            keyboard.Press("Up", "Orange", "Orange");  // I
            keyboard.Press("Orange", "Orange");        // r
            keyboard.Press("Blue", "Orange");          // o
            keyboard.Press("Blue", "Blue");            // n
            keyboard.Press("Down", "Down", "Yellow");  // space, from the bottom row
            keyboard.Press("Up", "Up");
            keyboard.Press("Blue", "Yellow");          // M

            Assert.AreEqual("Iron M", keyboard.Text);
        }

        [Test]
        public void RedAtTheRootClosesAndKeepsTheText()
        {
            var keyboard = new Keyboard("abc");
            keyboard.Press("Yellow", "Red");

            Assert.AreEqual("Root", keyboard.View);
            Assert.AreEqual("Done", keyboard.Press("Red"));
            Assert.AreEqual("abc", keyboard.Text);
        }

        [Test]
        public void ClearEmptiesTheFieldAndStaysOpen()
        {
            var keyboard = new Keyboard("abc");

            Assert.AreEqual("Changed", keyboard.Press("Blue"));
            Assert.AreEqual(string.Empty, keyboard.Text);
            Assert.AreEqual("Root", keyboard.View);
        }

        [Test]
        public void HoldingTypesACapital()
        {
            var keyboard = new Keyboard();
            keyboard.Press("Yellow", "Blue");          // opens "mno"
            keyboard.TypeCapital(0);

            Assert.AreEqual("M", keyboard.Text);
        }

        [Test]
        public void TheLastLetterGroupEndsWithAnApostrophe()
        {
            var keyboard = new Keyboard(caseMode: "Words");
            keyboard.Press("Yellow");
            keyboard.Press("Up", "Blue", "Yellow");    // D
            keyboard.Press("Blue", "Orange");          // o
            keyboard.Press("Blue", "Blue");            // n
            keyboard.Press("Down", "Orange", "Orange"); // '
            keyboard.Press("Down", "Yellow", "Blue");  // t

            Assert.AreEqual("Don't", keyboard.Text);
        }

        [Test]
        public void DrumsMoveBetweenColumnsWithTheKick()
        {
            var keyboard = new Keyboard();
            keyboard.Press("Green");                   // letters
            keyboard.Press("Up", "CycleColumn", "Green"); // opens "ghi"
            keyboard.Press("CycleColumn", "Green");    // i

            Assert.AreEqual("i", keyboard.Text);
        }

        [Test]
        public void TheBottomRowDeletesAndShifts()
        {
            var keyboard = new Keyboard("ab");
            keyboard.Press("Down", "Blue");            // delete
            Assert.AreEqual("a", keyboard.Text);

            keyboard.Press("Orange", "Up", "Yellow", "Blue", "Yellow"); // shift, then "m"
            Assert.AreEqual("aM", keyboard.Text);
        }

        [Test]
        public void NoGridRepeatsSpace()
        {
            foreach (var name in new[] { "Letters", "Symbols" })
            {
                var grid = LayoutType.GetField(name).GetValue(null);
                var cell = grid.GetType().GetMethod("Cell");
                var cells = Enumerable.Range(0, 9).Select(i => (string) cell.Invoke(grid, new object[] { i / 3, i % 3 }));

                Assert.IsFalse(cells.Any(c => c.Contains(' ')), name);
            }
        }

        [Test]
        public void TheHighlightStaysOnAShortGroupsCharacters()
        {
            var keyboard = new Keyboard();
            keyboard.Press("Yellow", "Down", "Orange"); // opens "yz'"
            Assert.AreEqual("yz'", keyboard.Group);

            keyboard.Press("Right", "Right", "Right");
            Assert.AreEqual(2, keyboard.Column);
        }

        private static Type Production(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(name)).First(type => type != null);
    }
}
