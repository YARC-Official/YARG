#if UNITY_EDITOR || UNITY_STANDALONE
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
/// The per-OS files supply the platform's half. Activation is what differs most: macOS and Windows
/// preload the libraries by absolute path; Linux re-executes the player with them on the library
/// search path.
/// </para>
/// </summary>
public static partial class VlcLibraryLoader
{
    private const string LOG_PREFIX = "[VlcLibraryLoader] ";

    // Native libraries outlive the Editor's domain reloads, so which folder this process loaded is
    // kept where it survives them too.
    private const string LOADED_DIR_ENV = "YARG_VLC_LOADED_DIR";

    private const string COMPLETE_MARKER = ".complete";
    private const string FAILED_SUFFIX = ".failed";
    private const string TEMP_SUFFIX = ".tmp";

    private enum ExtractionResult
    {
        Extracted,
        BadArchive,
        CouldNotExtract,
    }

    private enum LibVlcVersion
    {
        None,
        TooOld,
        Usable,
    }

    private static string DropInRoot => Path.Combine(PathHelper.PersistentDataPath, "vlc");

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

            string libDir = Environment.GetEnvironmentVariable(LOADED_DIR_ENV);
            if (libDir != null)
            {
                Log(AlreadyLoadedMessage(libDir));
            }
            else
            {
                libDir = ActiveLibDir(out string activeError);
                if (activeError != null)
                {
                    Fail(activeError);
                    return;
                }

                libDir ??= ActivateFirstUsable();
                if (libDir == null)
                {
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

    private static string ActivateFirstUsable()
    {
        var problems = new List<string>();
        var searched = new List<string>();
        bool activationFailed = false;
        foreach (string libDir in UsableLibDirs(problems, searched))
        {
            if (problems.Count > 0)
            {
                Log($"Trying libVLC from {libDir} after:{Bulleted(problems)}");
            }
            if (Activate(libDir, out string error))
            {
                return libDir;
            }

            problems.Add(error);
            activationFailed = true;
            if (!CanRetryActivation)
            {
                break;
            }
        }

        string reason = activationFailed
            ? "no libVLC 4 could be loaded."
            : $"no libVLC 4 found. Searched {string.Join(", ", searched)}.";
        Fail(reason + Bulleted(problems), needsInstall: !activationFailed);
        return null;
    }

    private static string Bulleted(IEnumerable<string> lines) => string.Concat(lines.Select(line => "\n  - " + line));

    // The drop-in folder's extracted folders win over its archives, so a user can override one; an
    // archive is only extracted when no folder before it was usable.
    private static IEnumerable<string> UsableLibDirs(List<string> problems, List<string> searched)
    {
        searched.Add(DropInRoot);
        if (TryResolveEntry(DropInRoot, problems, out string root) && root != null && Directory.Exists(root))
        {
            var entries = DropInEntries(root, problems).ToList();
            var extracted = ExtractedArchives(root, entries.Where(IsArchive), problems);
            foreach (string libDir in LibDirsUnder(entries.Where(Directory.Exists).Concat(extracted), problems))
            {
                yield return libDir;
            }
        }

        string loaded = LoadedLibDir();
        if (loaded != null)
        {
            yield return loaded;
        }

        var standard = StandardRoots().ToList();
        searched.AddRange(standard);
        var resolved = standard
            .Select(path => TryResolveEntry(path, problems, out string target) ? target : null)
            .Where(target => target != null);
        foreach (string libDir in LibDirsUnder(resolved, problems))
        {
            yield return libDir;
        }
    }

    // Resolved (symlink, alias or shortcut targets), skipping hidden entries such as .cache.
    private static IEnumerable<string> DropInEntries(string root, List<string> problems)
    {
        foreach (string entry in ListOrReport(root, Directory.EnumerateFileSystemEntries, problems)
            .Where(e => !Path.GetFileName(e).StartsWith(".", StringComparison.Ordinal))
            .OrderBy(e => e, StringComparer.Ordinal))
        {
            if (!TryResolveEntry(entry, problems, out string resolved))
            {
                continue;
            }
            if (resolved == null)
            {
                problems.Add($"{entry} is a link or alias whose target doesn't exist.");
                continue;
            }
            yield return resolved;
        }
    }

    private static bool TryResolveEntry(string path, List<string> problems, out string resolved)
    {
        try
        {
            resolved = ResolveEntry(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReportUnreadable(path, ex, problems);
            resolved = null;
            return false;
        }
    }

    private static List<string> ListOrReport(string path, Func<string, IEnumerable<string>> list, List<string> problems)
    {
        try
        {
            return list(path).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReportUnreadable(path, ex, problems);
            return new List<string>();
        }
    }

    private static void ReportUnreadable(string path, Exception ex, List<string> problems) =>
        problems.Add($"skipped {path}, which couldn't be read: {ex.Message}");

    private static bool IsArchive(string path) =>
        File.Exists(path) &&
        Path.GetExtension(path).Equals(ArchiveExtension, StringComparison.OrdinalIgnoreCase);

    // The library folders under these roots holding a libVLC 4 with plugins.
    private static IEnumerable<string> LibDirsUnder(IEnumerable<string> roots, List<string> problems)
    {
        foreach (string candidate in roots.SelectMany(root => ListOrReport(root, LibDirCandidates, problems)))
        {
            var version = ProbeLibDir(candidate);
            if (version == LibVlcVersion.TooOld)
            {
                problems.Add($"skipped VLC 3 in {candidate}; YARG needs libVLC 4.");
            }
            if (version != LibVlcVersion.Usable)
            {
                continue;
            }
            if (!PluginDirCandidates(candidate).Any(Directory.Exists))
            {
                problems.Add($"libVLC 4 in {candidate} has no plugins folder beside it.");
                continue;
            }
            yield return candidate;
        }
    }

    // Extracts each archive once, newest first and only as the caller asks for it, into
    // root/.cache/<extension>/<archive name>-<stamp>/, and returns those folders. Extractions whose
    // archive is gone come last, and only while there's an archive: removing them all stops their use.
    private static IEnumerable<string> ExtractedArchives(string root, IEnumerable<string> archives, List<string> problems)
    {
        if (ArchiveExtension == null)
        {
            yield break;
        }

        string cacheRoot = Path.Combine(root, ".cache", ArchiveExtension.TrimStart('.'));
        var tried = new HashSet<string>();
        foreach (string archive in archives.OrderByDescending(File.GetLastWriteTimeUtc))
        {
            string cache = Path.Combine(cacheRoot, CacheName(archive));
            tried.Add(cache);
            if (IsComplete(cache) || TryExtract(archive, cache, tried, problems))
            {
                yield return cache;
            }
        }

        if (tried.Count == 0 || !Directory.Exists(cacheRoot))
        {
            yield break;
        }
        foreach (string cache in ListOrReport(cacheRoot, Directory.EnumerateDirectories, problems)
            .Where(dir => !tried.Contains(dir) && !dir.EndsWith(TEMP_SUFFIX, StringComparison.Ordinal) && IsComplete(dir))
            .OrderByDescending(dir => File.GetLastWriteTimeUtc(Path.Combine(dir, COMPLETE_MARKER))))
        {
            yield return cache;
        }
    }

    private static bool IsComplete(string cache) => File.Exists(Path.Combine(cache, COMPLETE_MARKER));

    private static string CacheName(string archive)
    {
        var info = new FileInfo(archive);
        int stamp = (info.Length ^ info.LastWriteTimeUtc.Ticks).GetHashCode();
        return $"{Path.GetFileNameWithoutExtension(archive)}-{stamp:x8}";
    }

    private static bool TryExtract(string archive, string cache, ICollection<string> tried, List<string> problems)
    {
        try
        {
            return Extract(archive, cache, tried, problems);
        }
        catch (Exception ex)
        {
            problems.Add($"extracting {archive} failed: {ex.Message}");
            return false;
        }
    }

    private static bool Extract(string archive, string cache, ICollection<string> tried, List<string> problems)
    {
        string failedMarker = cache + FAILED_SUFFIX;
        if (File.Exists(failedMarker))
        {
            problems.Add($"skipped {archive}, which failed before: {File.ReadAllText(failedMarker)} " +
                $"Replace it, or delete {failedMarker} to try it again.");
            return false;
        }

        string cacheRoot = Path.GetDirectoryName(cache);
        string tmp = cache + TEMP_SUFFIX;
        RemoveTree(tmp);
        Directory.CreateDirectory(cacheRoot);

        Log($"Extracting {archive}; this happens once per archive and can take a minute.");
        var timer = Stopwatch.StartNew();
        var result = ExtractArchive(archive, tmp, out string error);
        if (result == ExtractionResult.Extracted && !LibDirsUnder(new[] { tmp }, new List<string>()).Any())
        {
            result = ExtractionResult.BadArchive;
            error = "it holds no libVLC 4 with plugins.";
        }
        if (result != ExtractionResult.Extracted)
        {
            problems.Add($"extracting {archive} failed: {error}");
            RemoveTree(tmp);
            if (result == ExtractionResult.BadArchive)
            {
                File.WriteAllText(failedMarker, error);
            }
            return false;
        }

        RemoveTree(cache);
        File.WriteAllText(Path.Combine(tmp, COMPLETE_MARKER), archive);
        Directory.Move(tmp, cache);
        Log($"Extracted {archive} in {timer.Elapsed.TotalSeconds:F1}s.");
        RemoveOldExtractions(cacheRoot, tried);
        return true;
    }

    // Older extractions are removed once the new one has extracted, so a broken new archive leaves
    // the working old one in place. Those already tried are newer, and stay, as does one another YARG
    // has loaded on Windows: its libvlc.dll can't be deleted, so RemoveTree tries that before anything else.
    private static void RemoveOldExtractions(string cacheRoot, ICollection<string> keep)
    {
        foreach (string old in Directory.GetDirectories(cacheRoot).Where(dir => !keep.Contains(dir)))
        {
            try
            {
                RemoveTree(old);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log($"Couldn't remove the old extraction {old}, which may be in use: {ex.Message}");
            }
        }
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
        return _failure == null
            ? $"VLC isn't loaded. {InstallAdvice}"
            : $"VLC isn't loaded: {_failure}";
    }

    private static string InstallAdvice => $"To use VLC, {InstallInstructions} Then restart YARG.";

    private static void Log(string message) => Debug.Log(LOG_PREFIX + message);

    private static void Fail(string reason, bool needsInstall = false)
    {
        _failure = needsInstall ? $"{reason}\n{InstallAdvice}" : reason;
        Debug.LogWarning($"{LOG_PREFIX}Using Unity's video player: {_failure}");
    }
}
#endif
