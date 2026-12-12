#if UNITY_EDITOR_LINUX || UNITY_EDITOR_OSX || UNITY_EDITOR_WIN || (!UNITY_EDITOR && (UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_STANDALONE_WIN))
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using LibVLCSharp;
using UnityEngine;
using YARG.Helpers;
using Debug = UnityEngine.Debug;

/// <summary>
/// Finds a libVLC 4 (YARG ships none), loads it, and creates the process-wide <c>LibVLC</c> with
/// <c>VLC_PLUGIN_PATH</c> pointing at its plugins. Searched in order:
/// <list type="bullet">
/// <item>the drop-in folder, <c>&lt;PathHelper.PersistentDataPath&gt;/vlc/</c> (per build: <c>dev</c>,
/// <c>nightly</c>, <c>release</c>…): extracted folders first, then the newest archive the platform
/// takes, extracted once into <c>vlc/.cache/</c>. Symlinks and aliases/shortcuts to either work;</item>
/// <item>the platform's standard VLC install locations.</item>
/// </list>
/// <para>
/// The per-OS files supply the platform's half: <see cref="StandardRoots"/>, <see cref="LibDirCandidates"/>,
/// <see cref="PluginDirCandidates"/>, <see cref="IsLibVlc4Dir"/>, <see cref="ArchiveExtension"/>,
/// <see cref="ExtractArchive"/>, <see cref="RemoveTree"/>, <see cref="ResolveEntry"/>,
/// <see cref="AlreadyActive"/>, <see cref="Activate"/>, <see cref="ExtraLibVlcArgs"/> and
/// <see cref="NightlyUrl"/> and <see cref="InstallInstructions"/>. Activation is what differs: macOS and Windows preload the libraries by
/// absolute path; Linux re-executes the player with them on the library search path.
/// </para>
/// </summary>
public static partial class VlcLibraryLoader
{
    private const string LOG_PREFIX = "[VlcLibraryLoader] ";

    // Native libraries outlive the Editor's domain reloads, so which folder this process loaded is
    // kept where it survives them too.
    private const string LOADED_DIR_ENV = "YARG_VLC_LOADED_DIR";

    private static string DropInRoot => Path.Combine(PathHelper.PersistentDataPath, "vlc");

    // Why Load didn't set up libVLC, and whether installing one is the fix (rather than the reason's own).
    private static string _failure;
    private static bool _failureNeedsInstall;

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

            string libDir = Environment.GetEnvironmentVariable(LOADED_DIR_ENV);
            if (libDir != null)
            {
                Log($"libVLC from {libDir} is already loaded in this process; restart the Editor to use another.");
            }
            else if (!AlreadyActive(out libDir, out string activeError))
            {
                if (activeError != null)
                {
                    Fail(activeError);
                    return;
                }

                var problems = new List<string>();
                libDir = FindLibDir(problems, out var searched);
                if (libDir == null)
                {
                    Fail($"no libVLC 4 found. Searched {string.Join(", ", searched)}." +
                        string.Concat(problems.Select(p => "\n  - " + p)), needsInstall: true);
                    return;
                }

                if (!Activate(libDir, out string error))
                {
                    Fail(error);
                    return;
                }
            }
            Environment.SetEnvironmentVariable(LOADED_DIR_ENV, libDir);

            string pluginDir = PluginDirCandidates(libDir).FirstOrDefault(Directory.Exists);
            if (pluginDir == null)
            {
                // Loaded some other way (the user's own library path) from a folder without plugins
                // beside it: leave LibVLC to vlc-unity and libVLC's defaults.
                Log($"Using libVLC from {libDir}; no plugins folder beside it, so VLC_PLUGIN_PATH is left alone.");
                return;
            }

            CreateLibVlc(pluginDir);
            Log($"Using libVLC from {libDir}, plugins from {pluginDir}");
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
    private static void CreateLibVlc(string pluginDir)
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
        var args = new[] { "--aout=adummy" }.Concat(ExtraLibVlcArgs()).ToArray();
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

    // The drop-in folder's extracted folders win over its archive, so a user can override one; an
    // archive is only extracted when no folder matched.
    private static string FindLibDir(List<string> problems, out List<string> searched)
    {
        searched = new List<string> { DropInRoot };
        string root = ResolveEntry(DropInRoot);
        if (root != null && Directory.Exists(root))
        {
            var entries = DropInEntries(root, problems).ToList();
            string found = FirstLibDir(entries.Where(Directory.Exists), problems);
            if (found != null)
            {
                return found;
            }

            string extracted = ExtractNewestArchiveOnce(root, entries.Where(IsArchive), problems);
            if (extracted != null && (found = FirstLibDir(new[] { extracted }, problems)) != null)
            {
                return found;
            }
        }

        var standard = StandardRoots().ToList();
        searched.AddRange(standard);
        return FirstLibDir(standard.Select(ResolveEntry).Where(r => r != null), problems);
    }

