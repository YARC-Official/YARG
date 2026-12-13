using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using YARG.Career;
using YARG.Localization;
using YARG.Settings.Types;

namespace YARG.Settings.Metadata
{
    /// <summary>
    /// Tour editor fields for venues and the content warnings of <see cref="CareerValidation"/>.
    /// </summary>
    public partial class TourPresetSubTab
    {
        private sealed class CareerChoiceSetting : DropdownSetting<int>
        {
            private readonly Func<int, string> _formatter;

            public CareerChoiceSetting(int value, Action<int> onChange, Func<int, string> formatter)
                : base(value, onChange, localizable: false)
            {
                _formatter = formatter;
            }

            public override string ValueToString(int value) => _formatter(value);
        }

        private IEnumerable<TourPresetPreviewBuilder.Field> ShowFanFields(TourShow show, bool editable)
        {
            yield return new TourPresetPreviewBuilder.Field(FieldText("City"), new StringSetting(show.City ?? string.Empty, value =>
            {
                show.City = string.IsNullOrWhiteSpace(value) ? null : value;
                Save();
            }), editable);

            yield return new TourPresetPreviewBuilder.Field(FieldText("VenueName"), new StringSetting(show.VenueName ?? string.Empty, value =>
            {
                show.VenueName = string.IsNullOrWhiteSpace(value) ? null : value;
                Save();
            }), editable);
        }

        /// <summary>Read-only warning rows, shown first in the show's editor.</summary>
        private IEnumerable<TourPresetPreviewBuilder.Field> ShowWarningFields(TourShow show)
        {
            foreach (var issue in ShowIssues(show))
            {
                yield return new TourPresetPreviewBuilder.Field(FieldText("Warning"), new StringSetting(DescribeIssue(issue)), editable: false);
            }
        }

        /// <summary>" [!] ..." after the show's summary row when it has a content mistake.</summary>
        private string ShowWarningSummary(TourShow show)
        {
            var issue = ShowIssues(show).FirstOrDefault();
            return issue is null ? string.Empty : Localize.KeyFormat(TOUR_EDITOR_KEY + ".WarningSummary",
                DescribeIssue(issue));
        }

        private List<CareerIssue> ShowIssues(TourShow show)
        {
            if (_presetRef is null)
            {
                return new List<CareerIssue>();
            }

            var index = _presetRef.Shows.ToList().IndexOf(show);
            return CareerValidation.Validate(_presetRef).Where(issue => issue.ShowIndex == index).ToList();
        }

        private static string DescribeIssue(CareerIssue issue)
        {
            const string KEY = TOUR_EDITOR_KEY + ".Issue.";
            var text = issue.Type switch
            {
                CareerIssueType.UnreachableShow => Localize.KeyFormat(
                    KEY + "Unreachable." + issue.UnlockType,
                    issue.Required.ToString("N0"), issue.Available.ToString("N0")),
                CareerIssueType.NoFanSongs => Localize.KeyFormat(KEY + "NoFanSongs", issue.Required.ToString("N0")),
                CareerIssueType.DuplicateSongId => Localize.Key(KEY + "DuplicateSongId"),
                CareerIssueType.DuplicateShowId => Localize.Key(KEY + "DuplicateShowId"),
                CareerIssueType.TourSetlistUnsupported => Localize.Key(KEY + "TourSetlist"),
                CareerIssueType.SongSpeedOutOfRange => Localize.KeyFormat(KEY + "SongSpeed", FormatNumber(issue.Value)),
                CareerIssueType.SetlistSizeOutOfRange => Localize.KeyFormat(KEY + "SetlistSize",
                    FormatNumber(issue.Value), issue.Available),
                CareerIssueType.EncoreNeverPlayed => Localize.Key(KEY + "EncoreNeverPlayed"),
                CareerIssueType.EncoreBarInvalid => Localize.KeyFormat(KEY + "EncoreBar", FormatNumber(issue.Value)),
                _ => issue.Type.ToString(),
            };

            return issue.SongIndex >= 0
                ? Localize.KeyFormat(KEY + "Song", issue.SongIndex + 1, text)
                : text;
        }

        private static string FormatNumber(float? value) =>
            value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

        private static bool TryParseNumber(string text, out float value)
        {
            return float.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture,
                out value) && !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
