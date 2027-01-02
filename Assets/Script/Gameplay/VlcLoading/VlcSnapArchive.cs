#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>
    /// VideoLAN's Linux nightly .snap, a squashfs image. Only its usr/lib is extracted (about 630 MB).
    /// </summary>
    internal sealed class VlcSnapArchive : IVlcArchiveFormat
    {
        private static readonly string[] DESTINATION_ERRORS =
            { "No space left on device", "Disk quota exceeded", "Permission denied", "Read-only file system" };

        private readonly string _dropInRoot;

        public VlcSnapArchive(string dropInRoot)
        {
            _dropInRoot = dropInRoot;
        }

        public string Extension => ".snap";

        public ExtractionResult Extract(string archive, string dest, out string error)
        {
            string unsquashfs = FindTool("unsquashfs");
            if (unsquashfs == null)
            {
                error = "extracting it needs unsquashfs (the squashfs-tools package), which isn't installed. " +
                    "Install it, or extract the snap yourself with " +
                    $"`unsquashfs -d \"{Path.Combine(_dropInRoot, Path.GetFileNameWithoutExtension(archive))}\" \"{archive}\" usr/lib`.";
                return ExtractionResult.CouldNotExtract;
            }
            if (Run(unsquashfs, $"-q -f -d \"{dest}\" \"{archive}\" usr/lib", out error))
            {
                return ExtractionResult.Extracted;
            }
            return DESTINATION_ERRORS.Any(error.Contains) ? ExtractionResult.CouldNotExtract : ExtractionResult.BadArchive;
        }

        // rm never follows symlinks; the snap's tree is full of them.
        public void RemoveTree(string path)
        {
            if (Directory.Exists(path) || File.Exists(path))
            {
                Run("/bin/rm", $"-rf -- \"{path}\"", out _);
            }
        }

        private static string FindTool(string name) =>
            (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(':')
                .Concat(new[] { "/usr/bin", "/usr/sbin", "/sbin", "/bin" })
                .Where(dir => dir.Length > 0)
                .Select(dir => Path.Combine(dir, name))
                .FirstOrDefault(File.Exists);

        private static bool Run(string program, string arguments, out string output)
        {
            var startInfo = new ProcessStartInfo(program, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            startInfo.EnvironmentVariables["LC_ALL"] = "C";
            using var process = Process.Start(startInfo);
            // Read both streams to the end, or a full pipe blocks the child.
            var stderr = process.StandardError.ReadToEndAsync();
            string stdout = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            output = (stdout + stderr.Result).Trim();
            return process.ExitCode == 0;
        }
    }
}
#endif
