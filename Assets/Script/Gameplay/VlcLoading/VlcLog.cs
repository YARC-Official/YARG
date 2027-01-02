#if UNITY_EDITOR || UNITY_STANDALONE
using UnityEngine;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>Logs for the libVLC search. It runs before YARG's own logger is set up.</summary>
    internal static class VlcLog
    {
        private const string PREFIX = "[VlcLibraryLoader] ";

        public static void Info(string message) => Debug.Log(PREFIX + message);

        public static void Warning(string message) => Debug.LogWarning(PREFIX + message);
    }
}
#endif
