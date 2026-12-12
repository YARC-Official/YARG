using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Career;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Dialogs;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Scores;

namespace YARG.Menu.Career
{
    /// <summary>
    /// The band sheet and the show history, shown in the stock list dialog: its scrolling list holds plain
    /// text lines instead of buttons. Every number comes from <see cref="CareerBandSheet"/>, derived when
    /// the dialog opens.
    /// </summary>
    public static class CareerBandSheetDialogs
    {
        private const float LINE_SIZE = 24f;
        private const float SMALL_SIZE = 20f;

        public static void ShowSheet(CareerBand band)
        {
            var careers = ScoreContainer.Careers;
            if (careers is null || band is null || DialogManager.Instance.IsDialogShowing)
            {
                return;
            }

            var sheet = CareerBandSheet.Load(careers, band.Id, CareerBands.AllTours());
            var dialog = DialogManager.Instance.ShowList(band.Name);
            dialog.ClearButtons();

            foreach (var line in SheetLines(careers, band, sheet))
            {
                AddLine(dialog, line, LINE_SIZE);
            }

            dialog.AddDialogButton("Menu.Career.Sheet.HistoryButton", MenuData.Colors.BrightButton,
                () => SwitchTo(() => ShowHistory(band)).Forget());
            dialog.AddDialogButton("Menu.Common.Close", MenuData.Colors.CancelButton,
                DialogManager.Instance.ClearDialog);

            FollowSelection(dialog);
        }

        public static void ShowHistory(CareerBand band)
        {
            var careers = ScoreContainer.Careers;
            if (careers is null || band is null || DialogManager.Instance.IsDialogShowing)
            {
                return;
            }

            var sheet = CareerBandSheet.Load(careers, band.Id, CareerBands.AllTours());
            var dialog = DialogManager.Instance.ShowList(Localize.KeyFormat("Menu.Career.Sheet.HistoryTitle", band.Name));
            dialog.ClearButtons();

            foreach (var line in HistoryLines(band, sheet))
            {
                AddLine(dialog, line, SMALL_SIZE);
            }

            dialog.AddDialogButton("Menu.Career.Sheet.SheetButton", MenuData.Colors.BrightButton,
                () => SwitchTo(() => ShowSheet(band)).Forget());
            dialog.AddDialogButton("Menu.Common.Close", MenuData.Colors.CancelButton,
                DialogManager.Instance.ClearDialog);

            FollowSelection(dialog);
        }

        /// <summary>
        /// The sheet as text lines, one list entry each.
        /// </summary>
        public static List<string> SheetLines(CareerDatabase careers, CareerBand band, CareerBandSheet sheet)
        {
            var lines = new List<string>();

            var rank = $"<b>{RankName(sheet.Rank)}</b>  ·  " +
                Localize.KeyFormat("Menu.Career.HeaderFans", sheet.Fans.ToString("N0"));
            rank = sheet.NextRank is { } next
                ? Localize.KeyFormat("Menu.Career.HeaderJoin", rank,
                    Localize.KeyFormat("Menu.Career.Sheet.NextRank", next.fansNeeded.ToString("N0"), RankName(next.rank)))
                : Localize.KeyFormat("Menu.Career.HeaderJoin", rank, Localize.Key("Menu.Career.Sheet.TopRank"));
            lines.Add(rank);

            var notSet = Localize.Key("Menu.Career.Sheet.NotSet");
            lines.Add(string.Join("  ·  ",
                Localize.KeyFormat("Menu.Career.Sheet.Hometown", Blank(band.Hometown) ? notSet : band.Hometown.Trim()),
                Localize.KeyFormat("Menu.Career.Sheet.Founded", band.CreatedAt.ToString("d", CultureInfo.CurrentCulture))));

            var members = CareerBands.MemberNames(careers, band.Id);
            lines.Add(Localize.KeyFormat("Menu.Career.Band.Members", members.Count == 0
                ? Localize.Key("Menu.Career.Band.NoMembers")
                : Localize.List(members)));

            lines.Add(Localize.KeyFormat("Menu.Career.Sheet.Totals", sheet.CareersPlayed, sheet.ShowsPlayed,
                sheet.TotalStars, sheet.ContractsMet, sheet.ContractShows));

            if (sheet.Members.Count > 0)
            {
                lines.Add($"<b>{Localize.Key("Menu.Career.Sheet.MemberRecords")}</b>");
                lines.AddRange(sheet.Members.Select(MemberLine));
            }

            if (sheet.ShowsPlayed == 0)
            {
                lines.Add(Localize.Key("Menu.Career.Sheet.NoShows"));
            }

            return lines;
        }

