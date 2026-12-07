using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Core.Audio;
using YARG.Core.Input;
using YARG.Core.Replays;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.ListMenu;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Replays;
using YARG.Scores;
using YARG.Settings;
using YARG.Song;

namespace YARG.Menu.History
{
    public class HistoryMenu : ListMenu<ViewType, HistoryView>
    {
        private const string HISTORY_TAB          = "History";
        private const string IMPORTED_REPLAYS_TAB = "Import";

        private static readonly (string UnlocalizedName, DateTime MinTime)[] _categoryTimes =
        {
            ("Today",           DateTime.Today              ),
            ("Yesterday",       DateTime.Today.AddDays(-1)  ),
            ("ThisWeek",        DateTime.Today.AddDays(-7)  ),
            ("ThisMonth",       DateTime.Today.AddMonths(-1)),
            ("LastThreeMonths", DateTime.Today.AddMonths(-3)),
            ("ThisYear",        DateTime.Today.AddYears(-1) ),
            ("MoreThanYear",    DateTime.MinValue           ),
        };

        protected override int ExtraListViewPadding => 10;

        public static bool ForceUpdate { get; set; } = false;

        [SerializeField]
        private GameObject _exportReplayButton;
        [SerializeField]
        private GameObject _importReplayButton;

        [Space]
        [SerializeField]
        private HeaderTabs _headerTabs;

        protected override void OnEnable()
        {
            base.OnEnable();

            // Set navigation scheme
            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up",
                    ctx => {
                        SetWrapAroundState(!ctx.IsRepeat);
                        SelectedIndex--;
                    }),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down",
                    ctx => {
                        SetWrapAroundState(!ctx.IsRepeat);
                        SelectedIndex++;
                    }),
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm",
                    () => CurrentSelection?.ViewClick()),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back",
                    Back, hide: true),
                new NavigationScheme.Entry(MenuAction.Yellow, "Menu.History.ViewScoreCard",
                    () => CurrentSelection?.ViewScoreCardClick()),
#if UNITY_EDITOR || YARG_DEV_BUILD // This is the replay analyze, which isn't really useful if you are not a dev
                new NavigationScheme.Entry(MenuAction.Blue, "Menu.History.Analyze",
                    () => CurrentSelection?.AnalyzeReplayClick()),
#endif
                new NavigationScheme.Entry(MenuAction.Orange, "Menu.History.PlayWithReplay",
                    () => CurrentSelection?.PlayWithReplayClick())
            }, false));

            _headerTabs.TabChanged += OnTabChanged;

            if (ForceUpdate)
            {
                ForceUpdate = false;
                RequestViewListUpdate();
            }
        }

        protected override List<ViewType> CreateViewList()
        {
            return _headerTabs.SelectedTabId switch
            {
                HISTORY_TAB          => CreateHistoryList(),
                IMPORTED_REPLAYS_TAB => CreateImportedList(),

                // Return an empty list when the tabs are loading
                null => new List<ViewType>(),
                _    => throw new Exception("Unreachable.")
            };
        }

        private List<ViewType> CreateHistoryList()
        {
            var list = new List<ViewType>();

            List<PlayerScoreRecord> allPlayerScoreRecords = ScoreContainer.GetAllPlayerScoreRecords();
            var gameIdToPlayerRecords = (allPlayerScoreRecords ?? new List<PlayerScoreRecord>())
                .GroupBy(x => x.GameRecordId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var records = ScoreContainer.GetAllGameRecords() ?? new List<GameRecord>();
            list.AddRange(BuildHistoryRows(records.Where(record =>
            {
                var hash = HashWrapper.Create(record.SongChecksum);
                return SettingsManager.Settings.MaxSongRating.Value >= SongRating.None ||
                    SongContainer.SongsByHash.ContainsKey(hash);
            }), gameIdToPlayerRecords));
            return list;
        }

        private static IEnumerable<ViewType> BuildHistoryRows(IEnumerable<GameRecord> records,
            Dictionary<int, List<PlayerScoreRecord>> gameIdToPlayerRecords)
        {
            int categoryIndex = 0;
            int previousCategory = -1;
            foreach (var record in records)
            {
                while (record.Date < _categoryTimes[categoryIndex].MinTime)
                {
                    categoryIndex++;
                }

                if (categoryIndex != previousCategory)
                {
                    previousCategory = categoryIndex;
                    yield return new CategoryViewType(
                        Localize.Key("Menu.History.Time", _categoryTimes[categoryIndex].UnlocalizedName));
                }

                gameIdToPlayerRecords.TryGetValue(record.Id, out var playerScoreRecords);
                yield return new ReplayViewType(record, playerScoreRecords);
            }
        }

        internal static IEnumerable<ViewType> BuildDailyHistoryRows(IEnumerable<GameRecord> records,
            Dictionary<int, List<PlayerScoreRecord>> gameIdToPlayerRecords)
        {
            DateTime? previousDate = null;
            foreach (var record in records)
            {
                var date = record.Date.Date;
                if (date != previousDate)
                {
                    previousDate = date;
                    yield return new CategoryViewType(date.ToShortDateString());
                }

                gameIdToPlayerRecords.TryGetValue(record.Id, out var playerScoreRecords);
                yield return new ReplayViewType(record, playerScoreRecords);
            }
        }

        private List<ViewType> CreateImportedList()
        {
            var list = new List<ViewType>();

            foreach (var replay in ReplayContainer.Replays)
            {
                list.Add(new ReplayViewType(replay));
            }

            return list;
        }

        private void OnTabChanged(string tabId)
        {
            RequestViewListUpdate();
            SelectedIndex = 0;

            // Show the correct button
            _exportReplayButton.SetActive(tabId == HISTORY_TAB);
            _importReplayButton.SetActive(tabId == IMPORTED_REPLAYS_TAB);
        }

        private void Back()
        {
            MenuManager.Instance.PopMenu();
        }

        public void ExportReplayButton()
        {
            if (CurrentSelection is ReplayViewType replayViewType)
            {
                replayViewType.ExportReplay();
            }
        }

        public void ImportReplayButton()
        {
            // Ask the user for the replay location
            FileExplorerHelper.OpenChooseFile(null, "replay", path =>
            {
                // We need to check if the replay is valid before importing it
                var (result, info) = ReplayIO.TryReadMetadata(path);
                if (result != ReplayReadResult.Valid)
                {
                    DialogManager.Instance.ShowMessage("Cannot Import Replay", $"Replay read result is {result}.");
                    return;
                }

                ReplayContainer.AddEntry(info);
                // then refresh list (to show the replay)
                RequestViewListUpdate();
            });
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            StemSettings.ApplySettings = true; // Ensure that we are using user's mix settings when launching into a replay
            Navigator.Instance.PopScheme();

            _headerTabs.TabChanged -= OnTabChanged;
        }
    }
}
