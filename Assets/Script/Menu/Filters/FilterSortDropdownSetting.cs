using System.Linq;
using YARG.Core.Extensions;
using YARG.Core;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Player;
using YARG.Menu.MusicLibrary;
using YARG.Settings.Types;
using YARG.Song;

namespace YARG.Menu.Filters
{
    public class FilterSortDropdownSetting : DropdownSetting<SortAttribute>
    {
        public FilterSortDropdownSetting(System.Action<SortAttribute> onChange)
            : base(SortAttribute.Name, onChange, localizable: false)
        {
        }

        public override void UpdateValues()
        {
            _possibleValues.Clear();
            if (LibrarySortSelection.IsAvailable(mode: MusicLibraryMenu.LibraryMode, sort: SortAttribute.LastPlayed))
            {
                _possibleValues.Add(SortAttribute.LastPlayed);
            }

            foreach (var sort in EnumExtensions<SortAttribute>.Values)
            {
                if (sort == SortAttribute.Unspecified)
                    continue;

                if (sort == SortAttribute.Playable)
                    continue;

                if (sort == SortAttribute.Playcount && PlayerContainer.OnlyHasBotsActive())
                    continue;

                if (sort >= SortAttribute.Instrument)
                    break;

                _possibleValues.Add(sort);
            }

            foreach (var instrument in EnumExtensions<Instrument>.Values)
            {
                if (SongContainer.HasInstrument(instrument))
                    _possibleValues.Add(instrument.ToSortAttribute());

                if (instrument == Instrument.EliteDrums && MidiDrumkitHelper.Instruments.Any(SongContainer.HasInstrument))
                    _possibleValues.Add(SortAttribute.AggregateDrums);
            }
        }

        public override string ValueToString(SortAttribute value)
        {
            return value == SortAttribute.FreeHarmony ? "Free Harmony" : value.ToLocalizedName();
        }
    }
}
