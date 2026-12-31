using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using YARG.Core.Replays;
using YARG.Core.Song;
using YARG.Core.Utility;
using YARG.Replays;

namespace YARG.Editor
{
    public static partial class VocalsSessionAcceptance
    {
        public static void RunReplayCacheChecks()
        {
            var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"yarg-replay-cache-{Guid.NewGuid():N}"));
            var cachePath = Path.Combine(root.CreateSubdirectory("importedReplays").FullName, "cache.bin");
            var fixtures = Path.Combine(Application.dataPath, "..", "YARG.Core", "YARG.Core.UnitTests",
                "Replays", "Fixtures", "Vocals");

            const BindingFlags fields = BindingFlags.Static | BindingFlags.NonPublic;
            var cacheFile = typeof(ReplayContainer).GetField("_replayCacheFile", fields);
            var byHash = typeof(ReplayContainer).GetField("_replayHashMap", fields);
            var byPath = typeof(ReplayContainer).GetField("_replayFileMap", fields);
            var previousFile = cacheFile.GetValue(null);
            var previousHashes = byHash.GetValue(null);
            var previousPaths = byPath.GetValue(null);
            var hashes = new Dictionary<HashWrapper, ReplayInfo>();
            var paths = new Dictionary<string, ReplayInfo>();

            try
            {
                cacheFile.SetValue(null, cachePath);
                byHash.SetValue(null, hashes);
                byPath.SetValue(null, paths);
                string[] names = { "v19-free.replay", "v20-identities.replay", "v5-metadata.replay" };
                using (var writer = new NullStringBinaryWriter(File.Create(cachePath)))
                {
                    writer.Write(26_08_12_01);
                    writer.Write(names.Length + 1);
                    foreach (var name in names)
                    {
                        string path = Path.Combine(root.FullName, name);
                        File.Copy(Path.Combine(fixtures, name), path);
                        var (result, info) = ReplayIO.TryReadMetadata(path);
                        Check(result == ReplayReadResult.Valid || result == ReplayReadResult.MetadataOnly, name);
                        if (name == names[0])
                        {
                            writer.Write(Path.Combine(root.FullName, "removed.replay"));
                            info.Serialize(writer);
                        }
                        writer.Write(path);
                        info.Serialize(writer);
                    }
                }

                for (var startup = 0; startup < 2; startup++)
                {
                    paths.Clear();
                    hashes.Clear();
                    ReplayContainer.LoadReplayCache();
                    Check(paths.Count == 3 && hashes.Count == 3, "A missing replay must be skipped independently.");
                    var free = paths[Path.Combine(root.FullName, names[0])];
                    var multi = paths[Path.Combine(root.FullName, names[1])];
                    var legacy = paths[Path.Combine(root.FullName, names[2])];
                    Check(free.ReplayVersion == 19 && free.EngineVersion == 6 &&
                        ReplayIO.TryLoadData(free, default).Result == ReplayReadResult.Valid,
                        "The cached external Free Harmony replay must load using its recorded version.");
                    Check(multi.ReplayVersion == 20 && multi.EngineVersion == 7 && multi.CensorshipEnabled &&
                        multi.Pauses.Length == 1 && multi.Stats[0].Score == 375 &&
                        multi.Stats.Select(stat => stat.IsReplayPlayer).SequenceEqual(new[] { false, true, false, true, false, true }) &&
                        ReplayIO.TryLoadData(multi, default).Result == ReplayReadResult.Valid,
                        "The cached multi-mic replay must retain its scores, pauses and replay-player flags.");
                    Check(legacy.ReplayVersion == 5, "Metadata-only imports retain their recorded version.");
                    ReplayContainer.WriteReplayCache();
                }

                File.Delete(Path.Combine(root.FullName, names[2]));
                paths.Clear();
                hashes.Clear();
                ReplayContainer.LoadReplayCache();
                Check(paths.Count == 2 && hashes.Count == 2, "Reopening the new cache drops deleted files.");

                File.WriteAllBytes(cachePath, new byte[4]);
                paths.Clear();
                hashes.Clear();
                ReplayContainer.LoadReplayCache();
                Check(paths.Count == 0 && hashes.Count == 0, "Unknown cache revisions require rediscovery.");
            }
            finally
            {
                cacheFile.SetValue(null, previousFile);
                byHash.SetValue(null, previousHashes);
                byPath.SetValue(null, previousPaths);
                root.Delete(true);
            }
        }
    }
}