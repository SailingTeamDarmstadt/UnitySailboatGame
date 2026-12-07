using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SailSim.EditorTools
{
    /// <summary>
    /// Creates Assets/Scenes/Main.unity (camera, sun, GameBootstrap) and registers it
    /// in the build settings. Runs once automatically when the project is first
    /// opened, from the SailSim menu, or headless via
    /// -executeMethod SailSim.EditorTools.SceneBuilder.CreateMainScene
    /// </summary>
    [InitializeOnLoad]
    public static class SceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Main.unity";

        static SceneBuilder()
        {
            if (Application.isBatchMode) return;
            EditorApplication.delayCall += () =>
            {
                if (File.Exists(ScenePath) || EditorApplication.isPlayingOrWillChangePlaymode) return;
                CreateMainScene();
            };
        }

        [MenuItem("SailSim/Create Main Scene")]
        public static void CreateMainScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            new GameObject("GameBootstrap").AddComponent<GameBootstrap>();

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("SailSim: created " + ScenePath);
        }
    }
}
