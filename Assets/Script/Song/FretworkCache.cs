using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using YARG.Core;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Menu.MusicLibrary;
using YARG.Settings;

namespace YARG.Song
{
    public enum FretworkScoringMode
    {
        RemapDiff,
        CalcTier,
    }

    public static class FretworkCache
    {
        private const int FILE_VERSION = 2;

        private static readonly Instrument[] Instruments =
        {
            Instrument.FiveFretGuitar,
            Instrument.FiveFretBass,
            Instrument.FiveFretRhythm,
            Instrument.FiveFretCoopGuitar,
            Instrument.Keys,
            Instrument.FourLaneDrums,
            Instrument.ProDrums,
            Instrument.FiveLaneDrums,
        };

        private static Dictionary<HashWrapper, double[]> _scores;

        private static string FilePath => Path.Combine(PathHelper.PersistentDataPath, "fretwork.bin");

        public static async UniTask Generate()
        {
            using var context = new LoadingContext();
            context.SetLoadingText("Calculating chart difficulties...");

            _scores = Load();
            var songs = SongContainer.UnfilteredSongs
                .GroupBy(song => song.Hash)
                .Select(group => group.First())
                .Where(song => !_scores.ContainsKey(song.Hash) && Instruments.Any(song.HasInstrument))
                .ToArray();
            var results = new ConcurrentDictionary<HashWrapper, double[]>();
            int processed = 0;

            var logLevel = YargLogger.MinimumLogLevel;
            YargLogger.MinimumLogLevel = LogLevel.Error;
            try
            {
                var task = UniTask.RunOnThreadPool(() =>
                {
                    var options = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount };
                    Parallel.ForEach(songs, options, song =>
                    {
                        try
                        {
                            var chart = song.LoadChart();
                            if (chart != null)
                            {
                                results[song.Hash] = Instruments.Select(instrument => song.HasInstrument(instrument) ? FretworkDifficulty.GetD(chart, instrument) : -1).ToArray();
                            }
                            else
                            {
                                YargLogger.LogError($"No chart: {song.ActualLocation}");
                            }
                        }
                        catch (Exception ex)
                        {
                            YargLogger.LogException(ex, $"Failed to calculate the difficulty of {song.Artist} - {song.Name}");
                        }
                        Interlocked.Increment(ref processed);
                    });
                });

                while (task.Status == UniTaskStatus.Pending)
                {
                    context.SetSubText($"Songs processed: {processed} / {songs.Length}");
                    await UniTask.NextFrame();
                }
                await task;
            }
            finally
            {
                YargLogger.MinimumLogLevel = logLevel;
            }

            foreach (var pair in results)
            {
                _scores[pair.Key] = pair.Value;
            }
            Save();
            Refresh();
        }

        public static void Apply(IEnumerable<SongEntry> songs)
        {
            _scores ??= Load();

            bool enabled = SettingsManager.Settings.UseFretworkDifficulties.Value;
            var scoring = SettingsManager.Settings.FretworkScoring.Value;
            foreach (var song in songs)
            {
                song.FretworkIntensities = enabled && _scores.TryGetValue(song.Hash, out var scores) ? ToOverrides(scores, scoring) : null;
            }
        }

        public static void Refresh()
        {
            Apply(SongContainer.UnfilteredSongs);
            SongContainer.RequestContainerRefresh();
            MusicLibraryMenu.SetReload(MusicLibraryReloadState.Full);
        }

        private static Dictionary<Instrument, sbyte> ToOverrides(double[] scores, FretworkScoringMode scoring)
        {
            var overrides = new Dictionary<Instrument, sbyte>();
            for (int i = 0; i < scores.Length; i++)
            {
                if (scores[i] >= 0)
                {
                    overrides[Instruments[i]] = (sbyte) (scoring == FretworkScoringMode.CalcTier
                        ? FretworkDifficulty.GetCalcTier(scores[i], Instruments[i])
                        : FretworkDifficulty.GetTier(scores[i], Instruments[i]));
                }
            }
            return overrides;
        }

        private static void Save()
        {
            using var writer = new BinaryWriter(File.Create(FilePath));
            writer.Write(FILE_VERSION);
            writer.Write(_scores.Count);
            foreach (var pair in _scores)
            {
                pair.Key.Serialize(writer);
                foreach (var score in pair.Value)
                {
                    writer.Write(score);
                }
            }
        }

        private static Dictionary<HashWrapper, double[]> Load()
        {
            var scores = new Dictionary<HashWrapper, double[]>();
            if (!File.Exists(FilePath))
            {
                return scores;
            }

            try
            {
                using var stream = File.OpenRead(FilePath);
                using var reader = new BinaryReader(stream);
                if (reader.ReadInt32() != FILE_VERSION)
                {
                    return scores;
                }

                int count = reader.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    var hash = HashWrapper.Deserialize(stream);
                    var values = new double[Instruments.Length];
                    for (int j = 0; j < values.Length; j++)
                    {
                        values[j] = reader.ReadDouble();
                    }
                    scores[hash] = values;
                }
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to load the calculated difficulties");
                scores.Clear();
            }
            return scores;
        }
    }
}
