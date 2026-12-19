using MoonscraperChartEditor.Song.IO;
using System;
using System.Collections.Generic;
using System.IO;
using YARG.Core.Chart;
using YARG.Core.Chart.Loaders.UltraStar;
using YARG.Core.Extensions;
using YARG.Core.IO;
using YARG.Core.IO.Ini;
using YARG.Core.Logging;
using YARG.Core.Song.Cache;

namespace YARG.Core.Song
{
    public static class IniAudio
    {
        public static readonly string[] SupportedCleanStems = { "song_clean", "vocals_clean", "vocals_1_clean", "vocals_2_clean", "crowd_clean" };
        public static readonly string[] SupportedExplicitStems = { "vocals_explicit", "vocals_1_explicit", "vocals_2_explicit", "crowd_explicit" };
        public static readonly string[] SupportedStems = { "song", "guitar", "bass", "rhythm", "keys", "vocals", "vocals_1", "vocals_2", "drums", "drums_1", "drums_2", "drums_3", "drums_4", "crowd", };
        public static readonly string[] SupportedFormats = { ".opus", ".ogg", ".mp3", ".wav", ".aiff", };
        private static readonly HashSet<string> SupportedAudioFiles = new();

        static IniAudio()
        {
            foreach (string stem in SupportedStems)
                foreach (string format in SupportedFormats)
            {
                SupportedAudioFiles.Add(stem + format);
            }
        }

        public static bool IsAudioFile(string file)
        {
            return SupportedAudioFiles.Contains(file);
        }
    }

    internal abstract class IniSubEntry : SongEntry
    {
        public static readonly (string Filename, ChartFormat Format)[] CHART_FILE_TYPES =
        {
            ("notes.mid"  , ChartFormat.Mid),
            ("notes.midi" , ChartFormat.Midi),
            ("notes.chart", ChartFormat.Chart),
            ("notes.txt"  , ChartFormat.UltraStar),
        };

        protected static readonly string[] ALBUMART_FILES;
        protected static readonly string[] PREVIEW_FILES;
        protected static readonly string[] CLEAN_PREVIEW_FILES;
        static IniSubEntry()
        {
            ALBUMART_FILES = new string[IMAGE_EXTENSIONS.Length];
            for (int i = 0; i < ALBUMART_FILES.Length; i++)
            {
                ALBUMART_FILES[i] = "album" + IMAGE_EXTENSIONS[i];
            }

            PREVIEW_FILES = new string[IniAudio.SupportedFormats.Length];
            for (int i = 0; i < PREVIEW_FILES.Length; i++)
            {
                PREVIEW_FILES[i] = "preview" + IniAudio.SupportedFormats[i];
            }

            CLEAN_PREVIEW_FILES = new string[IniAudio.SupportedFormats.Length];
            for (int i = 0; i < PREVIEW_FILES.Length; i++)
            {
                CLEAN_PREVIEW_FILES[i] = "preview_clean" + IniAudio.SupportedFormats[i];
            }
        }

        protected readonly string _location;
        protected readonly DateTime _chartLastWrite;
        protected readonly ChartFormat _chartFormat;
        // CHART_FILE_TYPES[format].Filename, except for UltraStar, whose charts have no fixed name.
        protected readonly string _chartFileName;
        // Set only when this entry merges a solo UltraStar chart with a duet sharing its
        // audio (see CacheHandler.ScanUltraStarCharts): empty when there's no harmony file.
        protected readonly string _harmonyChartFileName = string.Empty;
        protected readonly DateTime _harmonyChartLastWrite;
        protected string _background = string.Empty;
        protected string _video = string.Empty;
        protected string _cover = string.Empty;
        // UltraStar's #AUDIO file; other formats locate audio by stem name (see IniAudio).
        protected string _audioFile = string.Empty;

        public override string SortBasedLocation => _location;
        public override string ActualLocation => _location;

        // An UltraStar folder can hold several charts, so the cache reader tells them apart by name.
        internal ChartFormat Format => _chartFormat;
        internal string ChartFileName => _chartFileName;
        internal string HarmonyChartFileName => _harmonyChartFileName;

        public override DateTime GetLastWriteTime() { return _chartLastWrite; }

        protected abstract FixedArray<byte>? GetChartData(string filename);

        /// <summary>The duet file's bytes for a merged UltraStar entry, or null if this entry
        /// wasn't merged (<see cref="_harmonyChartFileName"/> is empty) or the file is gone.</summary>
        protected virtual FixedArray<byte>? GetHarmonyChartData() => null;

