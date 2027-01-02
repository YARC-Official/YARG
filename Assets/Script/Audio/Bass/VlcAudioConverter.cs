#if UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX
#nullable enable
using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Threading;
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

        // The type of an MP4 file's first box, which follows its four-byte size.
        private static readonly byte[] FTYP = { (byte) 'f', (byte) 't', (byte) 'y', (byte) 'p' };

        /// <summary>Whether the stream holds an MP4 container. Leaves its position where it found it.</summary>
        public static bool IsMp4(Stream stream)
        {
            if (!stream.CanSeek)
            {
                return false;
            }

            long position = stream.Position;
            Span<byte> header = stackalloc byte[8];
            int total = 0;
            int read;
            while (total < header.Length && (read = stream.Read(header[total..])) > 0)
            {
                total += read;
            }

            stream.Position = position;
            return total == header.Length && header[4..].SequenceEqual(FTYP);
        }

        /// <summary>
        ///     Blocks until the whole stream is converted, about a second for a song. Leaves <paramref name="stream"/>
        ///     open at the same position. The WAV's file is gone once <paramref name="wav"/> is closed.
        /// </summary>
        public static bool TryConvertToWav(Stream stream, out Stream? wav)
        {
            wav = null;
            if (!LibVlcNative.Initialize())
            {
                return false;
            }

            string tempPath = Path.Combine(Path.GetTempPath(), $"yarg-audio-{Guid.NewGuid():N}");
            string inputCopyPath = tempPath + ".mp4";
            string convertedPath = tempPath + "-raw.wav";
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

                if (!Convert(inputPath, convertedPath))
                {
                    YargLogger.LogFormatError("VLC failed to convert the audio of {0}", inputPath);
                    return false;
                }

                wav = RestoreStart(convertedPath, tempPath + ".wav");
                return true;
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to convert audio with VLC");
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

        private static bool Convert(string inputPath, string outputPath)
        {
            var player = LibVlcNative.CreatePlayer(inputPath,
                $":sout=#transcode{{acodec=s16l}}:std{{access=file,mux=wav,dst='{outputPath}'}}", ":no-video");
            if (player == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                return LibVlcNative.Play(player) && WaitUntilFinished(player);
            }
            finally
            {
                LibVlcNative.ReleasePlayer(player);
            }
        }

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

        /// <summary>Copies the WAV with silence in place of the audio that VLC dropped.</summary>
        private static Stream RestoreStart(string convertedPath, string outputPath)
        {
            using var converted = File.OpenRead(convertedPath);
            var header = ReadHeader(converted, out int frameSize);

            int silentBytes = DROPPED_FRAMES * frameSize;
            long dataBytes = converted.Length - header.Length + silentBytes;
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), (uint) (header.Length - 8 + dataBytes));
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(header.Length - 4), (uint) dataBytes);

            var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.ReadWrite,
                FileShare.ReadWrite | FileShare.Delete);
            try
            {
                // An open file stays usable after it is deleted, and this way a crash can't leave it behind.
                File.Delete(outputPath);

                output.Write(header, 0, header.Length);
                output.Write(new byte[silentBytes], 0, silentBytes);
                converted.CopyTo(output);
                output.Position = 0;
                return output;
            }
            catch
            {
                output.Dispose();
                throw;
            }
        }

        /// <summary>Reads everything up to the samples, leaving the stream there.</summary>
        private static byte[] ReadHeader(Stream wav, out int frameSize)
        {
            const int RIFF_HEADER_SIZE = 12;
            const int CHUNK_HEADER_SIZE = 8;
            const uint FMT_ID = 0x20746D66;
            const uint DATA_ID = 0x61746164;

            frameSize = 0;
            using var reader = new BinaryReader(wav, System.Text.Encoding.ASCII, leaveOpen: true);
            wav.Position = RIFF_HEADER_SIZE;
            while (wav.Position + CHUNK_HEADER_SIZE <= wav.Length)
            {
                uint id = reader.ReadUInt32();
                uint size = reader.ReadUInt32();
                long body = wav.Position;
                if (id == DATA_ID && frameSize > 0 && body < wav.Length)
                {
                    wav.Position = 0;
                    return reader.ReadBytes((int) body);
                }

                if (id == FMT_ID)
                {
                    // Format (2), channel count (2), sample rate (4), bytes per second (4)
                    wav.Position = body + 12;
                    frameSize = reader.ReadInt16();
                }

                wav.Position = body + size + (size & 1);
            }

            throw new InvalidDataException("VLC wrote no audio");
        }

        private static void TryDelete(string path)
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
