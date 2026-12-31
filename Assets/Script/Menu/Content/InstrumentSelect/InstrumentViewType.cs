using System;
using YARG.Localization;
using YARG.Menu.ListMenu;
using YARG.Settings;
using YARG.Venue.Characters;
using YARG.Venue.Instruments;

namespace YARG.Menu.Content.InstrumentSelect
{
    /// <summary>
    /// How a row shows that its instrument applies right now. Same pin the venue menu uses, with the same meaning:
    /// filled for the global assignment, outline for a per-profile one, no pin when it applies to nobody.
    /// </summary>
    public enum InstrumentPinState
    {
        None,
        Profile,
        Global,
    }

    /// <summary>
    /// One instrument row. The list uses a single row prefab for every view type, so the non-selectable role headers
    /// derive from this too and simply carry no descriptor.
    /// </summary>
    public class InstrumentViewType : BaseViewType
    {
        public InstrumentDescriptor Descriptor { get; }

        /// <summary>
        /// Which pin this row shows: <see cref="InstrumentPinState.Global"/> when the instrument is assigned for
        /// everyone, <see cref="InstrumentPinState.Profile"/> when only profiles hold it, otherwise no pin.
        /// </summary>
        public InstrumentPinState Pin { get; }

        private readonly Action<InstrumentDescriptor> _onClick;

        public InstrumentViewType(InstrumentDescriptor descriptor, InstrumentPinState pin,
            Action<InstrumentDescriptor> onClick)
        {
            Descriptor = descriptor;
            Pin = pin;
            _onClick = onClick;
        }

        // Header rows only
        protected InstrumentViewType()
        {
        }

        public override BackgroundType Background => BackgroundType.Normal;

        public override string GetPrimaryText(bool selected)
        {
            // The in-use state is a pin on the row, not a text prefix (the font atlases have no pin glyph)
            return FormatAs(Descriptor.DisplayName, TextType.Bright, selected);
        }

        public override string GetSecondaryText(bool selected) => string.Empty;

        public void ViewClick()
        {
            if (Descriptor == null)
            {
                return;
            }

            _onClick?.Invoke(Descriptor);
        }
    }

    /// <summary>
    /// A non-selectable role grouping label. Navigation skips it, and a filter/refresh fallback must never leave one
    /// selected.
    /// </summary>
    public class InstrumentHeaderViewType : InstrumentViewType
    {
        public string Title { get; }

        public InstrumentHeaderViewType(string title)
        {
            Title = title;
        }

        public override BackgroundType Background => BackgroundType.Category;

        public override bool IsSelectable => false;

        public override string GetPrimaryText(bool selected) => FormatAs(Title, TextType.Secondary, selected);

        public override string GetSecondaryText(bool selected) => string.Empty;

        public static string GetRoleTitle(VenueCharacter.CharacterType role)
        {
            return Localize.Key("Enum.CharacterType", role);
        }
    }
}