        /// <summary>
        /// The song's length read straight from its audio file's header, when that gives the
        /// same answer as measuring it through a mixer; false sends the scan to the mixer.
        /// </summary>
        /// <param name="files">The scanned folder's listing, or null outside an unpacked folder.</param>
        protected virtual bool TryGetExactAudioLength(FileCollection? files, out double seconds)
        {
            seconds = 0;
            return false;
        }

        internal override void Serialize(MemoryStream stream, CacheWriteIndices indices)
        {
            base.Serialize(stream, indices);
            stream.Write(_background);
            stream.Write(_video);
            stream.Write(_cover);
            stream.Write(_audioFile);
        }

        public override SongChart? LoadChart()
        {
            using var data = GetChartData(_chartFileName);

            if (data == null)
            {
                return null;
            }

            var parseSettings = new ParseSettings()
            {
                HopoThreshold = _settings.HopoThreshold,
                SustainCutoffThreshold = _settings.SustainCutoffThreshold,
                StarPowerNote = _settings.OverdiveMidiNote,
                TuningOffsetCents = _settings.TuningOffsetCents,
                DrumsType = ParseDrumsType(in _parts),
                ChordHopoCancellation = _chartFormat != ChartFormat.Chart
            };

            if (_chartFormat == ChartFormat.UltraStar)
            {
                if (_harmonyChartFileName.Length == 0)
                {
                    return SongChart.FromUltraStar(in parseSettings, data);
                }

                using var harmonyData = GetHarmonyChartData();
                if (harmonyData == null)
                {
                    return null;
                }
                return SongChart.FromUltraStar(in parseSettings, data, harmonyData);
            }

            using var stream = data.ToReferenceStream();
            if (_chartFormat == ChartFormat.Mid || _chartFormat == ChartFormat.Midi)
            {
                return SongChart.FromMidi(in parseSettings, MidFileLoader.LoadMidiFile(stream));
            }

            using var reader = new StreamReader(stream);
            return SongChart.FromDotChart(in parseSettings, reader.ReadToEnd());
        }

        public override FixedArray<byte>? LoadMiloData()
        {
            return null;
        }

        public override FixedArray<byte>? LoadVocData()
        {
            return null;
        }

        protected new void Deserialize(ref FixedArrayStream stream, CacheReadStrings strings)
        {
            base.Deserialize(ref stream, strings);
            _background = stream.ReadString();
            _video = stream.ReadString();
            _cover = stream.ReadString();
            _audioFile = stream.ReadString();
            (_parsedYear, _yearAsNumber) = ParseYear(_metadata.Year);
        }

        protected IniSubEntry(string location, in DateTime chartLastWrite, ChartFormat chartFormat, string? chartFileName = null,
            string? harmonyChartFileName = null, DateTime? harmonyChartLastWrite = null)
        {
            _location = location;
            _chartLastWrite = chartLastWrite;
            _chartFormat = chartFormat;
            _chartFileName = chartFileName ?? CHART_FILE_TYPES[(int) chartFormat].Filename;
            _harmonyChartFileName = harmonyChartFileName ?? string.Empty;
            _harmonyChartLastWrite = harmonyChartLastWrite ?? default;
        }

