using System;
using System.IO;
using System.Text;
using YARG.Core.Logging;

namespace YARG.Helpers
{
    internal static class AtomicProfileDataFile
    {
        internal enum Checkpoint
        {
            TempVerified,
            Published,
        }

        // The editor acceptance runner interrupts actual saves at these boundaries.
        internal static Action<string, Checkpoint> OnCheckpoint;

        public static bool TryWrite(string path, string json, Func<string, bool> verify, string backupPath = null,
            Func<string, bool> isExistingValid = null)
        {
            string tempPath = Path.Combine(Path.GetDirectoryName(path), Path.GetRandomFileName());
            try
            {
                using (var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(json);
                    file.Write(bytes, 0, bytes.Length);
                    file.Flush(flushToDisk: true);
                }

                if (!verify(tempPath))
                {
                    throw new InvalidDataException("The temporary data file failed verification.");
                }

                OnCheckpoint?.Invoke(path, Checkpoint.TempVerified);
                if (File.Exists(path))
                {
                    string backupToReplace = backupPath != null && isExistingValid(path) ? backupPath : null;
                    File.Replace(tempPath, path, backupToReplace);
                }
                else
                {
                    File.Move(tempPath, path);
                }
                OnCheckpoint?.Invoke(path, Checkpoint.Published);
                return true;
            }
            catch (Exception exception)
            {
                YargLogger.LogException(exception, $"Failed to save {Path.GetFileName(path)}.");
                return false;
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch (IOException exception)
                    {
                        YargLogger.LogException(exception, "Failed to clean up the temporary profile data file.");
                    }
                }
            }
        }
    }
}