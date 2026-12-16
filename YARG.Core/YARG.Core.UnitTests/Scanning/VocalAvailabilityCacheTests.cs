using System.Buffers.Binary;
using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Extensions;
using YARG.Core.Song;
using YARG.Core.Song.Cache;
using YARG.Core.UnitTests.Song;

namespace YARG.Core.UnitTests.Scanning;

[TestFixture]
[NonParallelizable]
public class VocalAvailabilityCacheTests
{
    [TestCase("base")]
    [TestCase("update")]
    [TestCase("upgrade")]
    [TestCase("update-replaces-harm1")]
    [TestCase("update-shortens-harm1")]
    public void SparseHarmonyAvailabilitySurvivesCacheRebuildAndReopen(string source)
    {
        string temp = Path.Combine(Path.GetTempPath(), $"yarg-vocal-availability-{Guid.NewGuid():N}");
        try
        {
            string library = Path.Combine(temp, "library");
            var expected = source switch
            {
                "update-replaces-harm1" => new Dictionary<string, int> { ["interior"] = 0b100, ["disjoint"] = 0b100 },
                "update-shortens-harm1" => new Dictionary<string, int> { ["interior"] = 0 },
                _ => new Dictionary<string, int>
                {
                    ["interior"] = 0b100, ["pickup"] = 0b100, ["disjoint"] = 0, ["mixed"] = 0b010,
                    ["first-pickup"] = 0b001,
                },
            };
            CreateLibrary(library, source, expected.Keys);
            string cachePath = Path.Combine(temp, "songcache.bin");
            SongEntry[] Scan(bool quick) => CacheHandler.RunScan(quick, cachePath, Path.Combine(temp, "badsongs.txt"),
                false, new() { library }).Entries.Values.SelectMany(entries => entries).ToArray();
            var original = Verify(Scan(false), expected);
            Assert.That(Verify(Scan(false), expected), Is.EquivalentTo(original));
            Assert.That(Verify(Scan(true), expected), Is.EquivalentTo(original));
            Assert.That(CacheHandler.Progress.Stage, Is.EqualTo(ScanStage.LoadingCache));

            byte[] cache = File.ReadAllBytes(cachePath);
            int currentVersion = BinaryPrimitives.ReadInt32LittleEndian(cache);
            BinaryPrimitives.WriteInt32LittleEndian(cache, 26_12_01_01);
            File.WriteAllBytes(cachePath, cache);

            Assert.That(Verify(Scan(true), expected), Is.EquivalentTo(original));
            Assert.That(BinaryPrimitives.ReadInt32LittleEndian(File.ReadAllBytes(cachePath)), Is.EqualTo(currentVersion));
            Assert.That(currentVersion, Is.Not.EqualTo(26_12_01_01));
            Assert.That(Verify(Scan(true), expected), Is.EquivalentTo(original));
            Assert.That(CacheHandler.Progress.Stage, Is.EqualTo(ScanStage.LoadingCache));
        }
        finally
        {
            if (Directory.Exists(temp))
            {
                Directory.Delete(temp, true);
            }
        }
    }

    private static (string Name, HashWrapper Hash)[] Verify(SongEntry[] entries, Dictionary<string, int> expected)
    {
        Assert.That(entries.Select(entry => entry.Name.ToString()), Is.EquivalentTo(expected.Keys));
        foreach (var entry in entries)
        {
            int mask = expected[entry.Name.ToString()];
            var chart = entry.LoadChart();
            Assert.That(chart, Is.Not.Null);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(entry[Instrument.Harmony].SubTracks, Is.EqualTo(mask), entry.Name.ToString());
                Assert.That(entry.HasInstrument(Instrument.Harmony), Is.EqualTo(mask != 0));
                Assert.That(entry.HasInstrument(Instrument.PartyVocals), Is.EqualTo(mask != 0));
                Assert.That(SongEntryScanningTests.HarmonyContentMask(chart!), Is.EqualTo(mask));
                bool loaded = VocalChartSelector.TryResolve(chart!, VocalChartSelection.Harmonies, out var loadedSelection);
                bool cached = VocalChartSelector.TryResolve(entry, VocalChartSelection.Harmonies, out var cachedSelection);
                Assert.That(loaded, Is.EqualTo(mask != 0));
                Assert.That(cached, Is.EqualTo(loaded));
                Assert.That(cachedSelection, Is.EqualTo(loadedSelection));
            }
        }
        return entries.Select(entry => (entry.Name.ToString(), entry.Hash)).ToArray();
    }

    private static void CreateLibrary(string library, string source, IEnumerable<string> names)
    {
        string songs = Path.Combine(library, "songs");
        Directory.CreateDirectory(songs);
        string dta = string.Concat(names.Select(name => $$"""
            ({{name}}
              (name "{{name}}")
              (song_length 60000)
              (song (name "songs/{{name}}/{{name}}") (pans (0.0)) (vols (0.0)) (cores (0.0)))
            )

            """));
        File.WriteAllText(Path.Combine(songs, "songs.dta"), dta);
        string overlays = Path.Combine(library, "package", source == "upgrade" ? "songs_upgrades" : "songs_updates");
        if (source != "base")
        {
            Directory.CreateDirectory(overlays);
            string overlayDta = source == "upgrade" ? RBProUpgrade.UPGRADES_DTA : RBCONEntry.SONGUPDATES_DTA;
            WriteWithCacheTimestamp(Path.Combine(overlays, overlayDta), System.Text.Encoding.UTF8.GetBytes(dta));
        }

        foreach (string name in names)
        {
            string song = Path.Combine(songs, name);
            Directory.CreateDirectory(song);
            byte[] chart = SongEntryScanningTests.SparseHarmonyMidi(name);
            string baseMidi = Path.Combine(song, name + ".mid");
            bool replacesHarm1 = source is "update-replaces-harm1" or "update-shortens-harm1";
            WriteWithCacheTimestamp(baseMidi, source == "base" || replacesHarm1
                ? chart : SongEntryScanningTests.SparseHarmonyMidi("guitar"));
            if (source == "upgrade")
            {
                WriteWithCacheTimestamp(Path.Combine(overlays, name + "_plus.mid"), chart);
            }
            else if (source == "update" || replacesHarm1)
            {
                string folder = Path.Combine(overlays, name);
                Directory.CreateDirectory(folder);
                WriteWithCacheTimestamp(Path.Combine(folder, name + "_update.mid"), replacesHarm1
                    ? SongEntryScanningTests.SparseHarmonyMidi(source == "update-shortens-harm1"
                        ? "short-window-only" : "late-window-only") : chart);
            }

            using var mogg = File.Create(Path.Combine(song, name + ".mogg"));
            mogg.Write(RBCONEntry.UNENCRYPTED_MOGG, Endianness.Little);
        }
    }

    private static void WriteWithCacheTimestamp(string path, byte[] content)
    {
        File.WriteAllBytes(path, content);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
    }
}