        /// <param name="header"><paramref name="file"/>'s already-scanned header, if the caller
        /// has one, so it isn't parsed a second time. UltraStar only.</param>
        /// <param name="duetChart">A duet merged into this entry (see CacheHandler.ScanUltraStarCharts). UltraStar only.</param>
        protected internal static ScanResult ScanChart(IniSubEntry entry, FixedArray<byte> file, IniModifierCollection modifiers, FileCollection? collection = null,
            UltraStarHeader? header = null, UltraStarChartFile? duetChart = null)
        {
            var drums_type = DrumsType.FourOrFive;
            if (modifiers.Extract("five_lane_drums", out bool fiveLaneDrums))
            {
                drums_type = fiveLaneDrums ? DrumsType.FiveLane : DrumsType.FourLane;
            }

            if (entry._chartFormat == ChartFormat.UltraStar)
            {
                return ScanUltraStar(entry, file, collection, header, duetChart);
            }

            ScanExpected<long> resolution;
            if (entry._chartFormat == ChartFormat.Chart)
            {
                if (YARGTextReader.TryUTF8(file, out var byteContainer))
                {
                    resolution = ParseDotChart(ref byteContainer, modifiers, ref entry._parts, ref drums_type);
                }
                else
                {
                    using var chars = YARGTextReader.TryUTF16Cast(file);
                    if (chars != null)
                    {
                        var charContainer = YARGTextReader.CreateUTF16Container(chars);
                        resolution = ParseDotChart(ref charContainer, modifiers, ref entry._parts, ref drums_type);
                    }
                    else
                    {
                        using var ints = YARGTextReader.CastUTF32(file);
                        var intContainer = YARGTextReader.CreateUTF32Container(ints);
                        resolution = ParseDotChart(ref intContainer, modifiers, ref entry._parts, ref drums_type);
                    }
                }
            }
            else // if (chartType == ChartType.Mid || chartType == ChartType.Midi) // Uncomment for any future file type
            {
                resolution = ParseDotMidi(file, modifiers, ref entry._parts, ref drums_type);
            }

            if (!resolution)
            {
                return resolution.Error;
            }

            FinalizeDrums(ref entry._parts, drums_type);
            if (!IsValid(in entry._parts))
            {
                return ScanResult.NoNotes;
            }

            if (!modifiers.Contains("name"))
            {
                return ScanResult.NoName;
            }

            SongMetadata.FillFromIni(ref entry._metadata, modifiers);
            SetIntensities(modifiers, ref entry._parts);

            (entry._parsedYear, entry._yearAsNumber) = ParseYear(entry._metadata.Year);
            entry._hash = HashWrapper.Hash(file.ReadOnlySpan);
            entry.SetSortStrings();

            if (modifiers.Extract("tuning_offset_cents", out short tuningOffsetCents))
            {
                entry._settings.TuningOffsetCents = tuningOffsetCents;
            }

            if (!modifiers.Extract("hopo_frequency", out entry._settings.HopoThreshold) || entry._settings.HopoThreshold <= 0)
            {
                if (modifiers.Extract("eighthnote_hopo", out bool eighthNoteHopo))
                {
                    entry._settings.HopoThreshold = resolution.Value / (eighthNoteHopo ? 2 : 3);
                }
                else if (modifiers.Extract("hopofreq", out int hopoFreq))
                {
                    long denominator = hopoFreq switch
                    {
                        0 => 24,
                        1 => 16,
                        2 => 12,
                        3 => 8,
                        4 => 6,
                        5 => 4,
                        _ => throw new NotImplementedException($"Unhandled hopofreq value {hopoFreq}!")
                    };
                    entry._settings.HopoThreshold = 4 * resolution.Value / denominator;
                }
                else
                {
                    entry._settings.HopoThreshold = resolution.Value / 3;
                }

                if (entry._chartFormat == ChartFormat.Chart)
                {
                    // With a 192 resolution, .chart has a HOPO threshold of 65 ticks, not 64,
                    // so we need to scale this factor to different resolutions (480 res = 162.5 threshold).
                    // Why?... idk, but I hate it.
                    const float DEFAULT_RESOLUTION = 192;
                    entry._settings.HopoThreshold += (long) (resolution.Value / DEFAULT_RESOLUTION);
                }
            }

            // .chart defaults to no sustain cutoff whatsoever if the ini does not define the value.
            // Since a failed `Extract` sets the value to zero, we need no additional work unless it's .mid
            if (!modifiers.Extract("sustain_cutoff_threshold", out entry._settings.SustainCutoffThreshold) && entry._chartFormat != ChartFormat.Chart)
            {
                entry._settings.SustainCutoffThreshold = resolution.Value / 3;
            }

            if (entry._chartFormat == ChartFormat.Mid || entry._chartFormat == ChartFormat.Midi)
            {
                if (!modifiers.Extract("multiplier_note", out entry._settings.OverdiveMidiNote) || entry._settings.OverdiveMidiNote != 103)
                {
                    entry._settings.OverdiveMidiNote = 116;
                }
            }

            if (modifiers.Extract("background", out string background))
            {
                entry._background = background;
            }

            if (modifiers.Extract("video", out string video))
            {
                entry._video = video;
            }

            if (modifiers.Extract("cover", out string cover))
            {
                entry._cover = cover;
            }

            if (entry._metadata.SongLength <= 0)
            {
                FillSongLengthFromAudio(entry, collection);
            }
            return ScanResult.Success;
        }