        private static string MemberLine(CareerBandSheet.MemberRecord member)
        {
            var name = PlayerContainer.GetProfileById(member.ProfileId)?.Name ?? Localize.Key("Menu.Career.Sheet.UnknownPlayer");
            if (member.Shows == 0)
            {
                return Localize.KeyFormat("Menu.Career.Sheet.Member", name, Localize.Key("Menu.Career.Sheet.MemberNoShows"));
            }

            var parts = new List<string>
            {
                Localize.KeyFormat("Menu.Career.Sheet.MemberShows", member.Shows),
                Localize.List(member.Instruments.Select(played =>
                    Localize.KeyFormat("Menu.Career.Sheet.MemberInstrument", played.instrument.ToLocalizedName(), played.shows))),
            };

            if (member.AverageAccuracy is { } accuracy)
            {
                parts.Add(Localize.KeyFormat("Menu.Career.Sheet.MemberAccuracy",
                    (accuracy * 100f).ToString("0.#", CultureInfo.CurrentCulture)));
            }

            parts.Add(Localize.KeyFormat("Menu.Career.Sheet.MemberFullCombos", member.FullCombos));
            return Localize.KeyFormat("Menu.Career.Sheet.Member", name, string.Join("  ·  ", parts));
        }

        /// <summary>
        /// The history as text, one entry per show (newest first), after a note on how fans count.
        /// </summary>
        public static List<string> HistoryLines(CareerBand band, CareerBandSheet sheet)
        {
            var lines = new List<string>();
            if (sheet.History.Count == 0)
            {
                lines.Add(Localize.Key("Menu.Career.Sheet.NoShows"));
                return lines;
            }

            if (sheet.History.Any(playedShow => playedShow.UsesFans))
            {
                lines.Add($"<i>{Localize.Key("Menu.Career.Sheet.HistoryNote")}</i>");
            }

            lines.AddRange(sheet.History.Select(playedShow => ShowLine(band, playedShow)));
            return lines;
        }

        private static string ShowLine(CareerBand band, CareerBandSheet.PlayedShow playedShow)
        {
            var song = playedShow.Record?.SongName ?? playedShow.Song?.SongEntry?.Name ?? Localize.Key("Menu.Career.Sheet.UnknownSong");
            var artist = playedShow.Record?.SongArtist ?? playedShow.Song?.SongEntry?.Artist;
            var title = string.IsNullOrWhiteSpace(artist)
                ? $"<b>{song}</b>"
                : Localize.KeyFormat("Menu.Career.Sheet.ShowSong", song, artist);

            // Where: date, career, show (venue, city), hometown tag.
            var where = new List<string>
            {
                playedShow.Date.ToString("g", CultureInfo.CurrentCulture),
                playedShow.Tour.Name,
            };
            if (playedShow.Show is not null)
            {
                var venue = VenueText(playedShow.Show);
                where.Add(venue is null ? playedShow.Show.Name : Localize.KeyFormat("Menu.Career.Sheet.ShowVenue", playedShow.Show.Name, venue));
                if (CareerBandSheet.IsHometown(playedShow.Show.City, band.Hometown))
                {
                    where.Add(Localize.Key("Menu.Career.Hometown"));
                }
            }

            // How: stars, fans, contract.
            var how = new List<string>
            {
                playedShow.Gold
                    ? Localize.Key("Menu.Career.Sheet.ShowGold")
                    : Localize.KeyFormat("Menu.Career.Sheet.ShowStars", playedShow.Stars),
            };
            if (playedShow.UsesFans && playedShow.Show is not null)
            {
                how.Add(Localize.KeyFormat(playedShow.Counts ? "Menu.Career.Sheet.ShowFansCounts" : "Menu.Career.Sheet.ShowFans",
                    playedShow.Fans.ToString("N0")));
            }

            if (playedShow.ContractType is { } type)
            {
                var current = playedShow.Show is null ? null : CareerContracts.For(playedShow.Show);
                var condition = current?.Type == type ? CareerContractText.Condition(current) : null;
                how.Add(condition is null
                    ? Localize.Key(playedShow.ContractMet ? "Menu.Career.Sheet.ShowContractMet" : "Menu.Career.Sheet.ShowContractMissed")
                    : Localize.KeyFormat(playedShow.ContractMet ? "Menu.Career.Contract.Met" : "Menu.Career.Contract.Missed", condition));
            }

            return $"{title}\n{string.Join("  ·  ", where)}\n{string.Join("  ·  ", how)}";
        }

