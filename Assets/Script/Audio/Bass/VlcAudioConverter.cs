#if UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX
#nullable enable
using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Threading;
using YARG.Core.Extensions;
using YARG.Core.IO;
using YARG.Core.Logging;

namespace YARG.Audio.BASS
{
    /// <summary>
    ///     Converts MP4 audio that BASS can't decode to WAV, with the user's installed VLC.
    /// </summary>
    internal static class VlcAudioConverter
    {
        private const int TIMEOUT_MILLISECONDS       = 30_000;
        private const int START_TIMEOUT_MILLISECONDS = 5_000;
        private const int POLL_MILLISECONDS          = 5;

        // VLC drops the first AAC frame, which would put the whole song ahead of its chart.
        // VLC 4 doesn't if the file's edit list already skips it; those files end up this much late.
        private const int DROPPED_FRAMES = 1024;

        private static readonly TimeSpan MAX_MISSING_LENGTH = TimeSpan.FromSeconds(1);

        // The type of an MP4 file's first box, which follows its four-byte size.
        private static readonly FourCC FTYP = new('f', 't', 'y', 'p');

        private static readonly FourCC FMT  = new('f', 'm', 't', ' ');
        private static readonly FourCC DATA = new('d', 'a', 't', 'a');

        private readonly struct WavHeader
        {
            public readonly byte[] Bytes;
            public readonly int    FrameSize;
            public readonly int    BytesPerSecond;

            public WavHeader(byte[] bytes, int frameSize, int bytesPerSecond)
            {
                Bytes = bytes;
                FrameSize = frameSize;
                BytesPerSecond = bytesPerSecond;
            }
        }

        /// <summary>Whether the stream holds an MP4 container. Leaves its position where it found it.</summary>
        public static bool IsMp4(Stream stream)
        {
            const int BOX_SIZE_BYTES = 4;
            const int BOX_HEADER_BYTES = 8;
            if (!stream.CanSeek || stream.Length - stream.Position < BOX_HEADER_BYTES)
            {
                return false;
            }

            long position = stream.Position;
            stream.Position = position + BOX_SIZE_BYTES;
            bool isMp4 = FTYP.Matches(stream);
            stream.Position = position;
            return isMp4;
        }

        /// <summary>
        ///     Blocks until the whole stream is converted, about a second for a song. Leaves <paramref name="stream"/>
        ///     open at the same position. Leaves no file behind on failure.
        /// </summary>
        public static bool TryConvertToWav(Stream stream, string wavPath)
        {
            if (!LibVlcNative.Initialize())
            {
                return false;
            }

            string inputCopyPath = wavPath + ".mp4";
            string convertedPath = wavPath + ".raw";
            try
            {
                string inputPath;
                if (stream is FileStream { Position: 0 } file)
                {
                    inputPath = file.Name;
                }
                else
                {
                    inputPath = inputCopyPath;
                    CopyToFile(stream, inputCopyPath);
                }

                if (Convert(inputPath, convertedPath) is not LibVlcNative.SourceAudio source)
                {
                    YargLogger.LogFormatError("VLC failed to convert the audio of {0}", inputPath);
                    return false;
                }

                RestoreStart(convertedPath, wavPath, source);
                return true;
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to convert audio with VLC");
                TryDelete(wavPath);
                return false;
            }
            finally
            {
                TryDelete(inputCopyPath);
                TryDelete(convertedPath);
            }
        }

        private static void CopyToFile(Stream stream, string path)
        {
            long position = stream.Position;
            try
            {
                using var copy = File.Create(path);
                stream.CopyTo(copy);
            }
            finally
            {
                stream.Position = position;
            }
        }

        private static LibVlcNative.SourceAudio? Convert(string inputPath, string outputPath)
        {
            var player = LibVlcNative.CreatePlayer(inputPath,
                $":sout=#transcode{{acodec=s16l}}:std{{access=file,mux=wav,dst='{EscapeOption(outputPath)}'}}");
            if (player == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                if (!LibVlcNative.Play(player) || !WaitUntilFinished(player))
                {
                    return null;
                }

                return LibVlcNative.GetSourceAudio(player);
            }
            finally
            {
                LibVlcNative.ReleasePlayer(player);
            }
        }