        protected static bool TryGetRandomBackgroundImage<TValue>(Dictionary<string, TValue> dict, bool enableCensoring, out TValue? value)
        {
            var censorSuffix = enableCensoring ? CLEAN_BACKGROUND_SUFFIX : EXPLICIT_BACKGROUND_SUFFIX;
            // Choose a valid image background present in the folder at random
            List<TValue>? images = null;
            List<TValue>? censoredImages = null;
            foreach (var format in IMAGE_EXTENSIONS)
            {
                if (dict.TryGetValue("bg" + censorSuffix + format, out var censoredImage))
                {
                    censoredImages ??= new List<TValue>();
                    censoredImages.Add(censoredImage);
                }
                if (dict.TryGetValue("bg" + format, out var image))
                {
                    images ??= new List<TValue>();
                    images.Add(image);
                }
            }

            foreach (var (shortname, image) in dict)
            {
                if (!shortname.StartsWith("background"))
                {
                    continue;
                }

                foreach (var format in IMAGE_EXTENSIONS)
                {
                    if (shortname.EndsWith(format))
                    {
                        if (shortname.EndsWith(censorSuffix + format))
                        {
                            censoredImages ??= new List<TValue>();
                            censoredImages.Add(image);
                        }
                        else
                        {
                            images ??= new List<TValue>();
                            images.Add(image);
                        }
                        break;
                    }
                }
            }

            if (censoredImages != null)
            {
                value = censoredImages[BACKROUND_RNG.Next(censoredImages.Count)];
                return true;
            }

            if (images != null)
            {
                value = images[BACKROUND_RNG.Next(images.Count)];
                return true;
            }

            value = default!;
            return false;
        }

        protected static DrumsType ParseDrumsType(in AvailableParts parts)
        {
            if (parts.FourLaneDrums.IsActive())
            {
                return DrumsType.FourLane;
            }
            if (parts.FiveLaneDrums.IsActive())
            {
                return DrumsType.FiveLane;
            }
            return DrumsType.Unknown;
        }

        private static ScanExpected<long> ParseDotChart<TChar>(ref YARGTextContainer<TChar> container, IniModifierCollection modifiers, ref AvailableParts parts, ref DrumsType drumsType)
            where TChar : unmanaged, IEquatable<TChar>, IConvertible
        {
            if (drumsType != DrumsType.FiveLane && modifiers.Extract("pro_drums", out bool proDrums) && proDrums)
            {
                drumsType |= DrumsType.ProDrums;
                drumsType &= ~DrumsType.FourLane;
            }

            long resolution = 192;
            if (YARGChartFileReader.ValidateTrack(ref container, YARGChartFileReader.HEADERTRACK))
            {
                var chartMods = YARGChartFileReader.ExtractModifiers(ref container);
                if (chartMods.Extract("Resolution", out long res))
                {
                    resolution = res;
                    if (resolution < 1)
                    {
                        return new ScanUnexpected(ScanResult.InvalidResolution);
                    }
                }
                modifiers.Union(chartMods);
            }

            while (YARGChartFileReader.IsStartOfTrack(in container))
            {
                if (!TraverseChartTrack(ref container, ref parts, ref drumsType))
                {
                    YARGChartFileReader.SkipToNextTrack(ref container);
                }
            }
            return resolution;
        }

        private static ScanExpected<long> ParseDotMidi(FixedArray<byte> file, IniModifierCollection modifiers, ref AvailableParts parts, ref DrumsType drumsType)
        {
            if (drumsType != DrumsType.FiveLane && (!modifiers.Extract("pro_drums", out bool proDrums) || proDrums))
            {
                // .mid's default state when the value isn't provided is ProDrums, differing with .chart
                drumsType |= DrumsType.ProDrums;
                drumsType &= ~DrumsType.FourLane;
            }
            return ParseMidi(file, ref parts, ref drumsType);
        }

        /// <returns>Whether the track was fully traversed</returns>
        private static unsafe bool TraverseChartTrack<TChar>(ref YARGTextContainer<TChar> container, ref AvailableParts parts, ref DrumsType drumsType)
            where TChar : unmanaged, IEquatable<TChar>, IConvertible
        {
            if (!YARGChartFileReader.ValidateInstrument(ref container, out var instrument, out var difficulty))
            {
                return false;
            }

            return instrument switch
            {
                Instrument.FiveFretGuitar     => ScanFiveFret(ref parts.FiveFretGuitar,               ref container, difficulty),
                Instrument.FiveFretBass       => ScanFiveFret(ref parts.FiveFretBass,                 ref container, difficulty),
                Instrument.FiveFretRhythm     => ScanFiveFret(ref parts.FiveFretRhythm,               ref container, difficulty),
                Instrument.FiveFretCoopGuitar => ScanFiveFret(ref parts.FiveFretCoopGuitar,           ref container, difficulty),
                Instrument.Keys               => ScanFiveFret(ref parts.Keys,                         ref container, difficulty),
                Instrument.SixFretGuitar      => ScanSixFret (ref parts.SixFretGuitar,                ref container, difficulty),
                Instrument.SixFretBass        => ScanSixFret (ref parts.SixFretBass,                  ref container, difficulty),
                Instrument.SixFretRhythm      => ScanSixFret (ref parts.SixFretRhythm,                ref container, difficulty),
                Instrument.SixFretCoopGuitar  => ScanSixFret (ref parts.SixFretCoopGuitar,            ref container, difficulty),
                Instrument.SixLaneKeys        => ScanSixFret (ref parts.SixLaneKeys,                  ref container, difficulty),
                Instrument.FourLaneDrums      => ScanDrums   (ref parts.FourLaneDrums, ref drumsType, ref container, difficulty),
                _ => false,
            };
        }