        public static string RankName(CareerRank rank)
        {
            return Localize.Key("Menu.Career.Rank." + rank);
        }

        /// <summary>
        /// "Venue, City", either one alone, or null if the show names neither.
        /// </summary>
        public static string VenueText(TourShow show)
        {
            var venue = show?.VenueName;
            var city = show?.City;

            if (Blank(venue))
            {
                return Blank(city) ? null : city;
            }

            return Blank(city) ? venue : Localize.KeyFormat("Menu.Career.Venue", venue, city);
        }

        private static bool Blank(string text) => string.IsNullOrWhiteSpace(text);

        /// <summary>
        /// A plain text line in the dialog's scrolling list, made from a copy of the dialog's title text
        /// (so it has the menu font) and reachable with a controller so the list can be scrolled.
        /// </summary>
        private static void AddLine(ListDialog dialog, string text, float size)
        {
            var line = dialog.AddListEntry(dialog.Title);
            line.name = "Line";
            line.text = text;
            line.richText = true;
            line.enableAutoSizing = false;
            line.fontSize = size;
            line.fontStyle = FontStyles.Normal;
            line.alignment = TextAlignmentOptions.TopLeft;
            line.textWrappingMode = TextWrappingModes.Normal;
            line.overflowMode = TextOverflowModes.Overflow;
            line.color = MenuData.Colors.BrightText;

            // The list sets the width; the height follows the text.
            var fitter = line.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var group = dialog.GetComponentInChildren<NavigationGroup>();
            if (group != null)
            {
                group.AddNavigatable(RuntimeNavigatable.Attach(line.gameObject, null));
            }
        }

        /// <summary>
        /// The stock list dialog does not scroll to the selected entry, so keep it in view when the
        /// selection moves with the controller.
        /// </summary>
        private static void FollowSelection(ListDialog dialog)
        {
            var scroll = dialog.GetComponentInChildren<ScrollRect>();
            var group = dialog.GetComponentInChildren<NavigationGroup>();
            if (scroll == null || group == null || scroll.content == null)
            {
                return;
            }

            group.SelectionChanged += (selected, origin) =>
            {
                if (selected == null || origin != SelectionOrigin.Navigation ||
                    !selected.transform.IsChildOf(scroll.content))
                {
                    return;
                }

                Canvas.ForceUpdateCanvases();
                var viewport = scroll.viewport != null ? scroll.viewport : (RectTransform) scroll.transform;
                var view = viewport.rect;
                var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, selected.transform);

                var position = scroll.content.anchoredPosition.y;
                if (bounds.max.y > view.yMax)
                {
                    position -= bounds.max.y - view.yMax;
                }
                else if (bounds.min.y < view.yMin)
                {
                    position += view.yMin - bounds.min.y;
                }
                else
                {
                    return;
                }

                scroll.content.anchoredPosition = new Vector2(scroll.content.anchoredPosition.x,
                    Mathf.Clamp(position, 0f, scroll.ScrollableHeight()));
            };
        }

        private static async UniTaskVoid SwitchTo(System.Action show)
        {
            DialogManager.Instance.ClearDialog();
            await UniTask.Yield();
            show();
        }
    }
}
