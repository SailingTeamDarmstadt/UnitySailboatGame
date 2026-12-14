using System;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SailSim.Protocol.EditorTools
{
    /// <summary>
    /// One click to watch the ROS navigation stack sail the game's boat live: SailSim / Race the ROS stack.
    /// Enters Play mode with the protocol server on, then runs sailboat-simulator's scripts/sim/unity_live.sh,
    /// which starts the planner, route follower, controller and sim_bridge_node in Docker; they connect to
    /// the server, load the scenario and sail it at real speed. Leaving Play mode stops the container.
    ///
    /// The sailboat-simulator checkout is expected next to this project (../sailboat-simulator); another
    /// folder can be chosen from the same menu. Docker Desktop must be running. Selected lines of the
    /// stack's output go to the Console (prefixed "ROS:"), all of it to Logs/ros_live.log.
    /// </summary>
    [InitializeOnLoad]
    public static class RosStackRunner
    {
        const string RepoKey = "SailSim.Ros.Repo";             // EditorPrefs: the sailboat-simulator folder
        const string PendingKey = "SailSim.Ros.Pending";       // SessionState: what to launch on entering Play
        const string Menu = "SailSim/Race the ROS stack/";

        static Process s_proc;
        static string s_log;
        static readonly object s_logLock = new object();

        static RosStackRunner()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.quitting += Stop;
        }

        static string Repo
        {
            get
            {
                string repo = EditorPrefs.GetString(RepoKey, "");
                if (string.IsNullOrEmpty(repo))
                    repo = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "sailboat-simulator"));
                return repo;
            }
        }

        static string Script { get { return Path.Combine(Repo, "scripts", "sim", "unity_live.sh"); } }

        [MenuItem(Menu + "Island Sprint", false, 20)]
        static void Sprint() { Begin("unity_sprint", ""); }

        [MenuItem(Menu + "Island Sprint vs Unity bot", false, 21)]
        static void SprintVsBot() { Begin("unity_sprint", "opponent:=true"); }

        [MenuItem(Menu + "Archipelago", false, 22)]
        static void Archipelago() { Begin("unity_archipelago", ""); }

        [MenuItem(Menu + "Archipelago vs Unity bot", false, 23)]
        static void ArchipelagoVsBot() { Begin("unity_archipelago", "opponent:=true"); }

        [MenuItem(Menu + "Choose sailboat-simulator folder...", false, 40)]
        static void ChooseRepo()
        {
            string dir = EditorUtility.OpenFolderPanel("sailboat-simulator checkout", Repo, "");
            if (string.IsNullOrEmpty(dir)) return;
            EditorPrefs.SetString(RepoKey, dir);
            Debug.Log("SAILSIM: ROS stack from " + dir + (File.Exists(Script) ? "" : " (no scripts/sim/unity_live.sh there!)"));
        }

        static void Begin(string scenario, string args)
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogWarning("SAILSIM: stop Play first, then choose " + Menu + "...");
                return;
            }
            if (!File.Exists(Script))
            {
                Debug.LogError("SAILSIM: no " + Script + ". Choose the sailboat-simulator folder in " + Menu);
                return;
            }
            SessionState.SetString(PendingKey, scenario + "|" + args);
            SessionState.SetBool(ProtocolServer.EditorSessionKey, true);
            EditorApplication.EnterPlaymode();
        }

        static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                string pending = SessionState.GetString(PendingKey, "");
                if (pending.Length == 0) return;
                SessionState.EraseString(PendingKey);
                string[] parts = pending.Split('|');
                Launch(parts[0], parts.Length > 1 ? parts[1] : "");
            }
            else if (state == PlayModeStateChange.ExitingPlayMode)
            {
                Stop();
            }
        }

        static void Launch(string scenario, string args)
        {
            s_log = Path.GetFullPath(Path.Combine("Logs", "ros_live.log"));
            Directory.CreateDirectory(Path.GetDirectoryName(s_log));
            File.WriteAllText(s_log, "");
            var info = new ProcessStartInfo("/bin/bash", "-lc \"'" + Script + "' " + scenario + " " + args + "\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Repo,
            };
            s_proc = new Process { StartInfo = info, EnableRaisingEvents = true };
            s_proc.OutputDataReceived += (o, e) => OnLine(e.Data);
            s_proc.ErrorDataReceived += (o, e) => OnLine(e.Data);
            s_proc.Exited += (o, e) =>
            {
                var p = o as Process;
                Debug.Log("SAILSIM: the ROS stack exited" + (p != null ? " (code " + p.ExitCode + ")" : "") + "; log: " + s_log);
            };
            try
            {
                s_proc.Start();
                s_proc.BeginOutputReadLine();
                s_proc.BeginErrorReadLine();
                Debug.Log("SAILSIM: starting the ROS stack (" + scenario + (args.Length > 0 ? ", " + args : "") +
                          "). It builds, then plans for about 30 s before the boat moves. Log: " + s_log);
            }
            catch (Exception e)
            {
                Debug.LogError("SAILSIM: could not start " + Script + ": " + e.Message);
                s_proc = null;
            }
        }

        /// <summary>Every line to the log file; the ones worth seeing to the Console. Called on reader threads.</summary>
        static void OnLine(string line)
        {
            if (line == null) return;
            lock (s_logLock) File.AppendAllText(s_log, line + "\n");
            if (line.Contains("Traceback") || line.Contains("[ERROR]") || line.Contains("rror:"))
                Debug.LogWarning("ROS: " + line);
            else if (line.Contains("sim_bridge_node]") || line.Contains("Published route (") ||
                     line.StartsWith("ROS stack") || line.StartsWith("building") || line.Contains("Docker"))
                Debug.Log("ROS: " + line);
        }

        static void Stop()
        {
            if (s_proc == null) return;
            try
            {
                var stop = Process.Start(new ProcessStartInfo("/bin/bash", "-lc \"'" + Script + "' --stop\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
                if (stop != null) stop.WaitForExit(10000);
            }
            catch (Exception e) { Debug.LogWarning("SAILSIM: stopping the ROS container: " + e.Message); }
            try { if (!s_proc.HasExited) s_proc.Kill(); } catch (Exception) { }
            s_proc = null;
            Debug.Log("SAILSIM: stopped the ROS stack");
        }
    }
}