        private const int GUITAR_FIVEFRET_MAX = 5;
        private const int OPEN_NOTE = 7;
        private static bool ScanFiveFret<TChar>(ref PartValues part, ref YARGTextContainer<TChar> container, Difficulty difficulty)
            where TChar : unmanaged, IEquatable<TChar>, IConvertible
        {
            if (part[difficulty])
            {
                return false;
            }

            var ev = default(DotChartEvent);
            while (YARGChartFileReader.TryParseEvent(ref container, ref ev))
            {
                if (ev.Type == ChartEventType.Note)
                {
                    uint lane = YARGChartFileReader.ExtractWithWhitespace<TChar, uint>(ref container);
                    ulong _ = YARGChartFileReader.Extract<TChar, ulong>(ref container);
                    if (lane < GUITAR_FIVEFRET_MAX || lane == OPEN_NOTE)
                    {
                        part.ActivateDifficulty(difficulty);
                        return false;
                    }
                }
            }
            return true;
        }

        private static bool ScanSixFret<TChar>(ref PartValues part, ref YARGTextContainer<TChar> container, Difficulty difficulty)
            where TChar : unmanaged, IEquatable<TChar>, IConvertible
        {
            const int SIX_FRET_BLACK1 = 8;
            if (part[difficulty])
            {
                return false;
            }

            var ev = default(DotChartEvent);
            while (YARGChartFileReader.TryParseEvent(ref container, ref ev))
            {
                if (ev.Type == ChartEventType.Note)
                {
                    uint lane = YARGChartFileReader.ExtractWithWhitespace<TChar, uint>(ref container);
                    ulong _ = YARGChartFileReader.Extract<TChar, ulong>(ref container);
                    if (lane < GUITAR_FIVEFRET_MAX || lane == SIX_FRET_BLACK1 || lane == OPEN_NOTE)
                    {
                        part.ActivateDifficulty(difficulty);
                        return false;
                    }
                }
            }
            return true;
        }

