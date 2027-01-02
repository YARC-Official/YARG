#if UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX
#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Text;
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
                _isVlc4 = TryCreate(New4, Version4);
                if (!_isVlc4 && !TryCreate(New3, Version3))
                {
                    YargLogger.LogWarning("VLC was not found. Songs with AAC audio (.m4a) need it on Linux: " +
                        "install VLC, then restart YARG.");
                    return false;
                }

                return true;
            }
        }

        private static bool TryCreate(Func<int, IntPtr[], IntPtr> create, Func<IntPtr> version)
        {
            var args = Array.ConvertAll(ARGS, Marshal.StringToHGlobalAnsi);
            try
            {
                string name = Marshal.PtrToStringAnsi(version());
                _instance = create(args.Length, args);
                if (_instance == IntPtr.Zero)
                {
                    YargLogger.LogFormatWarning("VLC {0} failed to start", name);
                    return false;
                }

                YargLogger.LogFormatInfo("Converting AAC audio with VLC {0}", name);
                return true;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                return false;
            }
            finally
            {
                Array.ForEach(args, Marshal.FreeHGlobal);
            }
        }

        /// <summary>Creates a player for a file. Returns zero on failure.</summary>
        public static IntPtr CreatePlayer(string path, params string[] options)
        {
            var media = _isVlc4 ? MediaNewPath4(Utf8(path)) : MediaNewPath3(_instance, Utf8(path));
            if (media == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            foreach (string option in options)
            {
                if (_isVlc4)
                {
                    MediaAddOption4(media, Utf8(option));
                }
                else
                {
                    MediaAddOption3(media, Utf8(option));
                }
            }

            // The player keeps its own reference to the media.
            if (_isVlc4)
            {
                var player = PlayerNew4(_instance, media, IntPtr.Zero, IntPtr.Zero);
                MediaRelease4(media);
                return player;
            }
            else
            {
                var player = PlayerNew3(media);
                MediaRelease3(media);
                return player;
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
