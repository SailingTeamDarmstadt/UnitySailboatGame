using System.Globalization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SailSim.EditorTools
{
    /// <summary>
    /// Headless polar check: holds the boat at a series of true wind angles in open water (islands
    /// removed) and logs average speed and heel ("SPEED ..." lines). Optional overrides:
    ///   -tune "arcade"  or  -tune "sail=22,wave=0.0025,friction=0.003,com=-0.75,rudder=0.45,wind=7"
    /// Unity -batchmode -projectPath . -executeMethod SailSim.EditorTools.SpeedTest.Run
    /// </summary>
    [InitializeOnLoad]
    public static class SpeedTest
    {
        const string ActiveKey = "SailSim.SpeedTest.Active";
        static readonly float[] Twa = { 45f, 60f, 90f, 120f, 150f, 180f };
        const float LegTime = 30f;
        const float AvgFrom = 15f;

        static int leg = -1;
        static float legStart;
        static float sumKn, maxHeel;
        static int samples;
        static bool capsized;

        static SpeedTest()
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

        static string Arg(string name)
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return null;
        }

        static void Setup(GameBootstrap boot)
        {
            boot.Islands.authored = null;
            boot.Islands.settings.enabled = false;
            boot.Islands.Rebuild();
            if (boot.Race != null) boot.Race.gameObject.SetActive(false);

            var tuning = BoatTuning.Realistic();
            float wind = boot.Environment.wind.speed;
            string spec = Arg("-tune");
            if (spec == "arcade") tuning = BoatTuning.Arcade();
            else if (!string.IsNullOrEmpty(spec))
            {
                foreach (var kv in spec.Split(','))
                {
                    var p = kv.Split('=');
                    if (p.Length != 2) continue;
                    float v = float.Parse(p[1], CultureInfo.InvariantCulture);
                    switch (p[0].Trim())
                    {
                        case "sail": tuning.sailArea = v; break;
                        case "wave": tuning.waveDragCoeff = v; break;
                        case "friction": tuning.frictionCoeff = v; break;
                        case "com": tuning.centerOfMassHeight = v; break;
                        case "rudder": tuning.rudderArea = v; break;
                        case "yaw": tuning.yawDamping = v; break;
                        case "wind": wind = v; break;
                    }
                }
            }
            tuning.Apply(boot.Boat);
            boot.Environment.wind.speed = wind;
            boot.Environment.MarkDirty();
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SPEED tuning sail={0} wave={1} friction={2} com={3} rudder={4} wind={5}",
                tuning.sailArea, tuning.waveDragCoeff, tuning.frictionCoeff, tuning.centerOfMassHeight, tuning.rudderArea, wind));
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            var boot = GameBootstrap.Instance;
            if (boot == null || boot.Env == null) return;
            var env = boot.Env;
            float t = env.Environment.SimTime;

            if (leg < 0)
            {
                Time.timeScale = 8f;
                Setup(boot);
                env.SetAgentControl(true);
                StartLeg(0, t, boot);
            }

            float heading = Mathf.Repeat(boot.Environment.wind.directionDeg + Twa[leg], 360f);
            var o = env.GetObservation();
            float rudder = Mathf.Clamp(Mathf.DeltaAngle(o.headingDeg, heading) / 20f, -1f, 1f);
            env.SetAction(rudder, CourseAutopilot.SheetFor(Twa[leg]));

            if (t - legStart > AvgFrom)
            {
                sumKn += o.speedMps * 1.94384f;
                maxHeel = Mathf.Max(maxHeel, Mathf.Abs(o.heelDeg));
                samples++;
                capsized |= o.capsized;
            }

            if (t - legStart >= LegTime)
            {
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "SPEED twa={0:F0} kn={1:F2} maxHeel={2:F1} capsized={3}",
                    Twa[leg], sumKn / Mathf.Max(1, samples), maxHeel, capsized));
                if (leg + 1 < Twa.Length) StartLeg(leg + 1, t, boot);
                else
                {
                    SessionState.SetBool(ActiveKey, false);
                    EditorApplication.Exit(0);
                }
            }
        }

        static void StartLeg(int i, float t, GameBootstrap boot)
        {
            leg = i;
            legStart = t;
            sumKn = 0f;
            maxHeel = 0f;
            samples = 0;
            capsized = false;
            boot.Boat.ResetState(Vector3.zero, Mathf.Repeat(boot.Environment.wind.directionDeg + Twa[i], 360f));
        }
    }
}
