using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SailSim.EditorTools
{
    /// <summary>
    /// Builds the game for the browser (WebGL) into Builds/WebGL. Needs the "Web Build Support"
    /// module for this editor version (Unity Hub → Installs → Add modules).
    ///
    ///   Unity -batchmode -quit -projectPath . -executeMethod SailSim.EditorTools.WebBuild.Run
    ///
    /// Serve the folder over HTTP (a file:// page cannot load the build), e.g.
    ///   python3 -m http.server 8080 -d Builds/WebGL
    /// and open http://localhost:8080 in Chrome. Compression is Gzip with the decompression
    /// fallback, so any static file server works without Content-Encoding headers.
    /// </summary>
    public static class WebBuild
    {
        public const string OutputDir = "Builds/WebGL";

        [MenuItem("SailSim/Build for Browser (WebGL)")]
        public static void BuildFromMenu()
        {
            if (Build()) EditorUtility.RevealInFinder(Path.Combine(OutputDir, "index.html"));
        }

        /// <summary>Batch-mode entry point: exits with 1 if the build fails.</summary>
        public static void Run()
        {
            bool ok = Build();
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Build()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.WebGL, BuildTarget.WebGL))
            {
                Debug.LogError("SailSim: WebGL build support is not installed for this editor " +
                               "(Unity Hub → Installs → " + Application.unityVersion + " → Add modules → Web Build Support)");
                return false;
            }

            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.runInBackground = true;
            // Assets/WebGLTemplates/FullWindow: the canvas fills the browser window
            PlayerSettings.WebGL.template = "PROJECT:FullWindow";

            var scenes = new System.Collections.Generic.List<string>();
            foreach (EditorBuildSettingsScene s in EditorBuildSettings.scenes)
                if (s.enabled) scenes.Add(s.path);

            var options = new BuildPlayerOptions
            {
                scenes = scenes.ToArray(),
                locationPathName = OutputDir,
                target = BuildTarget.WebGL,
                targetGroup = BuildTargetGroup.WebGL,
                options = BuildOptions.None
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary sum = report.summary;
            if (sum.result != BuildResult.Succeeded)
            {
                Debug.LogError("SailSim: WebGL build " + sum.result + " (" + sum.totalErrors + " errors)");
                return false;
            }
            // Unity can report success when the WebGL post-process threw (e.g. the module was
            // installed while this editor was running and is not loaded yet), so check the output
            if (!File.Exists(Path.Combine(OutputDir, "index.html")))
            {
                Debug.LogError("SailSim: WebGL build reported success but wrote no " + OutputDir +
                               "/index.html; if Web Build Support was just installed, restart the editor");
                return false;
            }
            Debug.Log("SailSim: WebGL build written to " + Path.GetFullPath(OutputDir) +
                      " (" + (sum.totalSize / (1024 * 1024)) + " MB, " + sum.totalTime.TotalSeconds.ToString("F0") + " s)");
            return true;
        }
    }
}