        private static bool ScanDrums<TChar>(ref PartValues part, ref DrumsType drumsType, ref YARGTextContainer<TChar> container, Difficulty difficulty)
            where TChar : unmanaged, IEquatable<TChar>, IConvertible
        {
            const int YELLOW_CYMBAL = 66;
            const int GREEN_CYMBAL = 68;
            const int DOUBLE_BASS_MODIFIER = 32;

            var diff_mask = (DifficultyMask)(1 << (int)difficulty);
            // No point in scan a difficulty that already exists
            if ((part.Difficulties & diff_mask) > DifficultyMask.None)
            {
                return false;
            }

            var requiredMask = diff_mask;
            if (difficulty == Difficulty.Expert)
            {
                requiredMask |= DifficultyMask.ExpertPlus;
            }

            var ev = default(DotChartEvent);
            while (YARGChartFileReader.TryParseEvent(ref container, ref ev))
            {
                if (ev.Type == ChartEventType.Note)
                {
                    uint lane = YARGChartFileReader.ExtractWithWhitespace<TChar, uint>(ref container);
                    ulong _ = YARGChartFileReader.Extract<TChar, ulong>(ref container);
                    if (lane <= 4)
                    {
                        part.ActivateDifficulty(difficulty);
                    }
                    else if (lane == 5)
                    {
                        // In other words, the DrumsType.FiveLane bit is active
                        if (drumsType >= DrumsType.FiveLane)
                        {
                            drumsType = DrumsType.FiveLane;
                            part.ActivateDifficulty(difficulty);
                        }
                    }
                    else if (YELLOW_CYMBAL <= lane && lane <= GREEN_CYMBAL)
                    {
                        if (drumsType != DrumsType.FiveLane)
                        {
                            drumsType = DrumsType.ProDrums;
                        }
                    }
                    else if (lane == DOUBLE_BASS_MODIFIER)
                    {
                        if (difficulty == Difficulty.Expert)
                        {
                            part.ActivateDifficulty(Difficulty.ExpertPlus);
                        }
                    }

                    //  Testing against zero would not work in expert
                    if ((part.Difficulties & requiredMask) == requiredMask && drumsType is DrumsType.ProDrums or DrumsType.FiveLane)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        /// <param name="preScannedHeader">The already-scanned header for <paramref name="file"/>,
        /// if the caller has one, so it isn't parsed a second time.</param>
        /// <param name="duetChart">
        /// A duet file sharing this one's audio (see CacheHandler.ScanUltraStarCharts). When
        /// present, <paramref name="file"/> is the solo chart: all metadata and LeadVocals
        /// come from it, while HarmonyVocals.SubTracks comes from the duet's voice count.
        /// </param>
        private static ScanResult ScanUltraStar(IniSubEntry entry, FixedArray<byte> file, FileCollection? collection,
            UltraStarHeader? preScannedHeader, UltraStarChartFile? duetChart)
        {
            // Only the tags and voice count are needed here, not the notes.
            var header = preScannedHeader ?? UltraStarLoader.ScanHeader(file);

            string? title = header.GetMetadata("TITLE");
            if (string.IsNullOrWhiteSpace(title))
            {
                return ScanResult.NoName;
            }

            if (header.VoiceCount == 0)
            {
                return ScanResult.NoNotes;
            }

            UltraStarLoader.TryParseNumber(header.GetMetadata("GAP"), out double gapMs);

            // Blank tags fall back to the default, matching SongMetadata.FillFromIni.
            string? Tag(string key, string? fallback = null) => header.GetTag(key) ?? fallback;

            string? audioFile = header.GetAudioFile();
            if (audioFile == null)
            {
                return ScanResult.NoAudio;
            }

            if (collection is not { } files)
            {
                YargLogger.LogError("[UltraStar] UltraStar is only supported in unpacked folders");
                return ScanResult.NoAudio;
            }

            if (!files.FindFile(FileCollection.ToKey(audioFile), out _))
            {
                return ScanResult.NoAudio;
            }

            // Some charts point #AUDIO at their video. The audio backend can't demux a video
            // container, so fail the scan here instead of failing silently at play time.
            if (Array.IndexOf(VIDEO_EXTENSIONS, Path.GetExtension(audioFile).ToLowerInvariant()) >= 0)
            {
                return ScanResult.UnsupportedAudioFormat;
            }

            entry._metadata = SongMetadata.Default;

            // UltraStarLoader bakes a positive GAP into each note's tick, so mapping it to
            // SongOffset too would apply it twice. It clamps a negative GAP (audio starting
            // before the chart) to 0 ticks, and since SongRunner computes song time as audio
            // position minus SongOffset, that's exactly SongOffset = GAP.
            if (gapMs < 0)
            {
                entry._metadata.SongOffset = (long) gapMs;
            }

            entry._metadata.Name = title!; // We will have returned already if title is null
            entry._metadata.Artist = Tag("ARTIST", SongMetadata.DEFAULT_ARTIST)!;
            entry._metadata.Album = Tag("ALBUM", SongMetadata.DEFAULT_ALBUM)!;
            entry._metadata.Genre = Tag("GENRE", string.Empty)!;
            entry._metadata.Year = Tag("YEAR", SongMetadata.DEFAULT_YEAR)!;
            // #AUTHOR is the legacy synonym for #CREATOR.
            entry._metadata.Charter = Tag("CREATOR") ?? Tag("AUTHOR", SongMetadata.DEFAULT_CHARTER)!;
            entry._metadata.LoadingPhrase = Tag("COMMENT", string.Empty)!;
            // #EDITION maps to Source, like FoF's ini "icon" key. YARG's SongSources.cs rarely
            // has an icon for a USDB edition string; that's expected, not a bug to fix here.
            entry._metadata.Source = Tag("EDITION", SongMetadata.DEFAULT_SOURCE)!;

            entry._audioFile = audioFile;
            entry._cover = Tag("COVER", string.Empty)!;
            entry._video = Tag("VIDEO", string.Empty)!;
            entry._background = Tag("BACKGROUND", string.Empty)!;

            if (UltraStarLoader.TryParseNumber(header.GetMetadata("VIDEOGAP"), out double videoGapSeconds))
            {
                // VIDEOGAP is a seek offset into the video, as Video.Start is.
                entry._metadata.Video.Start = (long) (videoGapSeconds * SongMetadata.MILLISECOND_FACTOR);
            }

            // Seconds, like VIDEOGAP -- not milliseconds.
            if (UltraStarLoader.TryParseNumber(header.GetMetadata("PREVIEWSTART"), out double previewSeconds))
            {
                entry._metadata.Preview.Start = (long) (previewSeconds * SongMetadata.MILLISECOND_FACTOR);
            }

            entry._parts.LeadVocals.Difficulties = DifficultyMask.None;
            entry._parts.HarmonyVocals.Difficulties = DifficultyMask.None;

            entry._parts.LeadVocals.SubTracks = 1;
            entry._parts.LeadVocals.ActivateDifficulty(Difficulty.Expert);
            entry._parts.LeadVocals.Intensity = 0;

            // HarmonyVocals.SubTracks comes from the duet file when merged, not the solo one
            // (whose own VoiceCount is always 1, by the pairing rule in ScanUltraStarCharts).
            int voiceCount = duetChart?.Header.VoiceCount ?? header.VoiceCount;
            if (voiceCount >= 2)
            {
                for (int i = 0; i < voiceCount; i++)
                {
                    entry._parts.HarmonyVocals.ActivateSubtrack(i);
                }
                entry._parts.HarmonyVocals.Intensity = 0;
                entry._parts.HarmonyVocals.ActivateDifficulty(Difficulty.Expert);
            }
            else
            {
                entry._parts.HarmonyVocals.SubTracks = 0;
            }

            // Editing either file changes the hash, so replays against a merged entry stay
            // tied to both of its charts, not just the solo one.
            entry._hash = duetChart is { } duet ? HashCombined(file, duet.Data) : HashWrapper.Hash(file.ReadOnlySpan);
            (entry._parsedYear, entry._yearAsNumber) = ParseYear(entry._metadata.Year);
            entry.SetSortStrings();

            // UltraStar has no length tag.
            FillSongLengthFromAudio(entry, files);
            return ScanResult.Success;
        }

        /// <summary>
        /// Sets the song's length from its audio headers when they record it exactly (far
        /// cheaper than a mixer), else through a mixer. Unchanged if the audio can't be loaded.
        /// </summary>
        private static void FillSongLengthFromAudio(IniSubEntry entry, FileCollection? files)
        {
            if (entry.TryGetExactAudioLength(files, out double seconds))
            {
                entry._metadata.SongLength = (long) (seconds * SongMetadata.MILLISECOND_FACTOR);
                return;
            }

            using var mixer = entry.LoadAudio(0, 0, false);
            if (mixer != null)
            {
                entry._metadata.SongLength = (long) (mixer.Length * SongMetadata.MILLISECOND_FACTOR);
            }
        }

        // Hashes both files' bytes as one buffer, so a merged entry's hash depends on either.
        private static HashWrapper HashCombined(FixedArray<byte> solo, FixedArray<byte> duet)
        {
            var combined = new byte[solo.Length + duet.Length];
            solo.ReadOnlySpan.CopyTo(combined);
            duet.ReadOnlySpan.CopyTo(combined.AsSpan(solo.Length));
            return HashWrapper.Hash(combined);
        }

        private static void SetIntensities(IniModifierCollection modifiers, ref AvailableParts parts)
        {
            if (modifiers.Extract("diff_band", out int intensity))
            {
                parts.BandDifficulty.Intensity = (sbyte) intensity;
                if (intensity != -1)
                {
                    parts.BandDifficulty.SubTracks = 1;
                }
            }

            if (modifiers.Extract("diff_guitar", out intensity))
            {
                parts.ProGuitar_22Fret.Intensity = parts.ProGuitar_17Fret.Intensity = parts.FiveFretGuitar.Intensity = (sbyte) intensity;
            }

            if (modifiers.Extract("diff_bass", out intensity))
            {
                parts.ProBass_22Fret.Intensity = parts.ProBass_17Fret.Intensity = parts.FiveFretBass.Intensity = (sbyte) intensity;
            }

            if (modifiers.Extract("diff_rhythm", out intensity))
            {
                parts.FiveFretRhythm.Intensity = (sbyte) intensity;
            }

            if (modifiers.Extract("diff_guitar_coop", out intensity))
            {
                parts.FiveFretCoopGuitar.Intensity = (sbyte) intensity;
            }

            if (modifiers.Extract("diff_guitarghl", out intensity))
            {
                parts.SixFretGuitar.Intensity = (sbyte) intensity;
            }

            if (modifiers.Extract("diff_bassghl", out intensity))
            {
                parts.SixFretBass.Intensity = (sbyte) intensity;
            }

            if (modifiers.Extract("diff_rhythm_ghl", out intensity))
            {
                parts.SixFretRhythm.Intensity = (sbyte) intensity;
            }

            if (modifiers.Extract("diff_guitar_coop_ghl", out intensity))
            {
                parts.SixFretCoopGuitar.Intensity = (sbyte) intensity;
            }

            if (modifiers.Extract("diff_keys_ghl", out intensity))
            {
                parts.SixLaneKeys.Intensity = (sbyte) intensity;
            }

            if (modifiers.Extract("diff_keys", out intensity))
            {
                parts.ProKeys.Intensity = parts.Keys.Intensity = (sbyte) intensity;
            }

            if (modifiers.Extract("diff_drums", out intensity))
            {
                parts.FourLaneDrums.Intensity = (sbyte) intensity;
                parts.ProDrums.Intensity = (sbyte) intensity;
                parts.FiveLaneDrums.Intensity = (sbyte) intensity;
                parts.EliteDrums.Intensity = (sbyte) intensity;
            }

            if (modifiers.Extract("diff_drums_real", out intensity) && intensity != -1)
            {
                parts.ProDrums.Intensity = (sbyte) intensity;
                parts.EliteDrums.Intensity = (sbyte) intensity;
                if (parts.FourLaneDrums.Intensity == -1)
                {
                    parts.FourLaneDrums.Intensity = parts.ProDrums.Intensity;
                }
            }

            if (modifiers.Extract("diff_elite_drums", out intensity) && intensity != -1)
            {
                parts.EliteDrums.Intensity = (sbyte) intensity;

                if (parts.ProDrums.Intensity == -1)
                {
                    parts.ProDrums.Intensity = (sbyte) intensity;
                }

                if (parts.FourLaneDrums.Intensity == -1)
                {
                    parts.FourLaneDrums.Intensity = (sbyte) intensity;
                }

                if (parts.FiveLaneDrums.Intensity == -1)
                {
                    parts.FiveLaneDrums.Intensity = (sbyte) intensity;
                }
            }

            if (modifiers.Extract("diff_guitar_real", out intensity) && intensity != -1)
            {
                parts.ProGuitar_22Fret.Intensity = parts.ProGuitar_17Fret.Intensity = (sbyte) intensity;
                if (parts.FiveFretGuitar.Intensity == -1)
                {
                    parts.FiveFretGuitar.Intensity = parts.ProGuitar_17Fret.Intensity;
                }
            }

            if (modifiers.Extract("diff_bass_real", out intensity) && intensity != -1)
            {
                parts.ProBass_22Fret.Intensity = parts.ProBass_17Fret.Intensity = (sbyte) intensity;
                if (parts.FiveFretBass.Intensity == -1)
                {
                    parts.FiveFretBass.Intensity = parts.ProBass_17Fret.Intensity;
                }
            }

            if (modifiers.Extract("diff_guitar_real_22", out intensity) && intensity != -1)
            {
                parts.ProGuitar_22Fret.Intensity = (sbyte) intensity;
                if (parts.ProGuitar_17Fret.Intensity == -1)
                {
                    parts.ProGuitar_17Fret.Intensity = parts.ProGuitar_22Fret.Intensity;
                }

                if (parts.FiveFretGuitar.Intensity == -1)
                {
                    parts.FiveFretGuitar.Intensity = parts.ProGuitar_22Fret.Intensity;
                }
            }

            if (modifiers.Extract("diff_bass_real_22", out intensity) && intensity != -1)
            {
                parts.ProBass_22Fret.Intensity = (sbyte) intensity;
                if (parts.ProBass_17Fret.Intensity == -1)
                {
                    parts.ProBass_17Fret.Intensity = parts.ProBass_22Fret.Intensity;
                }

                if (parts.FiveFretBass.Intensity == -1)
                {
                    parts.FiveFretBass.Intensity = parts.ProBass_22Fret.Intensity;
                }
            }

            if (modifiers.Extract("diff_keys_real", out intensity) && intensity != -1)
            {
                parts.ProKeys.Intensity = (sbyte) intensity;
                if (parts.Keys.Intensity == -1)
                {
                    parts.Keys.Intensity = parts.ProKeys.Intensity;
                }
            }

            if (modifiers.Extract("diff_vocals", out intensity))
            {
                parts.HarmonyVocals.Intensity = parts.LeadVocals.Intensity = (sbyte) intensity;
            }

            if (modifiers.Extract("diff_vocals_harm", out intensity) && intensity != -1)
            {
                parts.HarmonyVocals.Intensity = (sbyte) intensity;
                if (parts.LeadVocals.Intensity == -1)
                {
                    parts.LeadVocals.Intensity = parts.HarmonyVocals.Intensity;
                }
            }
        }

        private static (string Parsed, int AsNumber) ParseYear(string str)
        {
            const int MINIMUM_YEAR_DIGITS = 4;
            for (int start = 0; start <= str.Length - MINIMUM_YEAR_DIGITS; ++start)
            {
                int curr = start;
                int number = 0;
                while (curr < str.Length && char.IsDigit(str[curr]))
                {
                    unchecked
                    {
                        number = 10 * number + str[curr] - '0';
                    }
                    ++curr;
                }

                if (curr >= start + MINIMUM_YEAR_DIGITS)
                {
                    return (str[start..curr], number);
                }
            }
            return (str, int.MaxValue);
        }
    }
}
