using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TableTennisPhysics.Editor
{
    /// <summary>
    /// Builds the test bench as a standalone Linux app in Builds/TestBench, so it can be
    /// run without the Unity editor. Tools/test-bench.sh calls this in batch mode;
    /// it is also on the menu as Table Tennis > Build Test Bench.
    /// </summary>
    public static class TestBenchBuilder
    {
        private const string ScenePath = "Assets/TableTennisPhysics/Demo/TestBench.unity";
        private const string OutputPath = "Builds/TestBench/TableTennisTestBench.x86_64";

        private static void EnsureMaterial(string path, string shaderName)
        {
            if (File.Exists(path)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Material material = new Material(Shader.Find(shaderName));
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 0.15f);
            AssetDatabase.CreateAsset(material, path);
        }

        [MenuItem("Table Tennis/Build Test Bench")]
        public static void Build()
        {
            // The bench builds itself at startup, so the scene only needs a camera and a light.
            if (!File.Exists(ScenePath))
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }

            // Materials are saved as assets so their shaders are included in the build.
            EnsureMaterial("Assets/TableTennisPhysics/Demo/Resources/BenchSurface.mat", "Standard");
            EnsureMaterial("Assets/TableTennisPhysics/Demo/Resources/BenchLine.mat", "Sprites/Default");
            AssetDatabase.SaveAssets();

            PlayerSettings.productName = "Table Tennis Test Bench";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;

            BuildPlayerOptions options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = OutputPath,
                target = BuildTarget.StandaloneLinux64,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
            {
                Debug.LogError("Test bench build failed: " + report.summary.result);
                if (Application.isBatchMode) EditorApplication.Exit(1);
                return;
            }
            Debug.Log("Test bench built: " + OutputPath);
        }
    }
}
