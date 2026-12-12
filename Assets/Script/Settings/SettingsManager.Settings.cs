using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.InputSystem;
using YARG.Core.Audio;
using YARG.Core.Engine;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Gameplay.HUD;
using YARG.Helpers;
using YARG.Integration;
using YARG.Integration.RB3E;
using YARG.Integration.Sacn;
using YARG.Integration.StageKit;
using YARG.Input.Bindings;
using YARG.Menu.Filters;
using YARG.Menu.History;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Persistent;
using YARG.Menu.Settings;
using YARG.Player;
using YARG.Scores;
using YARG.Settings.Metadata;
using YARG.Settings.Types;
using YARG.Song;
using YARG.Song.Exporters;
using YARG.Venue;
using CharacterType = YARG.Venue.Characters.VenueCharacter.CharacterType;
using Object = UnityEngine.Object;

namespace YARG.Settings
{
    public enum SongLengthLabelMode
    {
        RangeLabels,
        LegacyLabels,
    }

    public enum NavigationJumpDistance
    {
        Sections,
        Pages,
    }

    public enum OvershellMode
    {
        Everywhere,
        DifficultySelect,
        Off,
    }

    public enum DateAddedSortMode
    {
        ChartFileDate,
        ReleaseDate,
    }

    public enum SecondaryAlbumSortMode
    {
        AlbumsByTitleSongsByTitle,
        AlbumsByTitleSongsByTrack,
        AlbumsByYearSongsByTitle,
        AlbumsByYearSongsByTrack,
        Off,
    }

    public enum SecondarySourceSortMode
    {
        Off,
        Intensity,
    }

    public enum SecondaryIntensitySortMode
    {
        Off,
        Source,
    }

    public enum ShowMeanSongOffsetCalibrationMode
    {
        Off,
        OnlyOnePlayer,
        Always,
    }

    // Shared by every per-instrument "which notes count for calibration" dropdown (currently
    // strums for guitar, kicks for drums). OnlySelected/ExcludeSelected both fall back to
    // Everything if the chosen category has zero samples in a given window -- see AutoCalibrator.
    public enum OffsetCalibrationFilter
    {
        Everything,
        OnlySelected,
        ExcludeSelected,
    }

    public enum QualityMode
    {
        NativeAA = 0,
        UltraQuality = 1,
        Quality = 2,
        Balanced = 3,
        Performance = 4,
        UltraPerformance = 5,
    }

    public enum MaximumRating
    {
        Family_Friendly,
        Supervision_Recommended,
        Mature,
        Unspecified,
        No_Rating,
        Sensitive_Content,
        Any
    }

    public enum CustomCharacterSource
    {
        // None means "the user did not specify a custom character"
        None,
        File,
        Addressable
    }

    public enum CustomInstrumentSource
    {
        // None means "the user did not specify a custom instrument"
        None,
        // Downloaded by the launcher, under the launcher's downloaded instruments folder
        LauncherFile,
        // A package chosen by the user from disk
        LocalFile,
        Addressable
    }

    public enum ReverbMode
    {
        Performance = 0,
        Quality = 1
    }

    public enum TempoEngine
    {
        BassFx = 0,
        YargStretch = 1
    }

    public enum EffectsMode
    {
        Performance = 0,
        Quality = 1
    }

    public struct CustomCharacterInfo : IEquatable<CustomCharacterInfo>
    {
        public CustomCharacterSource          Source;
        public string                         Identifier;

        public bool Equals(CustomCharacterInfo other)
        {
            return Source == other.Source && Identifier == other.Identifier;
        }

#nullable enable
        public override bool Equals(object? obj)
#nullable disable
        {
            return obj is CustomCharacterInfo other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Source, Identifier);
        }

        public static bool operator == (CustomCharacterInfo left, CustomCharacterInfo right)
        {
            return left.Equals(right);
        }

