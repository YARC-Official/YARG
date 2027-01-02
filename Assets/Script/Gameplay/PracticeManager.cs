using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Input;
using YARG.Gameplay.HUD;
using YARG.Gameplay.Player;
using YARG.Gameplay.Practice;
using YARG.Menu.Navigation;
using YARG.Settings;

namespace YARG.Gameplay
{
    public class PracticeManager : GameplayBehaviour
    {
        private const double SECTION_RESTART_DELAY = 2;
        private const double PRACTICE_ENTRY_LOOKBACK = 10; // seconds

        [Header("References")]
        [SerializeField]
        private PauseMenuManager _pauseMenu;
        [SerializeField]
        private PracticeHud _practiceHud;
        [SerializeField]
        private GameObject _scoreDisplayObject;

        private SongChart _chart;

        private GuidePitchManager _guidePitchManager;

        public double TimeStart { get; private set; }
        public double TimeEnd { get; private set; }

        private uint _sectionStartTick;
        private uint _sectionEndTick;
        private double _sectionStartTime;
        private double _sectionEndTime;

        private uint _tickStart;
        private uint _tickEnd;

        private uint _lastTick;

        public bool HasSelectedSection { get; private set; }
        public bool HasUpdatedAbPositions { get; private set; }

        private void Start()
        {
            if (!GameManager.IsPractice)
            {
                Destroy(this);
                return;
            }

            Navigator.Instance.NavigationEvent += OnNavigationEvent;
            _practiceHud.GuidePitchToggleRequested += OnGuidePitchToggleRequested;
            _practiceHud.gameObject.SetActive(true);
            _scoreDisplayObject.SetActive(false);
        }

        protected override void OnSongStarted()
        {
            _guidePitchManager = GuidePitchManager.Create(GameManager.Mixer, GameManager.VocalTrack,
                _practiceHud.SetGuidePitchPartText);
        }

        protected override void GameplayDestroy()
        {
            PracticeCacheManager.Save();

            if (Navigator.Instance != null)
            {
                Navigator.Instance.NavigationEvent -= OnNavigationEvent;
            }

            if (_practiceHud != null)
            {
                _practiceHud.GuidePitchToggleRequested -= OnGuidePitchToggleRequested;
            }

            _guidePitchManager?.Dispose();
        }

        // Mouse click on the guide pitch hint icon. Routed through the same toggle as the orange
        // menu button so both inputs behave identically. The icon is only shown when the chart has
        // vocals, which is exactly when the manager is non-null.
        private void OnGuidePitchToggleRequested()
        {
            if (GameManager.Paused)
            {
                return;
            }

            _guidePitchManager?.ToggleGuidePitch();
        }

        private void Update()
        {
            if (GameManager.Paused)
            {
                return;
            }

            // Reset when A/B positions were adjusted (e.g. from the pause menu) so that
            // stats are cleared and the song seeks to the updated start position on resume.
            double endPoint = TimeEnd + (SECTION_RESTART_DELAY * GameManager.SongSpeed);
            if (HasUpdatedAbPositions || GameManager.SongTime >= endPoint)
            {
                ResetPractice();
            }
        }

        protected override void OnChartLoaded(SongChart chart)
        {
            _chart = chart;
            _lastTick = chart.GetLastTick();
        }

        private void OnNavigationEvent(NavigationContext ctx)
        {
            if (GameManager.Paused)
            {
                return;
            }

            bool isGuidePitchToggle = ctx.Action == MenuAction.Orange;
            if (ctx.IsFromRestrictedPlayer && !isGuidePitchToggle)
            {
                return;
            }

            switch (ctx.Action)
            {
                // Song speed
                case MenuAction.Left:
                    GameManager.AdjustSongSpeedInPlace(-0.05f);
                    _practiceHud.ResetStats();
                    break;
                case MenuAction.Right:
                    GameManager.AdjustSongSpeedInPlace(0.05f);
                    _practiceHud.ResetStats();
                    break;
                // Reset
                case MenuAction.Select:
                    ResetPractice();
                    break;
                // Guide pitch toggle (Vocalist only)
                case MenuAction.Orange:
                    if (ctx.Player?.Profile.CurrentInstrument is Instrument.Vocals or Instrument.Harmony or Instrument.PartyVocals)
                    {
                        _guidePitchManager?.ToggleGuidePitch();
                    }
                    break;
            }
        }

