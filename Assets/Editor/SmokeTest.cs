using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SailSim.EditorTools
{
    /// <summary>
    /// Headless play-mode check: a scripted autopilot sails a fixed sequence of
    /// courses through SailboatEnv, logs telemetry ("SMOKE ..." lines) and saves
    /// camera frames to Logs/Smoke/. Run with
    /// Unity -batchmode -projectPath . -executeMethod SailSim.EditorTools.SmokeTest.Run
    /// (no -quit; the test exits the editor itself).
    /// </summary>
    [InitializeOnLoad]
    public static class SmokeTest
    {
        const string ActiveKey = "SailSim.SmokeTest.Active";
        const string OutDir = "Logs/Smoke";

        struct Leg
        {
            public string name; public float duration; public float heading; public float sheet;
            public bool holdHeading;
            public bool aimAtIsland;   // restart 120 m off the nearest island and reach straight at it
        }

        // Default wind is from the north (0 deg).
        static readonly Leg[] Legs =
        {
            new Leg { name = "free-beam-reach", duration = 30f, heading = 90f, sheet = 0.5f, holdHeading = false },
            new Leg { name = "beam-reach", duration = 30f, heading = 90f, sheet = 0.45f, holdHeading = true },
            new Leg { name = "close-hauled-port-tack", duration = 40f, heading = 45f, sheet = 0.12f, holdHeading = true },
            new Leg { name = "close-hauled-stbd-tack", duration = 40f, heading = 315f, sheet = 0.12f, holdHeading = true },
            new Leg { name = "broad-reach", duration = 30f, heading = 225f, sheet = 0.8f, holdHeading = true },
            new Leg { name = "run", duration = 30f, heading = 180f, sheet = 1f, holdHeading = true },
            new Leg { name = "in-irons", duration = 40f, heading = 0f, sheet = 0.1f, holdHeading = true },
            new Leg { name = "grounding", duration = 60f, heading = 0f, sheet = 0.45f, holdHeading = true, aimAtIsland = true },
        };

        static int leg = -1;
        static float legStart;
        static float nextLog;
        static bool shotTaken;

        static SmokeTest()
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
            var env = boot.Env;
            float t = env.Environment.SimTime;

            if (leg < 0)
            {
                Time.timeScale = 8f;
                env.SetAgentControl(true);
                Directory.CreateDirectory(OutDir);
                StartLeg(0, t);
            }

            var l = Legs[leg];
            float targetHeading = l.aimAtIsland ? islandHeading : l.heading;
            var o = env.GetObservation();
            float rudder = 0f;
            if (l.holdHeading)
                rudder = Mathf.Clamp(Mathf.DeltaAngle(o.headingDeg, targetHeading) / 20f, -1f, 1f);
            env.SetAction(rudder, l.sheet);

            if (t >= nextLog)
            {
                nextLog += 5f;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "SMOKE {0} t={1:F0} hdg={2:F0} kn={3:F2} heel={4:F1} pitch={5:F1} boom={6:F0} rud={7:F0} aws={8:F1} awa={9:F0} y={10:F2} pos=({11:F0},{12:F0}) caps={13} depth={14:F1}",
                    l.name, t, o.headingDeg, o.speedMps * 1.94384f, o.heelDeg, o.pitchDeg, o.boomAngleDeg,
                    o.rudderAngleDeg, o.apparentWindSpeed, o.apparentWindAngleDeg, o.position.y,
                    o.position.x, o.position.z, o.capsized, o.waterDepth));
            }

            if (!shotTaken && t - legStart > l.duration * 0.8f)
            {
                shotTaken = true;
                var frame = env.CaptureFrame(960, 540);
                if (frame != null)
                    File.WriteAllBytes(Path.Combine(OutDir, leg + "-" + l.name + ".png"), frame.EncodeToPNG());
            }

            if (t - legStart >= l.duration)
            {
                if (leg + 1 < Legs.Length)
                {
                    StartLeg(leg + 1, t);
                }
                else
                {
                    Debug.Log("SMOKE done");
                    SessionState.SetBool(ActiveKey, false);
                    EditorApplication.Exit(0);
                }
            }
        }

        static float islandHeading;

        static void StartLeg(int index, float t)
        {
            if (Legs[index].aimAtIsland) AimAtNearestIsland();
            leg = index;
            legStart = t;
            nextLog = t;
            shotTaken = false;
        }

        static void AimAtNearestIsland()
        {
            var boot = GameBootstrap.Instance;
            var islands = boot.Islands;
            if (islands == null || islands.IslandCount == 0)
            {
                Debug.Log("SMOKE no islands to aim at");
                return;
            }
            int best = 0;
            for (int i = 1; i < islands.IslandCount; i++)
                if (islands.GetIslandCenter(i).sqrMagnitude < islands.GetIslandCenter(best).sqrMagnitude) best = i;
            Vector3 c = islands.GetIslandCenter(best);
            islandHeading = Mathf.Repeat(Mathf.Atan2(c.x, c.z) * Mathf.Rad2Deg, 360f);
            Vector3 dir = new Vector3(c.x, 0f, c.z).normalized;
            Vector3 start = c - dir * (islands.GetIslandRadius(best) * 1.3f + 120f);
            boot.Environment.wind.directionDeg = Mathf.Repeat(islandHeading + 90f, 360f);
            boot.Environment.MarkDirty();
            boot.Boat.ResetState(start, islandHeading);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SMOKE islands={0} target centre=({1:F0},{2:F0}) radius={3:F0} peak={4:F1} heading={5:F0}",
                islands.IslandCount, c.x, c.z, islands.GetIslandRadius(best), islands.GetTerrainHeight(c), islandHeading));
        }
    }
}
