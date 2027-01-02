#if UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX
#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using YARG.Core.IO;
using YARG.Core.Logging;

namespace YARG.Audio.BASS
{
    /// <summary>
    ///     The part of libVLC that <see cref="VlcAudioConverter"/> needs, from whichever version is installed: 4 or 3.
    ///     Has its own libVLC instance, separate from the video player's, which needs libVLC 4 and only exists
    ///     once the gameplay scene has loaded.
    /// </summary>
    internal static class LibVlcNative
    {
        public enum PlayerState
        {
            NotStarted,
            Running,
            Finished,
            Failed,
        }

        public readonly struct SourceAudio
        {
            public readonly bool IsAac;
            public readonly TimeSpan? Length;

            public SourceAudio(bool isAac, TimeSpan? length)
            {
                IsAac = isAac;
                Length = length;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Track
        {
            public FourCC Codec;
            public FourCC OriginalCodec;
            public int    Id;
            public int    Type;
        }

        private static readonly FourCC AAC_CODEC = new('m', 'p', '4', 'a');

        private const int AUDIO_TRACK = 0;
        private const int VIDEO_TRACK = 1;
        private const int TEXT_TRACK  = 2;

        // The number in these names is the ABI version, so each one's signatures are known.
        private const string VLC4 = "libvlc.so.12";
        private const string VLC3 = "libvlc.so.5";

        // No audio output: PulseAudio's thread blocks the signals that Mono's GC suspends threads with.
        private static readonly string[] ARGS = { "--aout=adummy", "--no-video", "--quiet" };

        private static readonly object _lock = new();

        private static bool   _initialized;
        private static IntPtr _instance;
        private static bool   _isVlc4;

        /// <summary>Loads libVLC on the first call. Returns false if there is none to load.</summary>
        public static bool Initialize()
        {
            lock (_lock)
            {
                if (_initialized)
                {
                    return _instance != IntPtr.Zero;
                }

                _initialized = true;

                // Both versions' cores are named libvlccore.so.9, so one process can only hold one of them.
                // The video player needs version 4, so that has to win.
                _isVlc4 = TryLoad(Version4, out string version);
                if (!_isVlc4 && !TryLoad(Version3, out version))
                {
                    YargLogger.LogWarning("VLC was not found. Songs with AAC audio (.m4a) need it on Linux: " +
                        "install VLC, then restart YARG.");
                    return false;
                }

                _instance = CreateInstance();
                if (_instance == IntPtr.Zero)
                {
                    YargLogger.LogFormatWarning("VLC {0} failed to start", version);
                    return false;
                }

                YargLogger.LogFormatInfo("Converting AAC audio with VLC {0}", version);
                return true;
            }
        }

        private static bool TryLoad(Func<IntPtr> getVersion, out string version)
        {
            try
            {
                version = Marshal.PtrToStringAnsi(getVersion())!;
                return true;
            }
            catch (DllNotFoundException)
            {
                version = string.Empty;
                return false;
            }
        }

        private static IntPtr CreateInstance()
        {
            var args = Array.ConvertAll(ARGS, Marshal.StringToHGlobalAnsi);
            try
            {
                return _isVlc4 ? New4(args.Length, args) : New3(args.Length, args);
            }
            finally
            {
                Array.ForEach(args, Marshal.FreeHGlobal);
            }
        }

        /// <summary>Creates a player for a file. Returns zero on failure.</summary>
        public static IntPtr CreatePlayer(string path, string option)
        {
            var media = _isVlc4 ? MediaNewPath4(Utf8(path)) : MediaNewPath3(_instance, Utf8(path));
            if (media == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            if (_isVlc4)
            {
                MediaAddOption4(media, Utf8(option));
            }
            else
            {
                MediaAddOption3(media, Utf8(option));
            }

            // The player keeps its own reference to the media.
            var player = _isVlc4 ? PlayerNew4(_instance, media, IntPtr.Zero, IntPtr.Zero) : PlayerNew3(media);
            ReleaseMedia(media);
            return player;
        }

        private static void ReleaseMedia(IntPtr media)
        {
            if (_isVlc4)
            {
                MediaRelease4(media);
            }
            else
            {
                MediaRelease3(media);
            }
        }

        public static bool Play(IntPtr player) => (_isVlc4 ? PlayerPlay4(player) : PlayerPlay3(player)) == 0;

        public static PlayerState GetState(IntPtr player)
        {
            if (_isVlc4)
            {
                // A player that hasn't started is Stopped too; the caller tells the two apart.
                return PlayerGetState4(player) switch
                {
                    0 or 4 => PlayerState.NotStarted,
                    6      => PlayerState.Failed,
                    _      => PlayerState.Running,
                };
            }

            return PlayerGetState3(player) switch
            {
                0      => PlayerState.NotStarted,
                5 or 6 => PlayerState.Finished,
                7      => PlayerState.Failed,
                _      => PlayerState.Running,
            };
        }

        public static SourceAudio GetSourceAudio(IntPtr player)
        {
            var media = _isVlc4 ? PlayerGetMedia4(player) : PlayerGetMedia3(player);
            try
            {
                var tracks = _isVlc4 ? GetTracks4(media) : GetTracks3(media);
                return new SourceAudio(
                    isAac: HasAac(tracks),
                    length: tracks.Count == 1 ? GetLength(media) : null);
            }
            finally
            {
                ReleaseMedia(media);
            }
        }

        private static bool HasAac(List<Track> tracks)
        {
            foreach (var track in tracks)
            {
                if (track.Type == AUDIO_TRACK)
                {
                    return track.Codec == AAC_CODEC;
                }
            }

            return false;
        }

        private static TimeSpan? GetLength(IntPtr media)
        {
            long length = _isVlc4 ? MediaGetDuration4(media) : MediaGetDuration3(media);
            if (length <= 0)
            {
                return null;
            }

            long ticksPerUnit = _isVlc4 ? TimeSpan.TicksPerMillisecond / 1000 : TimeSpan.TicksPerMillisecond;
            return TimeSpan.FromTicks(length * ticksPerUnit);
        }

        private static List<Track> GetTracks4(IntPtr media)
        {
            var tracks = new List<Track>();
            foreach (int type in new[] { AUDIO_TRACK, VIDEO_TRACK, TEXT_TRACK })
            {
                var list = MediaGetTracklist4(media, type);
                if (list == IntPtr.Zero)
                {
                    continue;
                }

                ulong count = TracklistCount4(list).ToUInt64();
                for (ulong i = 0; i < count; i++)
                {
                    tracks.Add(Marshal.PtrToStructure<Track>(TracklistAt4(list, new UIntPtr(i))));
                }

                TracklistDelete4(list);
            }

            return tracks;
        }

        private static List<Track> GetTracks3(IntPtr media)
        {
            var tracks = new List<Track>();
            uint count = MediaTracksGet3(media, out var array);
            if (count == 0)
            {
                return tracks;
            }

            for (int i = 0; i < count; i++)
            {
                tracks.Add(Marshal.PtrToStructure<Track>(Marshal.ReadIntPtr(array, i * IntPtr.Size)));
            }

            MediaTracksRelease3(array, count);
            return tracks;
        }

        public static void ReleasePlayer(IntPtr player)
        {
            if (_isVlc4)
            {
                PlayerRelease4(player);
            }
            else
            {
                PlayerRelease3(player);
            }
        }

        private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + '\0');

        [DllImport(VLC4, EntryPoint = "libvlc_get_version")]
        private static extern IntPtr Version4();

        [DllImport(VLC4, EntryPoint = "libvlc_new")]
        private static extern IntPtr New4(int argc, IntPtr[] argv);

        [DllImport(VLC4, EntryPoint = "libvlc_media_new_path")]
        private static extern IntPtr MediaNewPath4(byte[] path);

        [DllImport(VLC4, EntryPoint = "libvlc_media_add_option")]
        private static extern void MediaAddOption4(IntPtr media, byte[] option);

        [DllImport(VLC4, EntryPoint = "libvlc_media_release")]
        private static extern void MediaRelease4(IntPtr media);

        [DllImport(VLC4, EntryPoint = "libvlc_media_get_duration")]
        private static extern long MediaGetDuration4(IntPtr media);

        [DllImport(VLC4, EntryPoint = "libvlc_media_get_tracklist")]
        private static extern IntPtr MediaGetTracklist4(IntPtr media, int type);

        [DllImport(VLC4, EntryPoint = "libvlc_media_tracklist_count")]
        private static extern UIntPtr TracklistCount4(IntPtr list);

        [DllImport(VLC4, EntryPoint = "libvlc_media_tracklist_at")]
        private static extern IntPtr TracklistAt4(IntPtr list, UIntPtr index);

        [DllImport(VLC4, EntryPoint = "libvlc_media_tracklist_delete")]
        private static extern void TracklistDelete4(IntPtr list);

        [DllImport(VLC4, EntryPoint = "libvlc_media_player_get_media")]
        private static extern IntPtr PlayerGetMedia4(IntPtr player);

        [DllImport(VLC4, EntryPoint = "libvlc_media_player_new_from_media")]
        private static extern IntPtr PlayerNew4(IntPtr instance, IntPtr media, IntPtr callbacks, IntPtr opaque);

        [DllImport(VLC4, EntryPoint = "libvlc_media_player_play")]
        private static extern int PlayerPlay4(IntPtr player);

        [DllImport(VLC4, EntryPoint = "libvlc_media_player_get_state")]
        private static extern int PlayerGetState4(IntPtr player);

        [DllImport(VLC4, EntryPoint = "libvlc_media_player_release")]
        private static extern void PlayerRelease4(IntPtr player);

        [DllImport(VLC3, EntryPoint = "libvlc_get_version")]
        private static extern IntPtr Version3();

        [DllImport(VLC3, EntryPoint = "libvlc_new")]
        private static extern IntPtr New3(int argc, IntPtr[] argv);

        [DllImport(VLC3, EntryPoint = "libvlc_media_new_path")]
        private static extern IntPtr MediaNewPath3(IntPtr instance, byte[] path);

        [DllImport(VLC3, EntryPoint = "libvlc_media_add_option")]
        private static extern void MediaAddOption3(IntPtr media, byte[] option);

        [DllImport(VLC3, EntryPoint = "libvlc_media_release")]
        private static extern void MediaRelease3(IntPtr media);

        [DllImport(VLC3, EntryPoint = "libvlc_media_get_duration")]
        private static extern long MediaGetDuration3(IntPtr media);

        [DllImport(VLC3, EntryPoint = "libvlc_media_tracks_get")]
        private static extern uint MediaTracksGet3(IntPtr media, out IntPtr tracks);

        [DllImport(VLC3, EntryPoint = "libvlc_media_tracks_release")]
        private static extern void MediaTracksRelease3(IntPtr tracks, uint count);

        [DllImport(VLC3, EntryPoint = "libvlc_media_player_get_media")]
        private static extern IntPtr PlayerGetMedia3(IntPtr player);

        [DllImport(VLC3, EntryPoint = "libvlc_media_player_new_from_media")]
        private static extern IntPtr PlayerNew3(IntPtr media);

        [DllImport(VLC3, EntryPoint = "libvlc_media_player_play")]
        private static extern int PlayerPlay3(IntPtr player);

        [DllImport(VLC3, EntryPoint = "libvlc_media_player_get_state")]
        private static extern int PlayerGetState3(IntPtr player);

        [DllImport(VLC3, EntryPoint = "libvlc_media_player_release")]
        private static extern void PlayerRelease3(IntPtr player);
    }
}
#endif
