using UnityEditor;
using UnityEngine;

namespace YARG.Editor
{
    /// <summary>
    /// The shell every content package export window shares: a prefab picker, the metadata fields that go into the
    /// package, those values remembered per prefab, and the export button. A subclass supplies only what its format
    /// adds.
    /// </summary>
    public abstract class ContentExportWindow : EditorWindow
    {
        private GameObject _candidate;
        private GameObject _root;
        private string     _prefabGuid;

        private string _error;
        private string _name        = string.Empty;
        private string _author      = string.Empty;
        private string _description = string.Empty;

        protected GameObject Root => _root;

        protected string ContentName        => _name;
        protected string ContentAuthor      => _author;
        protected string ContentDescription => _description;

        /// <summary>Window title, and the prefix of every error the window logs.</summary>
        protected abstract string Title { get; }

        /// <summary>Heading above the help box.</summary>
        protected abstract string Kind { get; }

        protected abstract string HelpText { get; }

        /// <summary>Label of the prefab picker.</summary>
        protected virtual string CandidateLabel => "Prefab";

        /// <summary>Prefix of this window's <see cref="EditorPrefs"/> keys. Distinct per format.</summary>
        protected abstract string PrefPrefix { get; }

        /// <summary>Extension without the dot.</summary>
        protected abstract string Extension { get; }

        protected abstract string DefaultFileName { get; }

        protected abstract bool TryResolve(GameObject candidate, out GameObject root, out string error);

        protected abstract void Write(string path);

        /// <summary>
        /// Read-only facts about the resolved root, shown above the metadata fields.
        /// </summary>
        protected virtual void DrawDetails()
        {
        }

        /// <summary>
        /// Format-specific options, drawn just above the export button.
        /// </summary>
        protected virtual void DrawFormatOptions()
        {
        }

        /// <summary>
        /// Opens the window for a saved prefab asset. Called from a component context menu, which cannot reference this
        /// editor assembly directly.
        /// </summary>
        protected void ShowForPrefab(string prefabAssetPath)
        {
            var prefab = string.IsNullOrEmpty(prefabAssetPath)
                ? null
                : AssetDatabase.LoadAssetAtPath<GameObject>(prefabAssetPath);

            if (prefab == null)
            {
                Debug.LogError(Title + ": no prefab asset at '" + prefabAssetPath + "'.");
                return;
            }

            minSize = new Vector2(420f, 280f);
            SetTarget(prefab);
            Show();
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField(Kind, EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(HelpText, MessageType.Info);

            EditorGUI.BeginChangeCheck();
            var candidate = (GameObject) EditorGUILayout.ObjectField(CandidateLabel, _candidate, typeof(GameObject),
                false);
            if (EditorGUI.EndChangeCheck())
            {
                SetTarget(candidate);
            }

            if (!string.IsNullOrEmpty(_error))
            {
                EditorGUILayout.HelpBox(_error, MessageType.Error);
            }

            if (_root == null)
            {
                return;
            }

            DrawDetails();

            _name = EditorGUILayout.TextField("Name", _name);
            _author = EditorGUILayout.TextField("Author", _author);
            EditorGUILayout.LabelField("Description");
            _description = EditorGUILayout.TextArea(_description, GUILayout.MinHeight(60f));

            DrawFormatOptions();

            EditorGUILayout.Space();
            if (GUILayout.Button("Export..."))
            {
                Export();
            }
        }

        private void SetTarget(GameObject candidate)
        {
            _candidate = candidate;
            _root = null;
            _prefabGuid = null;
            _error = null;

            if (candidate == null)
            {
                return;
            }

            if (!TryResolve(candidate, out _root, out _error))
            {
                _root = null;
                _candidate = null;
                return;
            }

            var assetPath = AssetDatabase.GetAssetPath(_root);
            _prefabGuid = string.IsNullOrEmpty(assetPath) ? null : AssetDatabase.AssetPathToGUID(assetPath);

            if (_prefabGuid == null)
            {
                _name = _root.name;
                _author = string.Empty;
                _description = string.Empty;
                return;
            }

            _name = EditorPrefs.GetString(PrefKey("name"), _root.name);
            _author = EditorPrefs.GetString(PrefKey("author"), string.Empty);
            _description = EditorPrefs.GetString(PrefKey("description"), string.Empty);
        }

        private void Export()
        {
            var path = EditorUtility.SaveFilePanel(Title, string.Empty, DefaultFileName, Extension);
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            SavePrefs();
            Write(path);
        }

        private string PrefKey(string suffix)
        {
            return PrefPrefix + _prefabGuid + "_" + suffix;
        }

        private void SavePrefs()
        {
            if (_prefabGuid == null)
            {
                return;
            }

            EditorPrefs.SetString(PrefKey("name"), _name ?? string.Empty);
            EditorPrefs.SetString(PrefKey("author"), _author ?? string.Empty);
            EditorPrefs.SetString(PrefKey("description"), _description ?? string.Empty);
        }
    }
}