        public static bool operator != (CustomCharacterInfo left, CustomCharacterInfo right)
        {
            return !left.Equals(right);
        }
    }

    public struct CustomInstrumentInfo : IEquatable<CustomInstrumentInfo>
    {
        public CustomInstrumentSource Source;
        public string                 Identifier;

        public bool Equals(CustomInstrumentInfo other)
        {
            return Source == other.Source && Identifier == other.Identifier;
        }

#nullable enable
        public override bool Equals(object? obj)
#nullable disable
        {
            return obj is CustomInstrumentInfo other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Source, Identifier);
        }

        public static bool operator == (CustomInstrumentInfo left, CustomInstrumentInfo right)
        {
            return left.Equals(right);
        }

        public static bool operator != (CustomInstrumentInfo left, CustomInstrumentInfo right)
        {
            return !left.Equals(right);
        }
    }

    public enum VenueEntrySource
    {
        // None means "the user did not select a venue", i.e. random rotation
        None,
        Addressable,
        LocalFile,
        LauncherFile
    }

    public struct VenueSelectionInfo : IEquatable<VenueSelectionInfo>
    {
        public VenueEntrySource Source;
        // Addressables primary key, or a path relative to the source's root folder.
        public string           Identifier;

        // Identifiers are paths or Addressables keys, whose casing is not stable across platforms
        // and hand-authored venue hints, so compare them case-insensitively.
        public bool Equals(VenueSelectionInfo other)
        {
            return Source == other.Source
                && string.Equals(Identifier, other.Identifier, StringComparison.OrdinalIgnoreCase);
        }

#nullable enable
        public override bool Equals(object? obj)
#nullable disable
        {
            return obj is VenueSelectionInfo other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Source,
                Identifier == null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(Identifier));
        }

        public static bool operator == (VenueSelectionInfo left, VenueSelectionInfo right)
        {
            return left.Equals(right);
        }

        public static bool operator != (VenueSelectionInfo left, VenueSelectionInfo right)
        {
            return !left.Equals(right);
        }
    }

    public static partial class SettingsManager
    {
        public class SettingContainer
        {
            /// <summary>
            /// Have the settings been initialized?
            /// </summary>
            public static bool IsInitialized = false;

            #region Hidden Settings

            public List<string> SongFolders = new();

            public bool ShowAntiPiracyDialog = true;
            public bool ShowEngineInconsistencyDialog = true;
            public bool ShowExperimentalWarningDialog = true;

            [JsonProperty("LastWindowsAudioDevice")]
            public string LastSharedAudioDevice = "Default";
            public string LastAsioDevice = string.Empty;
            public string LastWasapiDevice = string.Empty;

            public SortAttribute LibrarySort = SortAttribute.Name;
            public SortAttribute PreviousLibrarySort = SortAttribute.Name;

            public Dictionary<string, HUDPositionProfile> HUDPositionProfiles = new();

            // Filter selections are stored separately from the toggle setting because their
            // available values are generated from the user's song library at runtime.
            public Dictionary<string, Dictionary<string, bool>> RememberedFilters = new();

            private static MetronomeSample? _previousMetronomeSound;

            public bool ShowCustomCharacterInstructions = true;

            // This is user-controllable, but hidden because it is not exposed in the settings menu.
            // it is a dictionary because in the future we will allow multiple band members to be customized
            // and we want to enforce the constraint that kind be unique
            public Dictionary<CharacterType,CustomCharacterInfo> CustomCharacters = new();
            public List<CustomCharacterInfo> HiddenCharacters = new();

            public Dictionary<CharacterType,CustomInstrumentInfo> CustomInstruments = new();

            public VenueSelectionInfo PinnedVenue;
            public List<VenueSelectionInfo> HiddenVenues = new();
            // Opt-in random rotation for venues tagged "venue-no-random".
            public List<VenueSelectionInfo> IncludedVenues = new();

            #endregion

            #region General

            public static float GetUpscaleRatioFromQualityMode(QualityMode qualityMode)
            {
                return qualityMode switch
                {
                    QualityMode.NativeAA         => 1.0f,
                    QualityMode.UltraQuality     => 1.2f,
                    QualityMode.Quality          => 1.5f,
                    QualityMode.Balanced         => 1.7f,
                    QualityMode.Performance      => 2.0f,
                    QualityMode.UltraPerformance => 3.0f,
                    _                            => 1.0f
                };
            }

            public void OpenCalibrator()
            {
                SettingsMenu.OpenOnNextMenuLoad();
                SettingsMenu.Instance.PrepareForSceneTransition();
                GlobalVariables.Instance.LoadScene(SceneIndex.Calibration);
            }

            public IntSetting AudioCalibration { get; } = new(0);
            public IntSetting VideoCalibration { get; } = new(0);
            public ToggleSetting AutoCalibrateAudio { get; } = new(false);
            public ToggleSetting AutoCalibrateVideo { get; } = new(false);
            public ToggleSetting AutoCalibrateOffset { get; } = new(false);
            public ToggleSetting UseSongOffsetCalibration { get; } = new(true);
            public DropdownSetting<ShowMeanSongOffsetCalibrationMode> ShowMeanSongOffsetCalibration { get; } = new(ShowMeanSongOffsetCalibrationMode.OnlyOnePlayer)
            {
                ShowMeanSongOffsetCalibrationMode.Off,
                ShowMeanSongOffsetCalibrationMode.OnlyOnePlayer,
                ShowMeanSongOffsetCalibrationMode.Always
            };
            public DropdownSetting<OffsetCalibrationFilter> UseStrumOnlyOffsetForCalibration { get; } = new(OffsetCalibrationFilter.Everything)
            {
                OffsetCalibrationFilter.Everything,
                OffsetCalibrationFilter.OnlySelected,
                OffsetCalibrationFilter.ExcludeSelected
            };
            public DropdownSetting<OffsetCalibrationFilter> UseKickOnlyOffsetForCalibration { get; } = new(OffsetCalibrationFilter.Everything)
            {
                OffsetCalibrationFilter.Everything,
                OffsetCalibrationFilter.OnlySelected,
                OffsetCalibrationFilter.ExcludeSelected
            };
            public ToggleSetting UseMedianForEndOfSongCalibration { get; } = new(true);

            public ToggleSetting AccountForHardwareLatency { get; } = new(true);

            public void OpenVenueFolder()
            {
                FileExplorerHelper.OpenFolder(VenueLoader.VenueFolder);
            }

            public DropdownSetting<NoFailMode> NoFail { get; } = new(NoFailMode.Off)
            {
                NoFailMode.Off,
                NoFailMode.On,
                NoFailMode.NoMeter
            };

            public ToggleSetting DisableDefaultBackground  { get; } = new(false);
            public ToggleSetting DisableGlobalBackgrounds  { get; } = new(false);
            public ToggleSetting DisablePerSongBackgrounds { get; } = new(false);
            public ToggleSetting WaitForSongVideo          { get; } = new(true);
            public ToggleSetting AllowRemoteContent        { get; } = new(true);


            public SliderSetting InputPollingFrequency { get; } = new(250f, 60f, 1000f,
                (value) => InputSystem.pollingFrequency = value
            );
            public ToggleSetting VoiceActivatedVocalStarPower { get; } = new(true);
            public ToggleSetting EnablePracticeSP { get; } = new(false);
            public SliderSetting PracticeRestartDelay { get; } = new(2f, 0.5f, 5f);

            public ToggleSetting ShowBattery { get; } = new(false, ShowBatteryCallback);
            public ToggleSetting ShowTime { get; } = new(false, ShowTimeCallback);
            public ToggleSetting MemoryStats { get; } = new(false, MemoryStatsCallback);
            public ToggleSetting ShowActivePlayers { get; } = new(false, ShowActivePlayersCallback);
            public ToggleSetting ShowActiveBots { get; } = new(false, ShowActiveBotsCallback);

            public ToggleSetting ReconnectProfiles  { get; } = new(true);

            public ToggleSetting ReduceNoteSpeedByDifficulty { get; } = new(true);

            public ToggleSetting LearningGuides { get; } = new(false);

            public SliderSetting ShowCursorTimer      { get; } = new(2f, 0f, 5f);

            public ToggleSetting PauseOnDeviceDisconnect { get; } = new(true);
            public ToggleSetting PauseOnFocusLoss { get; } = new(true);
            public ToggleSetting PauseOnMenuOpen { get; } = new(true);
            public ToggleSetting MuteOnFocusLoss { get; } = new(false);

            public ToggleSetting WrapAroundNavigation { get; } = new(true);

            public DropdownSetting<DiscordRichPresenceMode> DiscordRichPresence { get; }
                = new(DiscordRichPresenceMode.Show, DiscordRichPresenceCallback)
                {
                    DiscordRichPresenceMode.Show,
                    DiscordRichPresenceMode.Limited,
                    DiscordRichPresenceMode.Hide
                };

            public ToggleSetting AmIAwesome { get; } = new(false);

            #endregion

            #region Songs

            private static void RefreshSongs()
            {
                if (!IsInitialized)
                {
                    return;
                }

                SongContainer.RequestContainerRefresh();
                MusicLibraryMenu.SetReload(MusicLibraryReloadState.Full);
                HistoryMenu.ForceUpdate = true;
            }

            public DropdownSetting<SongRating> MaxSongRating { get; }
                = new(SongRating.None, _ => RefreshSongs())
            {
                SongRating.Family_Friendly,
                SongRating.Supervision_Recommended,
                SongRating.Mature,
                SongRating.Sensitive_Content,
                SongRating.None,
            };

            public DropdownSetting<SongRating> UnratedSongRating { get; }
                = new(SongRating.None, _ => RefreshSongs())
            {
                SongRating.Family_Friendly,
                SongRating.Supervision_Recommended,
                SongRating.Mature,
                SongRating.Sensitive_Content,
                SongRating.None,
            };

            // If MaxSongRating is set to anything other than Family_Friendly,
            // this setting could change the available songs, so we need to refresh the song list
            public ToggleSetting CensorMatureContent { get; } = new(false, _ => RefreshSongs());

            public ToggleSetting RememberFilters { get; } = new(false);

            public SliderSetting NumberOfRecommendations { get; } = new(10, 0, 100,
                _ => ShowRecommendedSongsCallback(true), wholeNumbers: true, clampMax: false,
                inputMax: () => Mathf.Max(0, SongContainer.Count - 1));

            public ToggleSetting AllowDuplicateSongs { get; } = new(true, _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial));
            public ToggleSetting UseFullDirectoryForPlaylists { get; } = new(false);

            public ToggleSetting ShowFavoriteButton { get; } = new(true);

            public DropdownSetting<NavigationJumpDistance> NavigationJumpDistance { get; }
                = new(YARG.Settings.NavigationJumpDistance.Sections)
                {
                    YARG.Settings.NavigationJumpDistance.Sections,
                    YARG.Settings.NavigationJumpDistance.Pages,
                };

            public DropdownSetting<SecondaryAlbumSortMode> SecondaryAlbumSort { get; }
                = new(SecondaryAlbumSortMode.AlbumsByTitleSongsByTitle,
                    _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial))
                {
                    SecondaryAlbumSortMode.AlbumsByTitleSongsByTitle,
                    SecondaryAlbumSortMode.AlbumsByTitleSongsByTrack,
                    SecondaryAlbumSortMode.AlbumsByYearSongsByTitle,
                    SecondaryAlbumSortMode.AlbumsByYearSongsByTrack,
                    SecondaryAlbumSortMode.Off,
                };

            public DropdownSetting<SecondarySourceSortMode> SecondarySourceSort { get; }
                = new(SecondarySourceSortMode.Off,
                    _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial))
                {
                    SecondarySourceSortMode.Off,
                    SecondarySourceSortMode.Intensity,
                };

            public DropdownSetting<SecondaryIntensitySortMode> SecondaryIntensitySort { get; }
                = new(SecondaryIntensitySortMode.Off,
                    _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial))
                {
                    SecondaryIntensitySortMode.Off,
                    SecondaryIntensitySortMode.Source,
                };

            public ToggleSetting ShowRecommendedSongs { get; } = new(true, ShowRecommendedSongsCallback);
            public ToggleSetting OnlyShowPlayableSongs { get; } = new(false, RefreshLibraryFilterCallback);

            public DropdownSetting<SongLengthLabelMode> SongLengthLabels { get; }
                = new(SongLengthLabelMode.RangeLabels, _ => RefreshSongs())
                {
                    SongLengthLabelMode.RangeLabels,
                    SongLengthLabelMode.LegacyLabels,
                };

            public DropdownSetting<DateAddedSortMode> DateAddedSort { get; }
                = new(DateAddedSortMode.ChartFileDate, _ => RefreshSongs())
                {
                    DateAddedSortMode.ChartFileDate,
                    DateAddedSortMode.ReleaseDate,
                };

            public ToggleSetting EnablePlayAShow { get; } = new(true);
            public SliderSetting PlayAShowTimeout { get; } = new (10.0f, 1.0f, 30.0f);
            public ToggleSetting RequireAllDifficulties { get; } = new(true);

            public DropdownSetting<DifficultyRingMode> DifficultyRings { get; }
                = new(DifficultyRingMode.Classic)
                {
                    DifficultyRingMode.Classic,
                    DifficultyRingMode.Expanded,
                };

            public DropdownSetting<GenrelizerMode> Genrelizer { get; } =
                new(GenrelizerMode.Genrelize)
                {
                    GenrelizerMode.Genrelize,
                    GenrelizerMode.Overgenrelize,
                    GenrelizerMode.Off,
                };

            public ToggleSetting ShowHighScorePercent { get; } =
                new(true, _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial));

            public ToggleSetting ShowHighScore { get; } =
                new(false, _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial));

            public ToggleSetting ShowHighScoreStars { get; } =
                new(true, _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial));

            public DropdownSetting<PerformanceCriteria> BestPlayBy { get; }
                = new(PerformanceCriteria.Percentage, _ => RefreshBestPerformance())
                {
                    PerformanceCriteria.Percentage,
                    PerformanceCriteria.Score,
                };

            public DropdownSetting<PerformanceSearchArea> BestPlayFrom { get; }
                = new(PerformanceSearchArea.HighestPlayedDifficulty, _ => RefreshBestPerformance())
                {
                    PerformanceSearchArea.AllDifficulties,
                    PerformanceSearchArea.HighestPlayedDifficulty,
                    PerformanceSearchArea.CurrentDifficultyOnly,
                };

            // History modes are grouped by criteria, with three search areas per criterion.
            internal HighScoreHistoryMode HighScoreHistory =>
                (HighScoreHistoryMode) ((int) BestPlayBy.Value * 3 + (int) BestPlayFrom.Value);

            private static void RefreshBestPerformance()
            {
                ScoreContainer.InvalidateScoreCache();
                SongContainer.InvalidateStarsCache();
                MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial);
            }

            public ToggleSetting ShowPercentDecimals { get; } =
                new(false, _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial));

            #endregion

            #region Sound

            public ToggleSetting EnableNormalization { get; } = new(true);
            public VolumeSetting MasterMusicVolume   { get; } = new(0.75f, v => GlobalAudioHandler.SetMasterVolume(v));

            public VolumeSetting GuitarVolume { get; } =
                new(1f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Guitar, v));

            public VolumeSetting RhythmVolume { get; } =
                new(1f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Rhythm, v));

            public VolumeSetting BassVolume { get; } =
                new(1f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Bass, v));

            public VolumeSetting KeysVolume { get; } =
                new(1f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Keys, v));

            public VolumeSetting DrumsVolume { get; } =
                new(1f, v =>
                {
                    GlobalAudioHandler.SetVolumeSetting(SongStem.Drums1, v);
                    GlobalAudioHandler.SetVolumeSetting(SongStem.Drums2, v);
                    GlobalAudioHandler.SetVolumeSetting(SongStem.Drums3, v);
                    GlobalAudioHandler.SetVolumeSetting(SongStem.Drums4, v);
                });

            public VolumeSetting VocalsVolume { get; } =
                new(1f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Vocals, v));

            public VolumeSetting SongVolume { get; } =
                new(1f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Song, v));

            public VolumeSetting CrowdVolume { get; } =
                new(1f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Crowd, v));

            public VolumeSetting SfxVolume { get; } =
                new(0.8f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Sfx, v));

            public VolumeSetting VenueSfxVolume { get; } =
                new(0.8f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.VenueSample, v));

            public VolumeSetting DrumSfxVolume { get; } =
                new(0.8f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.DrumSfx, v));

            public VolumeSetting MetronomeVolume { get; } =
                new(0.5f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Metronome, v));

            public VolumeSetting PreviewVolume { get; } = new(0.25f);
            public VolumeSetting MusicPlayerVolume { get; } = new(0.15f, MusicPlayerVolumeCallback);
            public VolumeSetting VocalMonitoring { get; } =
                new(0.7f, 1f, VocalMonitoringCallback);

            public VolumeSetting VocalReverb { get; } =
                new(0.25f, 1f, VocalReverbCallback);

            public IntSetting PlaybackBufferLength { get; }
                = new(75, 0, GlobalAudioHandler.MaximumBufferLength,
                    GlobalAudioHandler.SetBufferLength);

            public SettingContainer()
            {
                MuteOnlyWhenAllPlayersMiss.EditableWhen = () => MuteOnMiss.Value != AudioFxMode.Off;
            }

            public SliderSetting MicrophoneSensitivity { get; } = new(2f, -50f, 50f);

            public DropdownSetting<AudioFxMode> MuteOnMiss { get; } = new(AudioFxMode.MultitrackOnly)
            {
                AudioFxMode.Off,
                AudioFxMode.MultitrackOnly,
                AudioFxMode.On
            };

            public ToggleSetting MuteOnlyWhenAllPlayersMiss { get; } = new(false);

            public DropdownSetting<AudioFxMode> UseStarpowerFx { get; } = new(AudioFxMode.On)
            {
                AudioFxMode.Off,
                AudioFxMode.MultitrackOnly,
                AudioFxMode.On
            };

            public ToggleSetting UseCrowdCheering { get; } = new(true);

            public ToggleSetting UseCrowdIdle { get; } = new(true);

            public ToggleSetting UseStarPowerClaps { get; } = new(true);

            public ToggleSetting UsePerformanceClaps { get; } = new(true);

            public ToggleSetting UseVenueSfx { get; } = new(true);

            public ToggleSetting OverstrumAndOverhitSoundEffects { get; } = new(true);

            public ToggleSetting AlwaysOnDrumSFX { get; } = new(false);

            public ToggleSetting UseWhammyFx { get; } = new(true, v => GlobalAudioHandler.UseWhammyFx = v);

            public SliderSetting WhammyPitchShiftAmount { get; } = new(1, 1, 5, v => GlobalAudioHandler.WhammyPitchShiftAmount = v);

            public ToggleSetting UseChipmunkSpeed { get; } = new(false, UseChipmunkSpeedChange);

            public ToggleSetting ApplyVolumesInMusicLibrary { get; } = new(true);

            public ToggleSetting ApplyVolumesInMusicPlayer { get; } = new(false, ApplyVolumesInMusicPlayerChange);

            public ToggleSetting EnableVoxSamples { get; } = new(true);

            public DropdownSetting<MetronomeSample> MetronomeSound { get; }
                = new(MetronomeSample.None, MetronomePreviewCallback)
                {
                    MetronomeSample.None,
                    MetronomeSample.Castanet,
                    MetronomeSample.Clap,
                    MetronomeSample.Party,
                    MetronomeSample.Quartz,
                    MetronomeSample.Sine,
                    MetronomeSample.Square,
                    MetronomeSample.Trashcan
                };

            #endregion

            #region Graphics

            public ToggleSetting VSync            { get; } = new(true, VSyncCallback);
            public IntSetting    FpsCap           { get; } = new(60, 0, onChange: FpsCapCallback);
            public IntSetting    VenueFpsCap      { get; } = new(60, 0);
            public IntSetting    BackgroundFpsCap { get; } = new(10, 0);

            public DropdownSetting<FullScreenMode> FullscreenMode { get; }
                = new(FullScreenMode.FullScreenWindow, FullscreenModeCallback)
                {
#if UNITY_STANDALONE_WIN
                    FullScreenMode.ExclusiveFullScreen,
#elif UNITY_STANDALONE_OSX
                FullScreenMode.MaximizedWindow,
#endif
                    FullScreenMode.FullScreenWindow,
                    FullScreenMode.Windowed,
                };

            public DropdownSetting<QualityMode> VenueRenderingQuality { get; }
                 = new(QualityMode.NativeAA, VenueQualityModeCallback)
                 {
                     QualityMode.NativeAA,
                     QualityMode.UltraQuality,
                     QualityMode.Quality,
                     QualityMode.Balanced,
                     QualityMode.Performance,
                     QualityMode.UltraPerformance
                 };

            public DropdownSetting<VenueAntiAliasingMethod> VenueAntiAliasing { get; }
                 = new(YARG.VenueAntiAliasingMethod.None, VenueAACallback)
                 {
                     YARG.VenueAntiAliasingMethod.None,
                     YARG.VenueAntiAliasingMethod.FXAA,
                     YARG.VenueAntiAliasingMethod.MSAA,
                     YARG.VenueAntiAliasingMethod.TAA,
                 };

            public ToggleSetting VenuePostProcessing { get; } = new(true);
            public ToggleSetting ReduceFlashingLights { get; } = new(false);
            public ResolutionSetting Resolution { get; } = new(ResolutionCallback);
            public ToggleSetting FpsStats { get; } = new(false, FpsCounterCallback);

            public ToggleSetting LowQuality { get; } = new(false, LowQualityCallback);
            public ToggleSetting DisableBloom { get; } = new(false, DisableBloomCallback);
            public ToggleSetting DisableFilmGrain { get; } = new(false, DisableFilmGrainCallback);

            public DropdownSetting<StarPowerHighwayFxMode> StarPowerHighwayFx { get; }
                = new(StarPowerHighwayFxMode.On)
                {
                    StarPowerHighwayFxMode.On,
                    StarPowerHighwayFxMode.Reduced,
                    StarPowerHighwayFxMode.Off
                };

            public SliderSetting SongBackgroundOpacity { get; } = new(1f, 0f, 1f);
            public ToggleSetting StaticVocalsMode { get; } = new(false);
            public ToggleSetting UseThreeLaneLyricsInHarmony { get; } = new(true);
            public ToggleSetting EnableTrackEffects { get; } = new(true);
            public ToggleSetting EnableHighwayAnimation { get; } = new(true);
            public SliderSetting KickBounceMultiplier { get; } = new(1f, 0f, 2f);
            public SliderSetting HighwayTiltMultiplier { get; } = new(0.5f, 0f, 0.85f);

            public ToggleSetting ShowHitWindow { get; } = new(false, ShowHitWindowCallback);
            public ToggleSetting DisableTextNotifications { get; } = new(false);

            public DropdownSetting<NoteStreakFrequencyMode> NoteStreakFrequency { get; }
                = new(NoteStreakFrequencyMode.Frequent)
                {
                    NoteStreakFrequencyMode.Frequent,
                    NoteStreakFrequencyMode.Sparse,
                    NoteStreakFrequencyMode.Disabled
                };

            public DropdownSetting<VocalStreakFrequencyMode> VocalStreakFrequency { get; }
                = new(VocalStreakFrequencyMode.Frequent)
                {
                    VocalStreakFrequencyMode.Frequent,
                    VocalStreakFrequencyMode.Sparse,
                    VocalStreakFrequencyMode.Disabled
                };

            public DropdownSetting<CountdownDisplayMode> CountdownDisplay { get; }
                = new(CountdownDisplayMode.Measures)
                {
                    CountdownDisplayMode.Measures,
                    CountdownDisplayMode.Seconds,
                    CountdownDisplayMode.Disabled
                };

            public DropdownSetting<UnisonDisplaySetting> UnisonDisplay { get; }
                = new(UnisonDisplaySetting.MultiplayerOnly)
                {
                    UnisonDisplaySetting.Always,
                    UnisonDisplaySetting.MultiplayerOnly,
                    UnisonDisplaySetting.Disabled
                };

            public ToggleSetting ShowPlayerNameWhenStartingSong { get; } = new(true);

            public DropdownSetting<LyricDisplayMode> LyricDisplay { get; }
                = new(LyricDisplayMode.Normal)
                {
                    LyricDisplayMode.Normal,
                    LyricDisplayMode.Transparent,
                    LyricDisplayMode.NoBackground,
                    LyricDisplayMode.Disabled
                };

            public ToggleSetting KeepLyricBar { get; } = new(false);

            public DropdownSetting<SongProgressMode> SongTimeOnScoreBox { get; }
                = new(SongProgressMode.CountUpAndTotal)
                {
                    SongProgressMode.None,
                    SongProgressMode.CountUpAndTotal,
                    SongProgressMode.CountDownAndTotal,
                    SongProgressMode.CountUpOnly,
                    SongProgressMode.CountDownOnly,
                    SongProgressMode.TotalOnly
                };

            public ToggleSetting GraphicalProgressOnScoreBox { get; } = new(true);

            public ColorSetting GraphicalSongProgressTint { get; }
                = new ColorSetting(Color.white, false);

            public ToggleSetting KeepSongInfoVisible { get; } = new(false);

            #endregion

            #region File Management

            public void ExportSongsJson()
            {
                SongExport.Export(SongExport.ExportFormat.Json);
            }

            public void ExportSongsText()
            {
                SongExport.Export(SongExport.ExportFormat.Text);
            }


            public void ExportSongsCsv()
            {
                SongExport.Export(SongExport.ExportFormat.Csv);
            }

            public void ExportSongsWeb()
            {
                SongExport.Export(SongExport.ExportFormat.WebBrowser);
            }

            public void CopyCurrentSongTextFilePath()
            {
                GUIUtility.systemCopyBuffer = CurrentSongController.TextFilePath;
            }

            public void CopyCurrentSongJsonFilePath()
            {
                GUIUtility.systemCopyBuffer = CurrentSongController.JsonFilePath;
            }

            public void OpenPersistentDataPath()
            {
                FileExplorerHelper.OpenFolder(PathHelper.PersistentDataPath);
            }

            public void OpenExecutablePath()
            {
                FileExplorerHelper.OpenFolder(PathHelper.ExecutablePath);
            }

            public void RemoveRemoteContent()
            {
                // Pop confirmation dialog
                DialogManager.Instance.ShowConfirmDeleteDialog("Are you sure you want to remove all cached content?\n\nRemote content you access will be redownloaded, possibly causing loading delays.",
                    () =>
                    {
                        var result = Caching.ClearCache();
                        if (!result)
                        {
                            YargLogger.LogWarning("Failed to clear some cached items.");
                        }
                    },
                    "");
            }

            #endregion

            #region Lighting Peripherals
            public ToggleSetting StageKitEnabled  { get; } = new(true, StageKitEnabledCallback);
            public ToggleSetting DMXEnabled       { get; } = new(false, DMXEnabledCallback);
            public ToggleSetting RB3EEnabled      { get; } = new(false, RB3EEnabledCallback);

            public DMXChannelsSetting DMXDimmerChannels { get; } = new(
                new[] { 01, 09, 17, 25, 33, 41, 49, 57 }, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.DimmerChannels = v; });

            public DMXChannelsSetting DMXRedChannels { get; } = new(
                new[] { 02, 10, 18, 26, 34, 42, 50, 58 }, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.RedChannels = v; });

            public DMXChannelsSetting DMXGreenChannels { get; } = new(
                new[] { 03, 11, 19, 27, 35, 43, 51, 59 }, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.GreenChannels = v; });

            public DMXChannelsSetting DMXBlueChannels { get; } = new(
                new[] { 04, 12, 20, 28, 36, 44, 52, 60 }, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.BlueChannels = v; });

            public DMXChannelsSetting DMXYellowChannels { get; } = new(
                new[] { 05, 13, 21, 29, 37, 45, 53, 61 }, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.YellowChannels = v; });

            public DMXChannelsSetting DMXFogChannels { get; } = new(
                new[] { 06, 14, 22, 30, 38, 46, 54, 62 }, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.FogChannels = v; });

            public DMXChannelsSetting DMXStrobeChannels { get; } = new(
                new[] { 07, 15, 23, 31, 39, 47, 55, 63 }, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.StrobeChannels = v; });

            public IntSetting DMXCueChangeChannel { get; } =
                new(8, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.CueChangeChannel = v; });

            public IPv4Setting RB3EBroadcastIP { get; } =
                new("255.255.255.255", ip => { if (RB3EHardware.Instance != null) RB3EHardware.Instance.IPAddress = IPAddress.Parse(ip); });

            public IntSetting DMXBeatlineChannel { get; } =
                new(14, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.BeatlineChannel = v; });

            public IntSetting DMXBonusEffectChannel { get; } =
                new(15, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.BonusEffectChannel = v; });

            public IntSetting DMXKeyframeChannel { get; } =
                new(16, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.KeyframeChannel = v; });

            public IntSetting DMXDrumsChannel { get; } =
                new(22, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.DrumChannel = v; });

            public IntSetting DMXPostProcessingChannel { get; } =
                new(23, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.PostProcessingChannel = v; });

            public IntSetting DMXGuitarChannel { get; } =
                new(24, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.GuitarChannel = v; });

            public IntSetting DMXBassChannel { get; } = new(30, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.BassChannel = v; });

            //NYI
            //public IntSetting DMXPerformerChannel { get; } = new(31, 1, 512);

            public IntSetting DMXKeysChannel { get; } = new(32, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.KeysChannel = v; });

            public IPv4Setting DMXLocalIP { get; } = new(defaultValue: string.Empty, allowEmpty: true);

            public IntSetting DMXUniverseChannel { get; } = new(1, 1, 65535);

            public IntSetting DMXTargetFPS { get; } = new(44, 10, 60);

            public IntSetting DMXPulseDuration { get; } = new(60, 0, 500);

            public DMXChannelsSetting DMXDimmerValues { get; } = new(new[] { 255, 255, 255, 255, 255, 255, 255, 255 });

            #endregion

            #region Debug and Developer

            public ToggleSetting InputDeviceLogging { get; } = new(false, InputDeviceLoggingCallback);

            public ToggleSetting ShowAdvancedMusicLibraryOptions { get; } = new(false);

            public ToggleSetting ShowAdvancedSettings { get; } = new(false);

            public DropdownSetting<LogLevel> MinimumLogLevel { get; } = new(
#if UNITY_EDITOR
                LogLevel.Debug,
#else
                LogLevel.Info,
#endif
                SetLogLevelCallback
            )
            {
                LogLevel.Trace,
                LogLevel.Debug,
                LogLevel.Info,
                LogLevel.Warning,
                LogLevel.Error,
                // No real need to distinguish these two,
                // they're very important to have in logs regardless
                // LogLevel.Exception,
                // LogLevel.Failure,
            };

            #endregion

            #region Experimental

            public ToggleSetting DataStreamEnable { get; } = new(false, DataStreamEnableCallback );
            public DropdownSetting<BandComboType> BandComboTypeSetting { get; } = new(BandComboType.Off)
            {
                BandComboType.Off,
                BandComboType.Lenient,
                BandComboType.Strict
            };
            public EffectsModeSetting EffectsMode { get; } = new(mode => EffectsModeCallback(mode).Forget());

            public ReverbMode CurrentReverbMode => EffectsMode.Value == YARG.Settings.EffectsMode.Quality
                ? ReverbMode.Quality
                : ReverbMode.Performance;

            public TempoEngine CurrentTempoEngine => EffectsMode.Value == YARG.Settings.EffectsMode.Quality
                ? TempoEngine.YargStretch
                : TempoEngine.BassFx;
            public ToggleSetting SaveScoresWithBots { get; } = new(false);
            public DropdownSetting<OvershellMode> ShowOvershell { get; } = new(OvershellMode.Off)
            {
                OvershellMode.Everywhere,
                OvershellMode.DifficultySelect,
                OvershellMode.Off,
            };
            public SliderSetting FontScaling { get; } = new(0f, 0f, 100f, FontScalingCallback);

            public DropdownSetting<AudioOutputMode> OutputMode { get; } = new(AudioOutputMode.Shared,
                OutputModeCallback)
            {
                AudioOutputMode.Shared,
                AudioOutputMode.Asio,
                AudioOutputMode.WasapiExclusive
            };
            public OutputDeviceSetting OutputDevice { get; } = new("Default", OutputDeviceCallback);
            public OutputBufferSizeSetting AsioBufferSize { get; } = new(0);
            public OutputChannelDefaultSetting OutputChannelDefault { get; } = new(1, OutputChannelDefaultCallback);
            public OutputChannelSetting OutputChannelDrumSfx { get; } = new(-1, OutputChannelDrumSfxCallback);
            public OutputChannelSetting OutputChannelSfx { get; } = new(-1, OutputChannelSfxCallback);
            public OutputChannelSetting OutputChannelVox { get; } = new(-1, OutputChannelVoxCallback);
            public OutputChannelSetting OutputChannelMetronome { get; } = new(-1, OutputChannelMetronomeCallback);

            public CustomCharacterSetting CustomVocalsCharacter { get; } = new(string.Empty, CharacterType.Vocals, CustomCharacterCallback);

            public void RefreshAsioBufferSize()
            {
                AsioBufferSize.UpdateValues();
                if (SettingsMenu.Instance?.gameObject.activeInHierarchy == true)
                {
                    SettingsMenu.Instance.RefreshAndKeepPosition();
                }
            }
            #endregion

            #region Helpers
            private static void ResetChannelSetting(OutputChannelSetting channelSetting, SongStem stem, int defaultValue = -1)
            {
                channelSetting.UpdateValues();

                // Only change value if the current value exceeds the number of available channels on the device
                int currentValue = channelSetting.Value;
                if (currentValue > GlobalAudioHandler.GetOutputChannelCount())
                {
                    channelSetting.Value = defaultValue;
                    SetOutputChannel(channelSetting, stem);
                }

            }

            private static void SetOutputChannel(OutputChannelSetting channelSetting, SongStem stem)
            {
                GlobalAudioHandler.SetOutputChannel(stem, channelSetting.Value == -1 ? Settings.OutputChannelDefault.Value : channelSetting.Value);
            }
            #endregion

            #region Callbacks

            private static void SetLogLevelCallback(LogLevel level)
            {
                YargLogger.MinimumLogLevel = level;
            }

            private static void DiscordRichPresenceCallback(DiscordRichPresenceMode mode)
            {
                // Dispose Discord instance if rich presence is turned off, otherwise try initializing it again
                if (mode == DiscordRichPresenceMode.Hide)
                {
                    DiscordController.Instance?.TryDispose();
                }
                else
                {
                    DiscordController.Instance?.CreateInstance();
                }
            }

            private static void ShowBatteryCallback(bool value)
            {
                // Only show if battery status is reported and has a valid value
                value &= SystemInfo.batteryStatus != BatteryStatus.Unknown &&
                    SystemInfo.batteryLevel is >= 0 and <= 1;
                StatsManager.Instance?.SetShowing(StatsManager.Stat.Battery, value);
            }

            private static void ShowTimeCallback(bool value)
            {
                StatsManager.Instance?.SetShowing(StatsManager.Stat.Time, value);
            }

            private static void MemoryStatsCallback(bool value)
            {
#if UNITY_EDITOR
                // Force in editor
                value = true;
#endif

                StatsManager.Instance?.SetShowing(StatsManager.Stat.Memory, value);
            }

            private static void ShowActivePlayersCallback(bool value)
            {
                StatsManager.Instance?.SetShowing(StatsManager.Stat.ActivePlayers, value);
            }

            private static void ShowActiveBotsCallback(bool value)
            {
                StatsManager.Instance?.SetShowing(StatsManager.Stat.ActiveBots, value);
            }

            private static void ShowRecommendedSongsCallback(bool value)
            {
                if (FiltersMenu.Instance != null && FiltersMenu.Instance.gameObject.activeInHierarchy)
                {
                    // Defer refresh until the filters menu closes to avoid switching navigation schemes.
                    MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial);
                    return;
                }

                var library = Object.FindFirstObjectByType<MusicLibraryMenu>();
                if (library != null)
                {
                    library.RefreshAndReselect();
                }
                else
                {
                    MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial);
                }
            }

            private static void RefreshLibraryFilterCallback(bool value)
            {
                if (FiltersMenu.Instance != null && FiltersMenu.Instance.gameObject.activeInHierarchy)
                {
                    // Defer refresh until the filters menu closes to avoid switching navigation schemes.
                    MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial);
                    return;
                }

                FiltersMenu.RefreshActiveFilterPredicate();
                var library = Object.FindFirstObjectByType<MusicLibraryMenu>();
                if (library != null)
                {
                    library.RefreshAndReselect();
                }
                else
                {
                    MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial);
                }
            }

            private static void DataStreamEnableCallback(bool value)
            {
                //To avoid being toggled on twice at start
                if (!IsInitialized)
                {
                    return;
                }
                DataStreamController.Instance?.HandleEnabledChanged(value);
            }

            private static void FontScalingCallback(float value)
            {
                MenuFontScaler.Instance?.SetFontScalePercent(value);
            }

            private static void RB3EEnabledCallback(bool value)
            {
                RB3EHardware.Instance?.HandleEnabledChanged(value);
            }

            private static void StageKitEnabledCallback(bool value)
            {
                //To avoid being toggled on twice at start
                if (!IsInitialized)
                {
                    return;
                }
                StageKitHardware.Instance?.HandleEnabledChanged(value);
            }

            private static void DMXEnabledCallback(bool value)
            {
                SacnHardware.Instance?.HandleEnabledChanged(value);
            }

            private static void VSyncCallback(bool value)
            {
                QualitySettings.vSyncCount = value ? 1 : 0;
            }

            private static void FpsCounterCallback(bool value)
            {
#if UNITY_EDITOR
                // Force in editor
                value = true;
#endif

                StatsManager.Instance?.SetShowing(StatsManager.Stat.FPS, value);
            }

            private static void VenueAACallback(VenueAntiAliasingMethod value)
            {
                if (GraphicsManager.Instance != null)
                {
                    GraphicsManager.Instance.VenueAntiAliasing = value;
                }
            }

            private static void FpsCapCallback(int value)
            {
                Application.targetFrameRate = value;
            }

            private static void FullscreenModeCallback(FullScreenMode value)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                Screen.fullScreenMode = value;
            }

            private static void VenueQualityModeCallback(QualityMode value)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                if (GraphicsManager.Instance != null)
                {
                    GraphicsManager.Instance.VenueRenderScale = 1.0f / GetUpscaleRatioFromQualityMode(value);
                }
            }

            private static void ResolutionCallback(Resolution? value)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                var resolution = value ?? ScreenHelper.GetScreenResolution();
                ScreenHelper.SetResolution(resolution);

                // Make sure to refresh the preview since it'll look stretched if we don't
                SettingsMenu.Instance?.RefreshPreview(true);
            }

            private static void LowQualityCallback(bool value)
            {
                if (GraphicsManager.Instance != null)
                {
                    GraphicsManager.Instance.LowQuality = value;
                }
            }

            private static void DisableBloomCallback(bool value)
            {
                if (GraphicsManager.Instance != null)
                {
                    GraphicsManager.Instance.BloomEnabled = !value;
                }
            }

            private static void DisableFilmGrainCallback(bool value)
            {
                if (GraphicsManager.Instance != null)
                {
                    GraphicsManager.Instance.FilmGrainEnabled = !value;
                }
            }

            private static void ShowHitWindowCallback(bool value)
            {
                SettingsMenu.Instance?.RefreshPreview();
            }

            private static void VocalMonitoringCallback(float volume)
            {
                foreach (var player in PlayerContainer.Players)
                {
                    foreach (var mic in player.DeviceInfo.Microphones)
                    {
                        mic.SetMonitoringLevel(volume);
                    }
                }
            }

            private static void VocalReverbCallback(float wet)
            {
                foreach (var player in PlayerContainer.Players)
                {
                    foreach (var mic in player.DeviceInfo.Microphones)
                    {
                        mic.SetReverbLevel(wet);
                    }
                }
            }

            private static async UniTaskVoid EffectsModeCallback(EffectsMode mode)
            {
                if (!IsInitialized)
                {
                    return;
                }

                // This toggle will reinitialize audio which blocks the ui briefly, so flip the toggle first then execute
                await UniTask.WaitForEndOfFrame();
                await UniTask.NextFrame();

                // Abort if the setting was changed again while yielding
                if (mode != Settings.EffectsMode.Value)
                {
                    return;
                }

                BindingsContainer.ReleaseMicrophones();
                try
                {
                    if (!GlobalAudioHandler.ReinitializeOutput())
                    {
                        YargLogger.LogError("Failed to reinitialize audio output after effects mode change");
                        ToastManager.ToastError("Failed to reinitialize audio output after effects mode change.");
                    }
                }
                finally
                {
                    BindingsContainer.ResolveMicrophones();
                }
            }

            private static void MusicPlayerVolumeCallback(float volume)
            {
                HelpBar.Instance?.MusicPlayer.UpdateVolume(volume);
            }

            // private static void WhammyOversampleFactorChange(int value)
            // {
            //     AudioManager.WhammyOversampleFactor = value;
            // }

            private static void UseChipmunkSpeedChange(bool value)
            {
                GlobalAudioHandler.IsChipmunkSpeedup = value;
            }

            private static void ApplyVolumesInMusicPlayerChange(bool value)
            {
                StemSettings.ApplySettings = value;
            }

            private static void InputDeviceLoggingCallback(bool value)
            {
                if (!value) return;

                foreach (var device in InputSystem.devices)
                {
                    YargLogger.LogFormatInfo("Description for device {0}:\n{1}\n", device.displayName,
                        item2: device.description.ToJson());
                }
            }

            private static void OutputDeviceCallback(string name)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                BindingsContainer.ReleaseMicrophones();
                try
                {
                    GlobalAudioHandler.SetOutputDevice(name);
                }
                finally
                {
                    BindingsContainer.ResolveMicrophones();
                }

                string activeDevice = Settings.OutputDevice.Value;
                AudioOutputMode mode = GlobalAudioHandler.GetOutputMode(activeDevice);
                Settings.OutputMode.SetValueWithoutNotify(mode);
                Settings.RememberOutputDevice(mode, activeDevice);

                Settings.AsioBufferSize.UpdateValues();

                ResetChannelSetting(Settings.OutputChannelDefault, SongStem.Master, 1);
                ResetChannelSetting(Settings.OutputChannelDrumSfx, SongStem.DrumSfx);
                ResetChannelSetting(Settings.OutputChannelSfx, SongStem.Sfx);
                ResetChannelSetting(Settings.OutputChannelVox, SongStem.VoxSample);
                ResetChannelSetting(Settings.OutputChannelMetronome, SongStem.Metronome);
                SettingsMenu.Instance?.RefreshAndKeepPosition();
            }

            private static void OutputModeCallback(AudioOutputMode mode)
            {
                if (!IsInitialized)
                {
                    return;
                }

                string currentDevice = Settings.OutputDevice.Value;
                AudioOutputMode currentMode = GlobalAudioHandler.GetOutputMode(currentDevice);
                Settings.RememberOutputDevice(currentMode, currentDevice);
                Settings.OutputDevice.UpdateValues(mode);

                if (currentMode == mode && Settings.OutputDevice.FindAvailable(currentDevice) == currentDevice)
                {
                    SettingsMenu.Instance?.RefreshAndKeepPosition();
                    return;
                }

                string preferred = mode switch
                {
                    AudioOutputMode.Asio => Settings.LastAsioDevice,
                    AudioOutputMode.WasapiExclusive => Settings.LastWasapiDevice,
                    _ => Settings.LastSharedAudioDevice
                };
                string target = Settings.OutputDevice.FindAvailable(preferred);

                if (string.IsNullOrEmpty(target))
                {
                    Settings.OutputMode.SetValueWithoutNotify(currentMode);
                    Settings.OutputDevice.UpdateValues(currentMode);
                    string errorMsg = mode == AudioOutputMode.WasapiExclusive
                        ? "No WASAPI output devices were found."
                        : "No ASIO output devices were found.";
                    ToastManager.ToastError(errorMsg);
                    SettingsMenu.Instance?.RefreshAndKeepPosition();
                    return;
                }

                Settings.OutputDevice.Value = target;
            }

            public void OpenAsioControlPanel()
            {
                if (!IsInitialized || GlobalAudioHandler.GetOutputMode(Settings.OutputDevice.Value) !=
                    AudioOutputMode.Asio)
                {
                    return;
                }

                if (!GlobalAudioHandler.OpenOutputControlPanel())
                {
                    ToastManager.ToastError("Failed to open ASIO control panel.");
                    return;
                }

                if (!GlobalAudioHandler.ReinitializeOutput())
                {
                    ToastManager.ToastError("Failed to reinitialize audio after closing ASIO control panel.");
                    return;
                }

                RefreshAsioBufferSize();
            }

            internal void RememberOutputDevice(AudioOutputMode mode, string name)
            {
                if (mode == AudioOutputMode.Asio)
                {
                    Settings.LastAsioDevice = name;
                }
                else if (mode == AudioOutputMode.WasapiExclusive)
                {
                    Settings.LastWasapiDevice = name;
                }
                else
                {
                    Settings.LastSharedAudioDevice = name;
                }
            }

            private static void OutputChannelDefaultCallback(int channelId)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                GlobalAudioHandler.SetOutputChannel(SongStem.Master, channelId);

                SetOutputChannel(Settings.OutputChannelDrumSfx, SongStem.DrumSfx);
                SetOutputChannel(Settings.OutputChannelSfx, SongStem.Sfx);
                SetOutputChannel(Settings.OutputChannelVox, SongStem.VoxSample);
                SetOutputChannel(Settings.OutputChannelMetronome, SongStem.Metronome);
            }

            private static void OutputChannelDrumSfxCallback(int channelId)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                SetOutputChannel(Settings.OutputChannelDrumSfx, SongStem.DrumSfx);
            }

            private static void OutputChannelMetronomeCallback(int channelId)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                SetOutputChannel(Settings.OutputChannelMetronome, SongStem.Metronome);
            }

            private static void OutputChannelSfxCallback(int channelId)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                SetOutputChannel(Settings.OutputChannelSfx, SongStem.Sfx);
            }

            private static void OutputChannelVoxCallback(int channelId)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                SetOutputChannel(Settings.OutputChannelVox, SongStem.VoxSample);
            }

            private static void MetronomePreviewCallback(MetronomeSample sample)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                // Only play sound if this isn't the initial settings load to avoid beeping on start up
                if (_previousMetronomeSound != null)
                {
                    _ = metronomePreview(sample);
                }

                _previousMetronomeSound = sample;
            }

            private static async Task metronomePreview(MetronomeSample sample)
            {
                GlobalAudioHandler.PlayMetronomeSoundEffect(sample, MetronomePitch.Hi);
                await Task.Delay(200);
                GlobalAudioHandler.PlayMetronomeSoundEffect(sample, MetronomePitch.Lo);
                await Task.Delay(200);
                GlobalAudioHandler.PlayMetronomeSoundEffect(sample, MetronomePitch.Lo);
                await Task.Delay(200);
                GlobalAudioHandler.PlayMetronomeSoundEffect(sample, MetronomePitch.Lo);
            }

            private static void CustomCharacterCallback(string file)
            {
                // CharacterPreviewBuilder.CharacterFile = file;
                CharacterPreviewBuilder.ChangeCharacter(file);
            }
            #endregion
        }
    }
}
