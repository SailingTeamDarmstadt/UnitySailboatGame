using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SailSim.EditorTools
{
    /// <summary>
    /// Headless two-boat race. Start Unity with a mode, and the test drives every human boat with
    /// the <see cref="CourseAutopilot"/> (lane-separated start, normal settings):
    ///
    ///   Unity -batchmode -projectPath . -executeMethod SailSim.EditorTools.VersusTest.Run \
    ///         -sailsim-mode bot -sailsim-bot hard -logFile versus.log
    ///   grep '^VERSUS' versus.log
    ///
    /// With -sailsim-mode split it also writes split-screen frames (both cameras, no HUD) to Logs/Versus/.
    /// </summary>
    [InitializeOnLoad]
    public static class VersusTest
    {
        const string ActiveKey = "SailSim.VersusTest.Active";
        const string OutDir = "Logs/Versus";
        const float TimeLimit = 600f;

        static bool started;
        static float nextLog;
        static float nextShot;
        static int shots;

        static VersusTest()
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
            if (boot == null || boot.Env == null) return;
            var race = boot.Race;
            if (race == null)
            {
                Debug.Log("VERSUS no race on this map");
                Finish(1);
                return;
            }
            float t = boot.Environment.SimTime;

            if (!started)
            {
                started = true;
                Directory.CreateDirectory(OutDir);
                Time.timeScale = 8f;
                foreach (Racer r in boot.Racers)
                {
                    if (r.IsBot) continue;
                    r.Boat.ControlSource = new CourseAutopilot(r.Boat, r.Entrant, race)
                    {
                        startLaneOffset = boot.StartLaneOffset(r.StartPosition)
                    };
                }
                ApplyBotOverride(boot);
                race.EntrantFinished += e => Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "VERSUS finished {0} {1} touches={2}", e.Name, RaceManager.FormatClock(e.FinishTime), e.MarkTouches));
                Debug.Log("VERSUS mode=" + boot.mode + " bot=" + boot.botDifficulty + " racers=" + boot.Racers.Count);
            }

            if (t >= nextLog)
            {
                nextLog += 10f;
                string line = "VERSUS t=" + t.ToString("F0", CultureInfo.InvariantCulture) + " clock=" + RaceManager.FormatClock(race.RaceClock);
                foreach (RaceEntrant e in race.Standings())
                {
                    Vector3 p = e.Boat.transform.position;
                    line += string.Format(CultureInfo.InvariantCulture, " | {0}. {1} wp={2} pos=({3:F0},{4:F0}) kn={5:F1}",
                        race.Place(e), e.Name, e.NextWaypoint, p.x, p.z, e.Boat.SpeedKnots);
                }
                Debug.Log(line);
            }

            if (boot.mode == GameMode.SplitScreen && t >= nextShot)
            {
                nextShot += 20f;
                if (t > 1f) SplitShot(boot, "t" + Mathf.RoundToInt(t));
            }

            bool allDone = true;
            foreach (RaceEntrant e in race.Entrants) allDone &= e.Finished;
            if (allDone || t > TimeLimit)
            {
                string result = "VERSUS " + (allDone ? "DONE" : "TIMEOUT");
                foreach (RaceEntrant e in race.Standings())
                    result += " | " + race.Place(e) + ". " + e.Name + " " + RaceManager.FormatClock(e.FinishTime);
                Debug.Log(result);
                Finish(allDone ? 0 : 2);
            }
        }

        // -versus-bot "sail=1.1,drag=0.7,mark=12": try bot settings without editing GameBootstrap.BotParameters.
        static void ApplyBotOverride(GameBootstrap boot)
        {
            string arg = null;
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-versus-bot") arg = args[i + 1];
            if (arg == null) return;
            foreach (Racer r in boot.Racers)
            {
                if (!r.IsBot) continue;
                foreach (string kv in arg.Split(','))
                {
                    string[] p = kv.Split('=');
                    if (p.Length != 2) continue;
                    float v = float.Parse(p[1], CultureInfo.InvariantCulture);
                    switch (p[0].Trim())
                    {
                        case "sail": r.Boat.sailArea = r.BaseSailArea * v; break;
                        case "drag": r.Boat.frictionCoeff = r.BaseFriction * v; r.Boat.waveDragCoeff = r.BaseWaveDrag * v; break;
                        case "mark": r.Pilot.markOffset = v; break;
                    }
                }
                Debug.Log("VERSUS bot override " + arg);
            }
        }

        // Both player cameras, each rendered at its viewport size and pasted into its half of one frame
        // (a camera with a target texture ignores its viewport rect and fills the texture).
        static void SplitShot(GameBootstrap boot, string name)
        {
            const int w = 1600, h = 600;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            RenderTexture prevActive = RenderTexture.active;
            foreach (Racer r in boot.Racers)
            {
                if (r.Camera == null) continue;
                Rect vr = r.Camera.rect;
                int pw = Mathf.RoundToInt(vr.width * w), ph = Mathf.RoundToInt(vr.height * h);
                var rt = new RenderTexture(pw, ph, 24);
                RenderTexture prev = r.Camera.targetTexture;
                r.Camera.targetTexture = rt;
                r.Camera.Render();
                r.Camera.targetTexture = prev;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, pw, ph), Mathf.RoundToInt(vr.x * w), Mathf.RoundToInt(vr.y * h));
                RenderTexture.active = prevActive;
                rt.Release();
            }
            tex.Apply(false);
            File.WriteAllBytes(Path.Combine(OutDir, (shots++).ToString("00") + "-split-" + name + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        static void Finish(int code)
        {
            SessionState.SetBool(ActiveKey, false);
            EditorApplication.Exit(code);
        }
    }
}
