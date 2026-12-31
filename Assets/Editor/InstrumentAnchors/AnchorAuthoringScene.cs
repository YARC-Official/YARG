using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace YARG.Editor.InstrumentAnchors
{
    /// <summary>
    /// Menu entry points for anchor authoring. The generated scene is authoring dirt (light only - the preview builds
    /// itself in Play Mode), so it is never committed and never saved by this tool after creation.
    /// </summary>
    public static class AnchorAuthoringScene
    {
        private const string SCENE_PATH = "Assets/Authoring/Instruments/AnchorAuthoring.unity";

        [MenuItem("YARG/Tools/Instrument Anchor Authoring")]
        private static void OpenAuthoringWindow()
        {
            AnchorAuthoringWindow.ShowWindow();
        }

        [MenuItem("YARG/Tools/Create or Open Anchor Authoring Scene")]
        private static void CreateOrOpenAuthoringScene()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogError("Anchor Authoring: exit Play Mode before switching to the authoring scene.");
                return;
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SCENE_PATH) != null)
            {
                EditorSceneManager.OpenScene(SCENE_PATH);
                return;
            }

            EnsureFolder("Assets/Authoring/Instruments");

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // A single angled light is enough to see the preview body; the tool builds everything else
            var lightObject = new GameObject("Directional Light");
            lightObject.transform.SetPositionAndRotation(Vector3.up * 2f, Quaternion.Euler(50f, -30f, 0f));
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;

            EditorSceneManager.SaveScene(scene, SCENE_PATH);
            Debug.Log($"Anchor Authoring: created '{SCENE_PATH}'. It is generated authoring dirt - do not commit it.");
        }

        private static void EnsureFolder(string folder)
        {
            string[] parts = folder.Split('/');
            string current = parts[0];

            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
        }
    }
}
