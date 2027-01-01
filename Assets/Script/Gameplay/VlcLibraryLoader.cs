#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using LibVLCSharp;
using UnityEngine;
using YARG.Gameplay.VlcLoading;
using YARG.Helpers;

/// <summary>
/// Finds a libVLC 4 (YARG ships none), loads it, and creates the process-wide <c>LibVLC</c> with
/// <c>VLC_PLUGIN_PATH</c> pointing at its plugins. Searched in order:
/// <list type="bullet">
/// <item>the drop-in folder, <c>&lt;PathHelper.PersistentDataPath&gt;/vlc/</c> (per build: <c>dev</c>,
/// <c>nightly</c>, <c>release</c>…), which overrides everything else: extracted folders first, then
/// archives the platform takes, newest first, each extracted once into <c>vlc/.cache/</c>. An archive
/// that can't be used is skipped for the next one. Symlinks and aliases/shortcuts to either work;</item>
/// <item>on Linux, a libVLC 4 already on the library search path;</item>
/// <item>the platform's standard VLC install locations.</item>
/// </list>
/// On macOS and Windows, a libVLC that fails to load is skipped for the next in that order.
/// <para>
/// Known limitation: the loaded folder is recorded in an environment variable, to survive the Editor's
/// domain reloads, and child processes inherit it. A player or Editor started by an Editor that has
/// loaded libVLC (Build And Run, for one) therefore assumes it's loaded there too, and plays videos with
/// Unity's player. Start it outside the Editor instead.
/// </para>
/// <para>
/// Each OS's half is an <see cref="IVlcPlatform"/>. Activation is what differs most: macOS and Windows
/// preload the libraries by absolute path; Linux re-executes the player with them on the library
/// search path.
/// </para>
/// </summary>
public static class VlcLibraryLoader
{
    // Native libraries outlive the Editor's domain reloads, so which folder this process loaded is
    // kept where it survives them too.
    private const string LOADED_DIR_ENV = "YARG_VLC_LOADED_DIR";

    private static string DropInRoot => Path.Combine(PathHelper.PersistentDataPath, "vlc");

    private static IVlcPlatform Platform => Application.platform switch
    {
        RuntimePlatform.OSXEditor or RuntimePlatform.OSXPlayer => new VlcMacPlatform(DropInRoot),
        RuntimePlatform.WindowsEditor or RuntimePlatform.WindowsPlayer => new VlcWindowsPlatform(DropInRoot),
        _ => new VlcLinuxPlatform(DropInRoot),
    };

    // Why Load didn't set up libVLC, and what to do about it.
    private static string _failure;

    // AfterAssembliesLoaded runs before BeforeSceneLoad, where vlc-unity's OnLoad first calls the plugin.
    // A [DllImport] whose library fails to load keeps failing for the rest of the process, so libvlc
    // must be loaded before that.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
    private static void Load()
    {
        try
        {
            // Its own hook runs later, at BeforeSplashScreen. Idempotent.
            PathHelper.Init();
            var platform = Platform;
            var probe = new VlcInstallProbe(platform);

            string libDir = Environment.GetEnvironmentVariable(LOADED_DIR_ENV);
            if (libDir != null)
            {
                VlcLog.Info(AlreadyLoadedMessage(libDir));
            }
            else
            {
                libDir = platform.ActiveLibDir(out string activeError);
                if (activeError != null)
                {
                    Fail(activeError);
                    return;
                }

                libDir ??= ActivateFirstUsable(platform, probe);
                if (libDir == null)
                {
                    return;
                }
            }
            Environment.SetEnvironmentVariable(LOADED_DIR_ENV, libDir);

            string pluginDir = probe.PluginDir(libDir);
            if (pluginDir == null)
            {
                // Loaded some other way (the user's own library path) from a folder without plugins
                // beside it: leave LibVLC to vlc-unity and libVLC's defaults.
                VlcLog.Info($"Using libVLC from {libDir}; no plugins folder beside it, so VLC_PLUGIN_PATH is left alone.");
                return;
            }

            CreateLibVlc(pluginDir, platform.ExtraLibVlcArgs);
            VlcLog.Info($"Using libVLC from {libDir}, plugins from {pluginDir}");
        }
        catch (EntryPointNotFoundException ex)
        {
            Fail("this libVLC's API doesn't match this YARG build's LibVLCSharp.dll " +
                $"({ex.Message}). Use a libVLC 4 nightly from closer to this build's date.");
        }
        catch (Exception ex)
        {
            Fail($"setting up libVLC threw: {ex}");
        }
    }

