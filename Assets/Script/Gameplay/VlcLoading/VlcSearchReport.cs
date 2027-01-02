#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>
    /// Collects where a search for libVLC looked and why it passed over what it found, so one bad entry is
    /// reported and skipped instead of ending the search.
    /// </summary>
    internal sealed class VlcSearchReport
    {
        private readonly List<string> _searched = new();
        private readonly List<string> _problems = new();

        public bool HasProblems => _problems.Count > 0;
        public string Searched => string.Join(", ", _searched);
        public string Problems => string.Concat(_problems.Select(problem => "\n  - " + problem));

        public void AddSearched(string path) => _searched.Add(path);

        public void AddProblem(string problem) => _problems.Add(problem);

        public bool TryRead<T>(string path, Func<string, T> read, out T result)
        {
            try
            {
                result = read(path);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AddProblem($"skipped {path}, which couldn't be read: {ex.Message}");
                result = default;
                return false;
            }
        }

        public IReadOnlyList<string> ListEntries(string path, Func<string, IEnumerable<string>> list) =>
            TryRead(path, p => list(p).ToList(), out var entries) ? entries : Array.Empty<string>();
    }
}
#endif