    // Resolved (symlink, alias or shortcut targets), skipping hidden entries such as .cache.
    private static IEnumerable<string> DropInEntries(string root, List<string> problems)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(root)
            .Where(e => !Path.GetFileName(e).StartsWith(".", StringComparison.Ordinal))
            .OrderBy(e => e, StringComparer.Ordinal))
        {
            string resolved = ResolveEntry(entry);
            if (resolved == null)
            {
                problems.Add($"{entry} is a link or alias whose target doesn't exist.");
                continue;
            }
            yield return resolved;
        }
    }

    private static bool IsArchive(string path) =>
        ArchiveExtension != null && File.Exists(path) &&
        Path.GetExtension(path).Equals(ArchiveExtension, StringComparison.OrdinalIgnoreCase);

    // The first library folder under these roots holding a libVLC 4 with plugins.
    private static string FirstLibDir(IEnumerable<string> roots, List<string> problems)
    {
        foreach (string candidate in roots.SelectMany(LibDirCandidates))
        {
            if (!IsLibVlc4Dir(candidate, out string skip))
            {
                if (skip != null)
                {
                    problems.Add(skip);
                }
                continue;
            }
            if (!PluginDirCandidates(candidate).Any(Directory.Exists))
            {
                problems.Add($"libVLC 4 in {candidate} has no plugins folder beside it.");
                continue;
            }
            return candidate;
        }
        return null;
    }

    // Extracts the newest archive once, into root/.cache/<extension>/<archive name>/, and returns that
    // folder. Only one is kept; older ones (and an interrupted <name>.tmp) are removed once the new
    // one has extracted, so a broken new archive leaves the working old one in place.
    private static string ExtractNewestArchiveOnce(string root, IEnumerable<string> archives, List<string> problems)
    {
        string archive = archives.OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        if (archive == null)
        {
            return null;
        }

        string cacheRoot = Path.Combine(root, ".cache", ArchiveExtension.TrimStart('.'));
        string cache = Path.Combine(cacheRoot, Path.GetFileNameWithoutExtension(archive));
        if (File.Exists(Path.Combine(cache, ".complete")))
        {
            return cache;
        }

        string tmp = cache + ".tmp";
        try
        {
            RemoveTree(tmp);
            Directory.CreateDirectory(cacheRoot);
        }
        catch (Exception ex)
        {
            problems.Add($"couldn't create {cacheRoot} to extract {archive} into: {ex.Message}");
            return null;
        }

        Log($"Extracting {archive}; this happens once per archive and can take a minute.");
        var timer = Stopwatch.StartNew();
        if (!ExtractArchive(archive, tmp, out string error))
        {
            problems.Add($"extracting {archive} failed: {error}");
            RemoveTree(tmp);
            return null;
        }
        if (!LibDirCandidates(tmp).Any(dir => IsLibVlc4Dir(dir, out _)))
        {
            problems.Add($"{archive} holds no libVLC 4.");
            RemoveTree(tmp);
            return null;
        }

        foreach (string old in Directory.EnumerateDirectories(cacheRoot).Where(d => d != tmp))
        {
            RemoveTree(old);
        }
        Directory.Move(tmp, cache);
        File.WriteAllText(Path.Combine(cache, ".complete"), archive);
        Log($"Extracted {archive} in {timer.Elapsed.TotalSeconds:F1}s.");
        return cache;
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
                $"YARG: get a build from closer to this YARG build's date from {NightlyUrl}";
        }
        if (_failure == null)
        {
            return $"VLC isn't loaded. To play it, {InstallInstructions(DropInRoot)} Then restart YARG.";
        }
        return _failureNeedsInstall
            ? $"VLC isn't loaded: {_failure}\nTo play it, {InstallInstructions(DropInRoot)} Then restart YARG."
            : $"VLC isn't loaded: {_failure}";
    }

    private static void Log(string message) => Debug.Log(LOG_PREFIX + message);

    private static void Fail(string reason, bool needsInstall = false)
    {
        _failure = reason;
        _failureNeedsInstall = needsInstall;
        Debug.LogWarning($"{LOG_PREFIX}Using Unity's video player: {reason}" +
            (needsInstall ? $"\nTo use VLC, {InstallInstructions(DropInRoot)}" : ""));
    }
}
#endif
