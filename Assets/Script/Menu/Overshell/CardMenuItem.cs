using System;
using System.Collections.Generic;
using UnityEngine;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Song;
using YARG.Menu.MusicLibrary;

namespace YARG.Menu.Overshell
{
    internal enum CardMenuItemKind
    {
        Button,
        Label,
        Toggle,
        Stepper,
    }

    internal enum CardRowStyle
    {
        Normal,
        Small,
        Ready,
        Profile,
    }

    /// <summary>
    /// Plain data for one row on a band card: what it says, how it looks, and what happens when it is used.
    /// A row with a <see cref="FocusKey"/> is selected when the card returns from the submenu it opened.
    /// </summary>
    internal sealed class CardMenuItem
    {
        public CardMenuItemKind Kind { get; private set; }
        public string Header { get; set; }
        public string Body { get; set; }
        public CardRowStyle Style { get; set; }
        public float? Height { get; set; }
        public bool IsEnabled { get; set; } = true;
        public Color? TextColor { get; set; }
        public bool WrapIfLong { get; set; }
        public bool WrapText { get; set; }
        public bool AllowTinyText { get; set; }
        public YargProfile Avatar { get; set; }
        public string FocusKey { get; set; }

        public Action Picked { get; private set; }
        public Func<bool> IsOn { get; private set; }
        public Action<bool> Toggled { get; private set; }
        public Func<string> Value { get; private set; }
        public Action<int> Stepped { get; private set; }

        public DifficultyRing RingTemplate { get; set; }
        public IReadOnlyList<Instrument> RingInstruments { get; set; }
        public Instrument RingCurrent { get; set; }
        public SongEntry RingSong { get; set; }

        public static CardMenuItem Button(string body, Action picked, bool enabled = true)
        {
            return new CardMenuItem
            {
                Kind = CardMenuItemKind.Button,
                Body = body,
                Picked = picked,
                IsEnabled = enabled,
            };
        }

        public static CardMenuItem Button(string header, string body, Action picked, bool enabled = true)
        {
            var item = Button(body, picked, enabled);
            item.Header = header;
            return item;
        }

        public static CardMenuItem Label(string text)
        {
            return new CardMenuItem
            {
                Kind = CardMenuItemKind.Label,
                Body = text,
                IsEnabled = false,
            };
        }

        public static CardMenuItem Toggle(string label, Func<bool> isOn, Action<bool> toggled)
        {
            return new CardMenuItem
            {
                Kind = CardMenuItemKind.Toggle,
                Body = label,
                IsOn = isOn,
                Toggled = toggled,
            };
        }

        public static CardMenuItem Stepper(string header, Func<string> value, Action<int> stepped)
        {
            return new CardMenuItem
            {
                Kind = CardMenuItemKind.Stepper,
                Header = header,
                Value = value,
                Stepped = stepped,
            };
        }
    }

    /// <summary>
    /// Everything one band card shows for its current screen. <see cref="FocusItem"/> is selected even when the
    /// card is rebuilt on the same screen; <see cref="DefaultItem"/> is selected when the card opens a screen,
    /// unless a previous selection is being restored.
    /// </summary>
    internal sealed class CardContent
    {
        private readonly List<CardMenuItem> _items = new();

        public string HeaderText { get; set; }
        public YargProfile HeaderProfile { get; set; }
        public bool IsHeaderReady { get; set; }
        public IReadOnlyList<CardMenuItem> Items => _items;
        public CardMenuItem FocusItem { get; set; }
        public CardMenuItem DefaultItem { get; set; }

        public CardMenuItem Add(CardMenuItem item)
        {
            _items.Add(item);
            return item;
        }

        public void Clear()
        {
            _items.Clear();
            HeaderText = null;
            HeaderProfile = null;
            IsHeaderReady = false;
            FocusItem = null;
            DefaultItem = null;
        }
    }
}