        private static string EscapeOption(string value) => value.Replace("\\", "\\\\").Replace("'", "\\'");

        // Polled, because a managed callback would attach libVLC's threads to Mono, and its GC hangs on any
        // thread that blocks signals.
        private static bool WaitUntilFinished(IntPtr player)
        {
            bool started = false;
            var elapsed = Stopwatch.StartNew();
            while (elapsed.ElapsedMilliseconds < TIMEOUT_MILLISECONDS)
            {
                switch (LibVlcNative.GetState(player))
                {
                    case LibVlcNative.PlayerState.Running:
                        started = true;
                        break;
                    case LibVlcNative.PlayerState.NotStarted when started:
                    case LibVlcNative.PlayerState.Finished:
                        return true;
                    case LibVlcNative.PlayerState.Failed:
                    case LibVlcNative.PlayerState.NotStarted when elapsed.ElapsedMilliseconds > START_TIMEOUT_MILLISECONDS:
                        return false;
                }

                Thread.Sleep(POLL_MILLISECONDS);
            }

            return false;
        }

        private static void RequireWholeSong(long convertedBytes, int bytesPerSecond, TimeSpan? sourceLength)
        {
            var convertedLength = TimeSpan.FromSeconds((double) convertedBytes / bytesPerSecond);
            if (sourceLength.HasValue && sourceLength.Value - convertedLength > MAX_MISSING_LENGTH)
            {
                throw new InvalidDataException(
                    $"VLC converted only {convertedLength.TotalSeconds:F1} of {sourceLength.Value.TotalSeconds:F1} seconds");
            }
        }

        /// <summary>Copies the WAV with silence in place of the audio that VLC dropped.</summary>
        private static void RestoreStart(string convertedPath, string outputPath, LibVlcNative.SourceAudio source)
        {
            using var converted = File.OpenRead(convertedPath);
            var wavHeader = ReadHeader(converted);
            byte[] header = wavHeader.Bytes;
            long convertedBytes = converted.Length - header.Length;
            RequireWholeSong(convertedBytes, wavHeader.BytesPerSecond, source.Length);

            int silentBytes = source.IsAac ? DROPPED_FRAMES * wavHeader.FrameSize : 0;
            long dataBytes = convertedBytes + silentBytes;
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), (uint) (header.Length - 8 + dataBytes));
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(header.Length - 4), (uint) dataBytes);

            using var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write);
            output.Write(header, 0, header.Length);
            output.Write(new byte[silentBytes], 0, silentBytes);
            converted.CopyTo(output);
        }

        /// <summary>Reads everything up to the samples, leaving the stream there.</summary>
        private static WavHeader ReadHeader(Stream wav)
        {
            const int RIFF_HEADER_SIZE = 12;
            const int CHUNK_HEADER_SIZE = 8;

            int frameSize = 0;
            int bytesPerSecond = 0;
            wav.Position = RIFF_HEADER_SIZE;
            while (wav.Position + CHUNK_HEADER_SIZE <= wav.Length)
            {
                var id = new FourCC(wav);
                uint size = wav.Read<uint>(Endianness.Little);
                long body = wav.Position;
                if (id == DATA && frameSize > 0 && body < wav.Length)
                {
                    wav.Position = 0;
                    return new WavHeader(wav.ReadBytes((int) body), frameSize, bytesPerSecond);
                }

                if (id == FMT)
                {
                    // Format (2), channel count (2), sample rate (4), bytes per second (4)
                    wav.Position = body + 8;
                    bytesPerSecond = wav.Read<int>(Endianness.Little);
                    frameSize = wav.Read<short>(Endianness.Little);
                }

                wav.Position = body + size + (size & 1);
            }

            throw new InvalidDataException("VLC wrote no audio");
        }

        public static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to delete a temporary audio file");
            }
        }
    }
}
#endif