        public void DisplayPracticeMenu()
        {
            GameManager.Pause(showMenu: false);

            var savedInputTime = GlobalVariables.State.SavedInputTime;
            GlobalVariables.State.SavedInputTime = null;
            if (savedInputTime.HasValue)
            {
                double endTime = savedInputTime.Value;
                double startTime = Math.Max(0.0, endTime - PRACTICE_ENTRY_LOOKBACK);

                var sections = _chart.Sections;
                if (startTime < endTime && sections.Count > 0)
                {
                    var startSection = FindSectionAtTime(startTime);
                    var endSection = FindSectionAtTime(endTime);
                    SetPracticeSection(startSection, endSection);
                    SetAPosition(startTime);
                    SetBPosition(endTime);
                    double restartDelay = SettingsManager.Settings.PracticeRestartDelay.Value;
                    GameManager.SetSongTime(TimeStart, restartDelay);
                    _pauseMenu.PushMenu(PauseMenuManager.Menu.PracticePause);
                    return;
                }
            }

            _pauseMenu.PushMenu(PauseMenuManager.Menu.SelectSections);
        }

        public void SetPracticeSection(Section start, Section end)
        {
            if (start.Time > end.Time)
            {
                (start, end) = (end, start);
            }

            bool includesLastSection = _chart.Sections[^1] == end;

            _sectionStartTick = start.Tick;
            _sectionStartTime = start.Time;

            _sectionEndTick = end.TickEnd;
            _sectionEndTime = end.TimeEnd;

            if (end.Tick == _lastTick || includesLastSection)
            {
                _sectionEndTick += 1;
                _sectionEndTime += 0.01;
            }

            SetPracticeSection(_sectionStartTick, _sectionEndTick, _sectionStartTime, _sectionEndTime);
        }

        public void SetPracticeSection(uint tickStart, uint tickEnd, double timeStart, double timeEnd)
        {
            if (timeStart > timeEnd)
            {
                (timeStart, timeEnd) = (timeEnd, timeStart);
                (tickStart, tickEnd) = (tickEnd, tickStart);
            }

            _tickStart = tickStart;
            _tickEnd = tickEnd;
            TimeStart = timeStart;
            TimeEnd = timeEnd;

            EndStarPowerEffects();

            // Engines are all recreated, so reset everything here
            GameManager.EngineManager.Reset();

            bool allowPracticeSP = SettingsManager.Settings.EnablePracticeSP.Value;
            foreach (var player in GameManager.Players)
            {
                player.SetPracticeSection(tickStart, tickEnd);
                player.BaseEngine.AllowStarPower(allowPracticeSP);
            }

            GameManager.VocalTrack.AllowStarPower = allowPracticeSP;
            GameManager.VocalTrack.SetPracticeSection(tickStart, tickEnd);

            GameManager.SetSongTime(timeStart, SettingsManager.Settings.PracticeRestartDelay.Value);

            _practiceHud.SetSections(GetSectionsInPractice(_tickStart, _tickEnd));
            HasSelectedSection = true;
        }

        public void SetAPosition(double time)
        {
            // We do this because we want to snap to the exact time of a tick, not in between 2 ticks.
            uint tick = _chart.SyncTrack.TimeToTick(time);
            double startTime = _chart.SyncTrack.TickToTime(tick);

            _tickStart = tick;
            TimeStart = startTime;

            if(TimeStart > TimeEnd)
            {
                TimeStart = TimeEnd;
                _tickStart = _tickEnd;
            }

            HasUpdatedAbPositions = true;
            PracticeCacheManager.SetABLoop(GameManager.Song.Hash, TimeStart, TimeEnd);
        }

