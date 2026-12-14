using System;
using UnityEngine;
using YARG.Localization;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Moves a card between screens. Implemented by <see cref="CardController"/>, which owns the rebuild; screen
    /// builders only ask for a move.
    /// </summary>
    internal interface ICardNavigator
    {
        void PushScreen(CardScreen screen, RowKey openedFrom);
        void CloseScreen();
        void ShowHome(RowKey focus);
        void ShowResetScreen();
        void Refresh();
    }

    /// <summary>
    /// What kind of row a <see cref="RowKey"/> names.
    /// </summary>
    internal enum RowId
    {
        Ready,
        Link,
        MoveLeft,
        MoveRight,
        Done,
        Cancel,
        DropOut,
        IgnoreDevice,
        SittingOut,
        Profile,
        Option,
        Toggle,
        Stepper,
        Microphone,
    }

    /// <summary>
    /// Names one row on a card screen so it can be selected again after the screen is rebuilt or reopened: the kind
    /// of row, plus the screen, profile, option or mic it stands for when several rows share a kind.
    /// </summary>
    internal readonly struct RowKey : IEquatable<RowKey>
    {
        public readonly RowId Id;
        public readonly object Item;

        public RowKey(RowId id, object item = null)
        {
            Id = id;
            Item = item;
        }

        public static RowKey LinkTo(CardScreen screen) => new(RowId.Link, screen);

        public static implicit operator RowKey(RowId id) => new(id);

        public bool Equals(RowKey other) => Id == other.Id && Equals(Item, other.Item);

        public override bool Equals(object obj) => obj is RowKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Id, Item);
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
            var key = RowKey.LinkTo(screen);
            return _view.AddScreenLinkButton(
                key: key,
                body: body.Text,
                picked: () => _navigator.PushScreen(screen, key),
                enabled: enabled,
                height: height,
                wrapIfLong: body.WrapIfLong,
                header: header,
                bodyColor: body.Color);
        }

        public void AddOptionRow(object option, string label, bool isCurrent, Action pick)
        {
            var row = _view.AddWrappingButton(
                key: new RowKey(RowId.Option, option),
                body: label,
                picked: () =>
                {
                    pick();
                    _navigator.CloseScreen();
                });
            if (isCurrent)
            {
                _view.MarkCurrent(row);
            }
        }

        public void AddDoneRow()
        {
            _view.AddButton(
                key: RowId.Done,
                body: Localize.Key("Menu.DifficultySelect.Done"),
                picked: _navigator.CloseScreen);
        }
    }
}
