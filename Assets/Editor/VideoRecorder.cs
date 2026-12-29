using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SailSim.EditorTools
{
    /// <summary>
    /// Records a raw video (camera image only: no HUD, no rounding arrows or other overlays) of the course autopilot sailing a map,
    /// encoded to MP4 with ffmpeg. The autopilot sails the player's boat in solo mode, so the game's chase
    /// camera and the water grid follow it. Each output frame advances the simulation by a fixed
    /// speed / fps seconds (Time.captureDeltaTime), so the video runs at exactly 'speed' times real time.
    /// Needs graphics (no -nographics) and ffmpeg (brew install ffmpeg).
    ///
    ///   Unity -batchmode -projectPath . -executeMethod SailSim.EditorTools.VideoRecorder.Run \
    ///     -sailsim-map generated -sailsim-map-seed 3 [-video-camera chase,bow,masthead] [-video-speed 4] \
    ///     [-video-fps 30] [-video-size 1280x720] [-video-limit 600] [-video-keep-frames] [-video-gt] -logFile video.log
    ///
    /// Cameras: "chase" is the game's own chase camera; "onboard", "bow" and "masthead" are mounted on the
    /// boat (<see cref="BoatCameras"/>); "all" records every one. Several cameras film the same run, one
    /// video each: Logs/Video/&lt;map&gt;-&lt;camera&gt;.mp4 ("VIDEO ..." lines in the log). Without -sailsim-map
    /// it records the default map (Island Sprint).
    ///
    /// -video-gt also writes the ground truth of every frame (<see cref="GroundTruth"/>) to Logs/Video/&lt;map&gt;-&lt;camera&gt;-gt/:
    /// NNNNNN_seg.png (8-bit class ids), NNNNNN_inst.png (16-bit instances), NNNNNN_depth.png (16-bit, 0.1 m along the view
    /// ray, 0 = sky) and NNNNNN.json (time, camera pose, the objects with their boxes); classes.json names the class ids.
    /// Frame NNNNNN is frame NNNNNN of the video.
    /// </summary>
    [InitializeOnLoad]
    public static class VideoRecorder
    {
        const string ActiveKey = "SailSim.VideoRecorder.Active";
        const string OutDir = "Logs/Video";
        const float TailSeconds = 4f;          // sim seconds recorded after the finish

        static bool started;
        static string[] cameras;
        static string[] framesDirs, outPaths, gtDirs;
        static bool gt;
        static float speed, fps, frameDt, limit, finishedAt = -1f;
        static int width, height, frames;
        static Camera mountedCam;
        static Texture2D frameTex;

        static VideoRecorder()
        {
            if (SessionState.GetBool(ActiveKey, false))
                EditorApplication.update += Tick;
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene(SceneBuilder.ScenePath);
            SessionState.SetBool(ActiveKey, true);
            EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            var boot = GameBootstrap.Instance;
            if (boot == null || boot.Env == null || boot.Boat == null) return;
            RaceManager race = boot.Race;
            if (race == null) { Debug.Log("VIDEO no race on this map"); Finish(1); return; }

            if (!started)
            {
                started = true;
                if (!Setup(boot, race)) { Finish(1); return; }
            }

            float t = boot.Environment.SimTime;
            // one frame per frameDt of sim time; repeat the last frame if the editor ever skipped one
            int target = Mathf.FloorToInt(t / frameDt + 0.5f);
            if (target < frames) return;
            int first = frames;
            for (int c = 0; c < cameras.Length; c++)
            {
                Texture2D img = Capture(boot, cameras[c]);
                if (img == null) { Debug.Log("VIDEO capture failed (graphics off? do not pass -nographics)"); Finish(1); return; }
                byte[] jpg = img.EncodeToJPG(92);
                for (int f = first; f <= target; f++)
                    File.WriteAllBytes(Path.Combine(framesDirs[c], f.ToString("000000") + ".jpg"), jpg);
                if (gt) WriteGroundTruth(boot, c, first, target, t);
            }
            frames = target + 1;

            RaceEntrant e = boot.PlayerEntrant;
            if (e.Finished && finishedAt < 0f)
            {
                finishedAt = t;
                Debug.Log("VIDEO finished the course at " + RaceManager.FormatClock(e.FinishTime));
            }
            bool done = finishedAt >= 0f ? t >= finishedAt + TailSeconds : race.RaceClock > limit;
            if (!done) return;
            if (finishedAt < 0f) Debug.Log("VIDEO time limit reached at race clock " + RaceManager.FormatClock(race.RaceClock));
            Finish(Encode() ? 0 : 1);
        }

        static bool Setup(GameBootstrap boot, RaceManager race)
        {
            string camArg = ArgString("-video-camera", "chase");
            cameras = camArg == "all" ? new[] { "chase", "onboard", "bow", "masthead" } : camArg.Split(',');
            foreach (string c in cameras)
                if (c != "chase" && !BoatCameras.IsKnown(c))
                {
                    Debug.Log("VIDEO unknown camera '" + c + "' (chase, onboard, bow, masthead or all)");
                    return false;
                }
            speed = Mathf.Max(0.1f, ArgFloat("-video-speed", 4f));
            fps = Mathf.Clamp(ArgFloat("-video-fps", 30f), 1f, 120f);
            limit = ArgFloat("-video-limit", 600f);
            string[] size = ArgString("-video-size", "1280x720").Split('x');
            width = int.Parse(size[0], CultureInfo.InvariantCulture);
            height = int.Parse(size[1], CultureInfo.InvariantCulture);
            frameDt = speed / fps;

            Directory.CreateDirectory(OutDir);
            gt = HasArg("-video-gt");
            if (gt && !GroundTruth.Available) { Debug.Log("VIDEO -video-gt: the ground truth shaders cannot run here"); return false; }
            gtDirs = new string[cameras.Length];
            framesDirs = new string[cameras.Length];
            outPaths = new string[cameras.Length];
            for (int c = 0; c < cameras.Length; c++)
            {
                string tag = Sanitize(race.Map.name) + "-" + cameras[c];
                framesDirs[c] = Path.Combine(OutDir, tag + "-frames");
                if (Directory.Exists(framesDirs[c])) Directory.Delete(framesDirs[c], true);
                Directory.CreateDirectory(framesDirs[c]);
                outPaths[c] = Path.Combine(OutDir, tag + ".mp4");
                if (gt)
                {
                    gtDirs[c] = Path.Combine(OutDir, tag + "-gt");
                    if (Directory.Exists(gtDirs[c])) Directory.Delete(gtDirs[c], true);
                    Directory.CreateDirectory(gtDirs[c]);
                    var sbc = new System.Text.StringBuilder();
                    SailSim.Protocol.Json.Write(sbc, GroundTruth.ClassLegend());
                    File.WriteAllText(Path.Combine(gtDirs[c], "classes.json"), sbc.ToString());
                }
            }

            // the course in words next to the videos: canonical text, steps, paraphrases
            var txt = new System.Text.StringBuilder();
            txt.AppendLine(CourseInstruction.Text(race.Map, 0)).AppendLine().AppendLine("Steps:");
            foreach (string step in CourseInstruction.Steps(race.Map)) txt.AppendLine("- " + step);
            txt.AppendLine().AppendLine("Paraphrases:");
            for (int k = 1; k <= CourseInstruction.Paraphrases; k++) txt.AppendLine("- " + CourseInstruction.Text(race.Map, k));
            File.WriteAllText(Path.Combine(OutDir, Sanitize(race.Map.name) + "-instruction.txt"), txt.ToString());

            // the autopilot sails the player's boat (the cameras and the water follow that boat)
            Sailboat boat = boot.Boat;
            boat.ControlSource = new CourseAutopilot(boat, boot.PlayerEntrant, race)
            {
                startLaneOffset = boot.StartLaneOffset(boat.transform.position),
            };
            // raw images: no rounding arrows (a game aid drawn on the water); the HUD is IMGUI and never in a camera render
            foreach (Racer r in boot.Racers)
            {
                if (r.Arrows == null) continue;
                foreach (RoundingMarker m in r.Arrows) if (m != null) UnityEngine.Object.Destroy(m.gameObject);
                r.Arrows = null;
            }
            Time.timeScale = 1f;
            Time.maximumDeltaTime = Mathf.Max(Time.maximumDeltaTime, frameDt);
            Time.captureDeltaTime = frameDt;
            frameTex = new Texture2D(width, height, TextureFormat.RGB24, false);
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "VIDEO map={0} camera={1} {2}x{3} {4} fps x{5} -> {6} | {7}",
                race.Map.name, string.Join(",", cameras), width, height, fps, speed, OutDir, race.Map.description));
            return true;
        }

        static Camera lastCam;

        /// <summary>The ground truth of the camera just captured (same pose, same moment), for frames first..last.</summary>
        static void WriteGroundTruth(GameBootstrap boot, int c, int first, int last, float t)
        {
            GroundTruth.Frame f = GroundTruth.Render(lastCam, width, height, boot.Boat, null);
            if (f == null) return;
            byte[] seg = GroundTruth.ClassPng(f), inst = GroundTruth.InstancePng(f), depth = GroundTruth.DistancePng(f, 0.1f);
            Transform ct = lastCam.transform;
            var meta = new System.Collections.Generic.Dictionary<string, object>
            {
                { "time", Math.Round(t, 3) },
                { "camera", cameras[c] },
                { "width", width }, { "height", height },
                { "fov", Math.Round(lastCam.fieldOfView, 3) },
                { "position", new System.Collections.Generic.List<object> { Math.Round(ct.position.x, 3), Math.Round(ct.position.y, 3), Math.Round(ct.position.z, 3) } },
                { "rotation", new System.Collections.Generic.List<object> { Math.Round(ct.rotation.x, 5), Math.Round(ct.rotation.y, 5), Math.Round(ct.rotation.z, 5), Math.Round(ct.rotation.w, 5) } },
                { "depth_unit", 0.1 },
                { "objects", GroundTruth.Objects(f) },
            };
            var sb = new System.Text.StringBuilder();
            SailSim.Protocol.Json.Write(sb, meta);
            string json = sb.ToString();
            for (int k = first; k <= last; k++)
            {
                string n = Path.Combine(gtDirs[c], k.ToString("000000"));
                File.WriteAllBytes(n + "_seg.png", seg);
                File.WriteAllBytes(n + "_inst.png", inst);
                File.WriteAllBytes(n + "_depth.png", depth);
                File.WriteAllText(n + ".json", json);
            }
        }

        static Texture2D Capture(GameBootstrap boot, string camera)
        {
            Camera cam = Camera.main;
            if (camera != "chase")
            {
                if (mountedCam == null)
                {
                    mountedCam = new GameObject("Video mounted camera").AddComponent<Camera>();
                    mountedCam.CopyFrom(Camera.main);
                    mountedCam.enabled = false;
                }
                Rigidbody b = boot.Boat.Body;
                BoatCameras.Apply(mountedCam, camera, b.position, b.rotation);
                cam = mountedCam;
            }
            lastCam = cam;
            Texture2D img = boot.Env.CaptureFrame(width, height, cam);
            if (img == null) return null;
            frameTex.SetPixels32(img.GetPixels32());
            frameTex.Apply(false);
            return frameTex;
        }

        static bool Encode()
        {
            Time.captureDeltaTime = 0f;
            string ffmpeg = FindFfmpeg();
            if (ffmpeg == null) { Debug.Log("VIDEO ffmpeg not found (brew install ffmpeg, or -video-ffmpeg <path>); frames are in " + OutDir); return false; }
            bool ok = true;
            for (int c = 0; c < cameras.Length; c++)
            {
                var psi = new ProcessStartInfo(ffmpeg, string.Format(CultureInfo.InvariantCulture,
                    "-y -loglevel error -framerate {0} -i \"{1}/%06d.jpg\" -c:v libx264 -preset medium -crf 20 -pix_fmt yuv420p -movflags +faststart \"{2}\"",
                    fps, framesDirs[c], outPaths[c]))
                {
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                using (Process p = Process.Start(psi))
                {
                    string err = p.StandardError.ReadToEnd();
                    p.WaitForExit();
                    if (p.ExitCode != 0)
                    {
                        Debug.Log("VIDEO ffmpeg failed: " + err + " (frames kept in " + framesDirs[c] + ")");
                        ok = false;
                        continue;
                    }
                }
                if (!HasArg("-video-keep-frames")) Directory.Delete(framesDirs[c], true);
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "VIDEO wrote {0}: {1} frames, {2:0.0} s of video, {3:0.0} s of sim",
                    outPaths[c], frames, frames / fps, frames * frameDt));
            }
            return ok;
        }

        static string FindFfmpeg()
        {
            string arg = ArgString("-video-ffmpeg", null);
            if (arg != null) return File.Exists(arg) ? arg : null;
            foreach (string p in new[] { "/opt/homebrew/bin/ffmpeg", "/usr/local/bin/ffmpeg", "/usr/bin/ffmpeg" })
                if (File.Exists(p)) return p;
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in path.Split(Path.PathSeparator))
            {
                string c = Path.Combine(dir, "ffmpeg");
                if (File.Exists(c)) return c;
                if (File.Exists(c + ".exe")) return c + ".exe";
            }
            return null;
        }

        static string Sanitize(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in s.ToLowerInvariant()) sb.Append(char.IsLetterOrDigit(c) ? c : '-');
            return sb.ToString().Trim('-');
        }

        static bool HasArg(string name) { return Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0; }

        static string ArgString(string name, string def)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return def;
        }

        static float ArgFloat(string name, float def)
        {
            string v = ArgString(name, null);
            return v != null ? float.Parse(v, CultureInfo.InvariantCulture) : def;
        }

        static void Finish(int code)
        {
            Time.captureDeltaTime = 0f;
            SessionState.SetBool(ActiveKey, false);
            EditorApplication.Exit(code);
        }
    }
}
