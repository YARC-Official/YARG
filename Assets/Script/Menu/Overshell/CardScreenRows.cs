using System;
using UnityEngine;
using YARG.Localization;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Moves a card between screens. Implemented by <see cref="CardController"/>, which owns the screen stack's
    /// rebuild; screen builders only ask for a move.
    /// </summary>
    internal interface ICardNavigator
    {
        void PushScreen(CardScreen screen, string focusKey);
        void PopScreen();
        void ShowChangedScreen();
        void Rebuild();
        void RebuildFromCurrentTop();
    }

    /// <summary>
    /// The body text of a row and how it is drawn.
    /// </summary>
    internal readonly struct RowBody
    {
        public readonly string Text;
        public readonly Color? Color;
        public readonly bool WrapIfLong;

        public RowBody(string text, Color? color, bool wrapIfLong)
        {
            Text = text;
            Color = color;
            WrapIfLong = wrapIfLong;
        }

        public static RowBody Plain(string text) => new(text, null, false);

        public static RowBody Wrapped(string text) => new(text, null, true);
    }

    /// <summary>
    /// Adds the rows every card screen shares: links to another screen, picks from a list, and Done.
    /// </summary>
    internal sealed class CardScreenRows
    {
        /// <summary>The focus key of the main screen's Ready row.</summary>
        internal const string READY_KEY = "Ready";

        private readonly CardView _view;
        private readonly ICardNavigator _navigator;

        public CardScreenRows(CardView view, ICardNavigator navigator)
        {
            _view = view;
            _navigator = navigator;
        }

        public CardRow AddScreenRow(string header, RowBody body, CardScreen screen, bool enabled = true,
            float height = CardView.TWO_LINE_ROW_HEIGHT)
        {
            string key = screen.ToString();
            return _view.AddButton(
                body: body.Text,
                picked: () => _navigator.PushScreen(screen, key),
                enabled: enabled,
                height: height,
                wrapIfLong: body.WrapIfLong,
                focusKey: enabled ? key : null,
                header: header,
                bodyColor: body.Color);
        }

        public void AddOptionRow(string label, bool isCurrent, Action pick)
        {
            var row = _view.AddButton(
                body: label,
                picked: () =>
                {
                    pick();
                    _navigator.PopScreen();
                },
                wrapIfLong: true);
            if (isCurrent)
            {
                _view.MarkCurrent(row);
            }
        }

        public void AddDoneRow()
        {
            _view.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Done"),
                picked: _navigator.PopScreen);
        }
    }
}
