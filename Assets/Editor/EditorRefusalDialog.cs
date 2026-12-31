using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace YARG.Editor
{
    /// <summary>
    /// Shows a modal "this was refused" dialog for the authoring tools.
    /// <para>
    /// Modal dialogs must never be opened from inside a GUI or Scene-view callback, so the message is queued and shown
    /// from the next editor update. Refusals queued in the same frame are coalesced into one dialog: an author who drags
    /// the wrong asset should get exactly one interruption, not one per callback.
    /// </para>
    /// </summary>
    internal static class EditorRefusalDialog
    {
        private const string FALLBACK_TITLE = "Nothing Changed";

        private struct Refusal
        {
            public string Title;
            public string Message;
        }

        private static readonly List<Refusal> Pending = new List<Refusal>();
        private static bool _scheduled;

        /// <summary>
        /// Queues a refusal dialog, and by default also logs the message so the console keeps the record of what happened
        /// and which object was refused. Never expect it to appear immediately: modal dialogs cannot be opened from GUI
        /// or Scene-view callbacks, so it is shown on the next editor update.
        /// </summary>
        /// <param name="logToConsole">
        /// Pass false when the caller already logged the message (e.g. the anchor window's <c>Refuse</c>, which also
        /// writes it to the window log), so the console does not show it twice.
        /// </param>
        public static void Show(string title, string message, bool logToConsole = true)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            if (logToConsole)
            {
                Debug.LogWarning(message);
            }

            Pending.Add(new Refusal
            {
                Title = string.IsNullOrEmpty(title) ? FALLBACK_TITLE : title,
                Message = message
            });

            if (_scheduled)
            {
                return;
            }

            _scheduled = true;
            EditorApplication.delayCall += DrainPending;
        }

        private static void DrainPending()
        {
            _scheduled = false;

            if (Pending.Count == 0)
            {
                return;
            }

            string title = Pending.Count == 1 ? Pending[0].Title : FALLBACK_TITLE;

            var bodies = new string[Pending.Count];
            for (int i = 0; i < Pending.Count; i++)
            {
                bodies[i] = Pending[i].Message;
            }

            Pending.Clear();
            EditorUtility.DisplayDialog(title, string.Join("\n\n", bodies), "OK");
        }
    }
}