        public void SetBPosition(double time)
        {
            uint tick = _chart.SyncTrack.TimeToTick(time);
            double endTime = _chart.SyncTrack.TickToTime(tick);

            _tickEnd = tick;
            TimeEnd = endTime;

            if (TimeEnd < TimeStart)
            {
                TimeEnd = TimeStart;
                _tickEnd = _tickStart;
            }

            HasUpdatedAbPositions = true;
            PracticeCacheManager.SetABLoop(GameManager.Song.Hash, TimeStart, TimeEnd);
        }

        public void ResetAbPositions()
        {
            _tickStart = _sectionStartTick;
            TimeStart = _sectionStartTime;

            _tickEnd = _sectionEndTick;
            TimeEnd = _sectionEndTime;

            HasUpdatedAbPositions = true;
            PracticeCacheManager.ClearABLoop(GameManager.Song.Hash);
        }

        public void ResetPractice(bool isSeamless = false)
        {
            _practiceHud.ResetPractice();

            if (HasUpdatedAbPositions)
            {
                SetPracticeSection(_tickStart, _tickEnd, TimeStart, TimeEnd);
                GameManager.Resume();
                HasUpdatedAbPositions = false;
                return;
            }

            EndStarPowerEffects();
            GameManager.EngineManager.ResetState();

            foreach (var player in GameManager.Players)
            {
                player.ResetPracticeSection();
            }
            GameManager.VocalTrack.ResetPracticeSection();

            GameManager.SetSongTime(TimeStart, SettingsManager.Settings.PracticeRestartDelay.Value);
            GameManager.Resume();
        }

        private void EndStarPowerEffects()
        {
            foreach (var player in GameManager.Players)
            {
                player.EndStarPowerEffects();
            }
        }

        private Section[] GetSectionsInPractice(uint start, uint end)
        {
            var sections = _chart.Sections;
            int firstIndex = Math.Max(0, sections.FindLastIndex(s => s.Tick <= start));
            int lastIndex = Math.Max(firstIndex, sections.FindLastIndex(s => s.Tick < end));
            return sections.GetRange(firstIndex, lastIndex - firstIndex + 1).ToArray();
        }

        private Section FindSectionAtTime(double time)
        {
            var sections = _chart.Sections;
            // Fall back to sections[0] when time precedes the first section —
            // some charts have an unsectioned intro before the first marker.
            return sections[0].Time <= time
                ? sections.Last(s => s.Time <= time)
                : sections[0];
        }

        // =========================================================
        // BAR/MEASURE FUNCTIONALITY
        // =========================================================

        public int GetBarAtTime(double time)
        {
            if (_chart == null || _chart.SyncTrack == null)
                return 0;

            uint tick = _chart.SyncTrack.TimeToTick(time);
            int barIndex = 0;

            foreach (var beatline in _chart.SyncTrack.Beatlines)
            {
                if (beatline.Type == BeatlineType.Measure)
                {
                    if (beatline.Tick > tick)
                    {
                        return Math.Max(0, barIndex - 1);
                    }
                    barIndex++;
                }
            }

            return Math.Max(0, barIndex - 1);
        }


        public double GetTimeAtBar(int barIndex)
        {
            if (_chart == null || _chart.SyncTrack == null || barIndex < 0)
                return 0.0;

            int currentBar = 0;
            double lastMeasureTime = 0.0;

            foreach (var beatline in _chart.SyncTrack.Beatlines)
            {
                if (beatline.Type == BeatlineType.Measure)
                {
                    lastMeasureTime = beatline.Time;

                    if (currentBar == barIndex)
                    {
                        return lastMeasureTime;
                    }
                    currentBar++;
                }
            }

            return lastMeasureTime;
        }
    }
}