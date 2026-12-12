using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Career;
using YARG.Core.Game;
using YARG.Settings.Types;

namespace YARG.Settings.Metadata
{
    /// <summary>
    /// Career editor fields for the Phase B show conditions (show: forced modifiers, minimum song speed,
    /// mystery setlist, setlist size, encore star bar; song: encore). Same stock setting rows as the other
    /// fields (see PresetSubTab.Career.Fans.cs); the session length (playlist) field already exists.
    /// </summary>
    public partial class TourPresetSubTab
    {
        private IEnumerable<TourPresetPreviewBuilder.Field> ShowSetlistFields(TourShow show, bool editable)
        {
            // Modifier names, comma separated (e.g. "AllStrums, NoKicks"); empty for none. Anything that is
            // not a modifier name keeps the saved value.
            yield return new TourPresetPreviewBuilder.Field(FieldText("ForcedModifiers"),
                new StringSetting(FormatModifiers(show.ForcedModifiers), value =>
                {
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        show.ForcedModifiers = null;
                    }
                    else if (Enum.TryParse<Modifier>(string.Join(",", value.Split(new[] { ',', ' ' },
                        StringSplitOptions.RemoveEmptyEntries)), true, out var modifiers))
                    {
                        show.ForcedModifiers = modifiers == Modifier.None ? null : modifiers;
                    }
                    else
                    {
                        return;
                    }

                    Save();
                }), editable);

            // 0 = no minimum.
            yield return new TourPresetPreviewBuilder.Field(FieldText("MinSongSpeed"),
                new IntSetting(show.MinSongSpeed ?? 0, min: 0, max: 5000, onChange: value =>
                {
                    show.MinSongSpeed = value <= 0 ? null : value;
                    Save();
                }), editable);

            yield return new TourPresetPreviewBuilder.Field(FieldText("Mystery"), new ToggleSetting(show.Mystery, value =>
            {
                show.Mystery = value;
                Save();
            }), editable);

            // 0 = the whole set.
            yield return new TourPresetPreviewBuilder.Field(FieldText("SetlistSize"),
                new IntSetting(show.SetlistSize ?? 0, min: 0, max: 100, onChange: value =>
                {
                    show.SetlistSize = value <= 0 ? null : value;
                    Save();
                }), editable);

            yield return new TourPresetPreviewBuilder.Field(FieldText("EncoreMinStars"),
                new StringSetting(FormatNumber(show.EncoreMinStars), value =>
                {
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        show.EncoreMinStars = null;
                    }
                    else if (TryParseNumber(value, out var stars))
                    {
                        show.EncoreMinStars = stars;
                    }
                    else
                    {
                        return;
                    }

                    Save();
                }), editable);
        }

        private IEnumerable<TourPresetPreviewBuilder.Field> SongSetlistFields(SongFilterState state, bool editable)
        {
            var song = state.CareerSong;
            yield return new TourPresetPreviewBuilder.Field(FieldText("IsEncore"), new ToggleSetting(song.IsEncore, value =>
            {
                song.IsEncore = value;
                Save();
                state.SummaryChanged?.Invoke();
            }), editable);
        }

        private static string FormatModifiers(Modifier? modifiers)
        {
            return modifiers is { } set && set != Modifier.None
                ? string.Join(", ", TourShowRules.Flags(set).Select(modifier => modifier.ToString()))
                : string.Empty;
        }
    }
}