    // libVLC reads VLC_PLUGIN_PATH once, when LibVLC is created, so vlc-unity's own creation
    // (VLCMediaPlayer.CreateLibVLC) can't be used: on macOS and Windows its Core.Initialize overwrites
    // VLC_PLUGIN_PATH with folders inside the game immediately before, and libVLC's default plugin
    // folder there is relative to the host app, not libvlccore. Without the right plugins libVLC
    // can't even open a file. VLCMediaPlayer.Awake keeps an existing LibVLC.
    // With the Editor's domain reload on, each Play session creates another; the previous one is
    // unreachable but never disposed, as with vlc-unity's own.
    private static void CreateLibVlc(string pluginDir, IEnumerable<string> platformArgs)
    {
        // Survives into the next Play session when the Editor's domain reload is disabled.
        if (VLCMediaPlayer.LibVLC != null)
        {
            return;
        }

        Core.Initialize(Application.dataPath);
        Environment.SetEnvironmentVariable("VLC_PLUGIN_PATH", pluginDir);

        // The Gameplay scene's VLCMediaPlayer has no Configuration or libVLCArguments to carry over.
        // Videos play with :no-audio, but libVLC still creates an audio output per player. On Linux
        // that is pulse, whose mainloop thread blocks all signals; if it ever calls into managed code
        // (a libVLC log callback), Mono registers it and the next GC waits forever for it to suspend.
        var args = new[] { "--aout=adummy" }.Concat(platformArgs).ToArray();
        var libVlc = new LibVLC(enableDebugLogs: false, args);
        // As CreateLibVLC does: libVLC's log records would otherwise each carry a managed stack trace.
        Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);

        // LibVLC's setter is private and HookLibVLC internal (another assembly); link.xml keeps both.
        // VLCUnityLogger hooks VLCMediaPlayer.LibVLC only at SubsystemRegistration, before this runs.
        typeof(VLCMediaPlayer).GetProperty(nameof(VLCMediaPlayer.LibVLC), BindingFlags.Public | BindingFlags.Static)!
            .GetSetMethod(nonPublic: true)!
            .Invoke(null, new object[] { libVlc });
        typeof(VLCUnityLogger).GetMethod("HookLibVLC", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { libVlc });
    }

    private static string AlreadyLoadedMessage(string libDir) =>
#if UNITY_EDITOR
        $"Not loading libVLC: {LOADED_DIR_ENV} says this Editor already loaded it from {libDir}. Restart the " +
        "Editor to use another. If another Unity Editor started this one, the variable was inherited and libVLC may " +
        "not be loaded here; videos then use Unity's player. To use VLC, start this Editor on its own.";
#else
        $"Not loading libVLC: this YARG inherited {LOADED_DIR_ENV}={libDir} from the program that started it, " +
        "most likely a Unity Editor that had loaded libVLC (Build And Run does this). libVLC may not be loaded " +
        "here; videos then use Unity's player. To use VLC, start YARG outside the Editor.";
#endif

    private static string ActivateFirstUsable(IVlcPlatform platform, VlcInstallProbe probe)
    {
        var report = new VlcSearchReport();
        bool activationFailed = false;
        foreach (string libDir in new VlcInstallFinder(platform, probe, DropInRoot).UsableLibDirs(report))
        {
            if (report.HasProblems)
            {
                VlcLog.Info($"Trying libVLC from {libDir} after:{report.Problems}");
            }
            if (platform.Activate(libDir, out string error))
            {
                return libDir;
            }

            report.AddProblem(error);
            activationFailed = true;
            if (!platform.CanRetryActivation)
            {
                break;
            }
        }

        string reason = activationFailed
            ? "no libVLC 4 could be loaded."
            : $"no libVLC 4 found. Searched {report.Searched}.";
        Fail(reason + report.Problems, needsInstall: !activationFailed);
        return null;
    }

    /// <summary>
    /// Why VLC isn't playing videos, and what to do about it on this OS: where to put a libVLC 4 and
    /// where to download one. For when Unity's own player then can't play a video either.
    /// </summary>
    public static string MissingVlcHint()
    {
        string loaded = Environment.GetEnvironmentVariable(LOADED_DIR_ENV);
        if (VLCMediaPlayer.LibVLC != null && loaded != null)
        {
            return $"VLC (libVLC from {loaded}) couldn't open it either; see the 'VLC failed to open the video' " +
                "line above. If that names a missing function, this libVLC is from another API era than " +
                $"YARG: get a build from closer to this YARG build's date from {Platform.NightlyUrl}";
        }
        return _failure == null
            ? $"VLC isn't loaded. {InstallAdvice}"
            : $"VLC isn't loaded: {_failure}";
    }

    private static string InstallAdvice => $"To use VLC, {Platform.InstallInstructions} Then restart YARG.";

    private static void Fail(string reason, bool needsInstall = false)
    {
        _failure = needsInstall ? $"{reason}\n{InstallAdvice}" : reason;
        VlcLog.Warning($"Using Unity's video player: {_failure}");
    }
}
#endif
