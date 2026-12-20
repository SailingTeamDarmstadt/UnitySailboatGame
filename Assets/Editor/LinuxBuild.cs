using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SailSim.EditorTools
{
    /// <summary>
    /// Builds the game for Linux (x86_64) into Builds/Linux, to run the simulator protocol server on
    /// a Linux machine or cluster node without the editor or a Unity license. Needs the "Linux Build
    /// Support (Mono)" module for this editor version (Unity Hub → Installs → Add modules); the
    /// GitHub workflow (.github/workflows/linux.yml) builds it with GameCI instead.
    ///
    ///   Unity -batchmode -quit -projectPath . -executeMethod SailSim.EditorTools.LinuxBuild.Run
    ///
    /// Run the build headless, with cameras, on a machine without a display (software rendering):
    ///
    ///   xvfb-run -a Builds/Linux/SailSim.x86_64 -batchmode -force-glcore \
    ///            -sailsim-server 0.0.0.0:8765 -logFile -
    ///
    /// See docs/LINUX.md.
    /// </summary>
    public static class LinuxBuild
    {
        public const string OutputDir = "Builds/Linux";
        public const string Executable = "SailSim.x86_64";

        [MenuItem("SailSim/Build for Linux (simulator server)")]
        public static void BuildFromMenu()
        {
            if (Build()) EditorUtility.RevealInFinder(Path.Combine(OutputDir, Executable));
        }

        /// <summary>Batch-mode entry point: exits with 1 if the build fails.</summary>
        public static void Run()
        {
            bool ok = Build();
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Build()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneLinux64))
            {
                Debug.LogError("SailSim: Linux build support is not installed for this editor " +
                               "(Unity Hub → Installs → " + Application.unityVersion + " → Add modules → Linux Build Support (Mono))");
                return false;
            }

            // a server keeps simulating when its window is not focused (or there is no window)
            PlayerSettings.runInBackground = true;
            PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);

            var scenes = new System.Collections.Generic.List<string>();
            foreach (EditorBuildSettingsScene s in EditorBuildSettings.scenes)
                if (s.enabled) scenes.Add(s.path);

            var options = new BuildPlayerOptions
            {
                scenes = scenes.ToArray(),
                locationPathName = Path.Combine(OutputDir, Executable),
                target = BuildTarget.StandaloneLinux64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary sum = report.summary;
            if (sum.result != BuildResult.Succeeded)
            {
                Debug.LogError("SailSim: Linux build " + sum.result + " (" + sum.totalErrors + " errors)");
                return false;
            }
            if (!File.Exists(Path.Combine(OutputDir, Executable)))
            {
                Debug.LogError("SailSim: Linux build reported success but wrote no " + OutputDir + "/" + Executable);
                return false;
            }
            Debug.Log("SailSim: Linux build written to " + Path.GetFullPath(OutputDir) +
                      " (" + (sum.totalSize / (1024 * 1024)) + " MB, " + sum.totalTime.TotalSeconds.ToString("F0") + " s)");
            return true;
        }
    }
}
