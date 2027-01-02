#nullable enable
using System;
using System.IO;
#if UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX
using YARG.Core.Logging;
#endif

namespace YARG.Audio.BASS
{
    /// <summary>
    ///     Gives BASS a stream it can decode. BASS decodes AAC through the OS's codecs, and Linux has none, so MP4
    ///     audio is converted to a temporary WAV there. The last one is kept, so previewing, starting and restarting
    ///     a song converts it once. Streams already handed out stay usable after their WAV is deleted. WAVs that a
    ///     crash left behind are deleted at startup once they are a day old, as newer ones may belong to another
    ///     running YARG.
    /// </summary>
    internal sealed class BassStreamConverter : IDisposable
    {
#if UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX
        private const string TEMP_FILE_PREFIX = "yarg-audio-";

        private static readonly TimeSpan LEFTOVER_AGE = TimeSpan.FromDays(1);

        private readonly object _lock = new();

        private CachedWav? _lastWav;

        private readonly struct SourceFile : IEquatable<SourceFile>
        {
            private readonly string   _path;
            private readonly long     _length;
            private readonly DateTime _lastWriteTime;

            public SourceFile(FileStream file)
            {
                _path = file.Name;
                _length = file.Length;
                _lastWriteTime = File.GetLastWriteTimeUtc(file.Name);
            }

            public bool Equals(SourceFile other) =>
                _path == other._path && _length == other._length && _lastWriteTime == other._lastWriteTime;
        }

        private sealed class CachedWav
        {
            public readonly SourceFile Source;
            public readonly string     WavPath;

            public CachedWav(SourceFile source, string wavPath)
            {
                Source = source;
                WavPath = wavPath;
            }
        }

        public BassStreamConverter()
        {
            DeleteLeftovers();
        }

        public Stream? MakeDecodable(Stream stream)
        {
            if (!VlcAudioConverter.IsMp4(stream) || BassX.CanDecode(stream))
            {
                return stream;
            }

            var wav = stream is FileStream { Position: 0 } file
                ? OpenCachedOrConvert(file)
                : ConvertOnce(stream);
            if (wav != null)
            {
                stream.Dispose();
            }

            return wav;
        }

        public void Dispose() => ReplaceLastWav(null);

        private Stream? OpenCachedOrConvert(FileStream file)
        {
            var source = new SourceFile(file);
            if (OpenCached(source) is Stream cached)
            {
                return cached;
            }

            string wavPath = CreateTempPath();
            if (!VlcAudioConverter.TryConvertToWav(file, wavPath))
            {
                return null;
            }

            var wav = OpenWav(wavPath);
            ReplaceLastWav(new CachedWav(source, wavPath));
            return wav;
        }

        private static Stream? ConvertOnce(Stream stream)
        {
            string wavPath = CreateTempPath();
            if (!VlcAudioConverter.TryConvertToWav(stream, wavPath))
            {
                return null;
            }

            var wav = OpenWav(wavPath);
            VlcAudioConverter.TryDelete(wavPath);
            return wav;
        }

        private Stream? OpenCached(SourceFile source)
        {
            lock (_lock)
            {
                return _lastWav != null && _lastWav.Source.Equals(source) ? OpenWav(_lastWav.WavPath) : null;
            }
        }

        private void ReplaceLastWav(CachedWav? wav)
        {
            lock (_lock)
            {
                if (_lastWav != null)
                {
                    VlcAudioConverter.TryDelete(_lastWav.WavPath);
                }

                _lastWav = wav;
            }
        }

        private static string CreateTempPath() =>
            Path.Combine(Path.GetTempPath(), $"{TEMP_FILE_PREFIX}{Guid.NewGuid():N}.wav");

        private static Stream? OpenWav(string path)
        {
            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            }
            catch (IOException ex)
            {
                YargLogger.LogException(ex, "Failed to open converted audio");
                return null;
            }
        }

        private static void DeleteLeftovers()
        {
            try
            {
                foreach (string path in Directory.GetFiles(Path.GetTempPath(), TEMP_FILE_PREFIX + "*"))
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > LEFTOVER_AGE)
                    {
                        VlcAudioConverter.TryDelete(path);
                    }
                }
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to look for leftover converted audio");
            }
        }
#else
        public Stream? MakeDecodable(Stream stream) => stream;

        public void Dispose()
        {
        }
#endif
    }
}
