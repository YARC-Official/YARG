using System;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using YARG.ContentBrowser.CharacterSelect;
using YARG.Menu.Overshell;

namespace YARG.Editor
{
    public static class CharacterSelectSceneUpdater
    {
        private const string SCENE_PATH = "Assets/Scenes/CharacterSelect.unity";

        [InitializeOnLoadMethod]
        private static void ScheduleUpdate()
        {
            if (!Application.isBatchMode)
            {
                EditorApplication.delayCall += TryUpdateScene;
            }
        }

        private static void TryUpdateScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += TryUpdateScene;
                return;
            }

            UpdateScene();
        }

        public static void UpdateScene()
        {
            var scene = SceneManager.GetSceneByPath(SCENE_PATH);
            bool wasLoaded = scene.isLoaded;
            if (!wasLoaded)
            {
                scene = EditorSceneManager.OpenScene(SCENE_PATH, OpenSceneMode.Additive);
            }

            var canvas = FindRoot(scene, "Character Select UI");
            if (canvas.GetComponent<CharacterSelectChrome>() != null)
            {
                CloseIfNeeded(scene, wasLoaded);
                return;
            }

            var displayManager = FindRoot(scene, "DisplayManager").GetComponent<CharacterDisplayManager>();

            var headerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/Menu/Common/Headers/Header.prefab");
            var header = (GameObject) PrefabUtility.InstantiatePrefab(headerPrefab, canvas.transform);
            header.name = "Header";
            header.transform.SetAsFirstSibling();

            var heading = header.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.gameObject.name == "Single Header Text");
            var backButton = header.GetComponentsInChildren<Button>(true)
                .Single(button => button.gameObject.name == "Button");

            var overshellPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/Menu/Overshell/Overshell.prefab");
            var overshellObject = (GameObject) PrefabUtility.InstantiatePrefab(overshellPrefab);
            overshellObject.name = "Character Overshell";
            var overshell = overshellObject.GetComponent<OvershellStrip>();

            var chrome = canvas.AddComponent<CharacterSelectChrome>();
            SetObjectReference(chrome, "_heading", heading);
            SetObjectReference(chrome, "_backButton", backButton);
            SetObjectReference(chrome, "_overshell", overshell);
            SetObjectReference(displayManager, "_chrome", chrome);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            CloseIfNeeded(scene, wasLoaded);
        }

        private static GameObject FindRoot(Scene scene, string name)
        {
            return scene.GetRootGameObjects()
                .Single(gameObject => gameObject.name == name);
        }

        private static void CloseIfNeeded(Scene scene, bool wasLoaded)
        {
            if (!wasLoaded)
            {
                EditorSceneManager.CloseScene(scene, removeScene: true);
            }
        }

        private static void SetObjectReference(UnityEngine.Object target, string propertyName,
            UnityEngine.Object value)
        {
            var serializedObject = new SerializedObject(target);
            serializedObject.FindProperty(propertyName).objectReferenceValue = value;
            serializedObject.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
