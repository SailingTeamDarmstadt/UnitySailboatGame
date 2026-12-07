using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SailSim.EditorTools
{
    /// <summary>
    /// Headless check of the vs-bot opponent under the player's conditions: the player boat is parked
    /// out of the way (kinematic, hazard-immune) and the bot sails the course alone, with barrels,
    /// rocks, motorboats, whales and whirlpools all live. Logs leg splits and every hazard contact
    /// ("BOTTEST ..." lines) and writes Logs/Bot/chart-&lt;level&gt;-&lt;delay&gt;.png.
    ///
    ///   Unity -batchmode -projectPath . -executeMethod SailSim.EditorTools.BotTest.Run \
    ///         -sailsim-mode bot -sailsim-bot normal [-bottest-delay 7] -logFile bot.log
    ///   grep '^BOTTEST' bot.log
    ///
    /// -bottest-log sets the seconds between position lines (default 10), -bottest-limit the race-clock
    /// limit (default 600 s), -bottest-tag a prefix for the chart's file name.
    /// -bottest-delay restarts the race that many seconds in, which shifts the whale / motorboat
    /// schedules relative to the bot (they run on SimTime), to check it copes with other timings.
    /// </summary>
    [InitializeOnLoad]
    public static class BotTest
    {
        const string ActiveKey = "SailSim.BotTest.Active";
        const string OutDir = "Logs/Bot";
        static float timeLimit = 600f;          // s of race clock (-bottest-limit)

        static bool started, restarted;
        static float delay, logEvery = 10f;
        static float nextLog;
        static float lastAground = -999f;
        static float whirlTime;
        static int contacts, groundings;
        static Racer bot;
        static readonly List<Vector2> track = new List<Vector2>();
        static readonly HashSet<Whale> warned = new HashSet<Whale>();

        static BotTest()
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
            if (race == null) { Debug.Log("BOTTEST no race on this map"); Finish(1); return; }
            float t = boot.Environment.SimTime;

            if (!started)
            {
                started = true;
                Directory.CreateDirectory(OutDir);
                Time.timeScale = 8f;
                delay = ArgFloat("-bottest-delay", 0f);
                logEvery = ArgFloat("-bottest-log", 10f);
                timeLimit = ArgFloat("-bottest-limit", 600f);
                foreach (Racer r in boot.Racers)
                {
                    if (r.IsBot) { bot = r; continue; }
                    race.IgnoreHazards(r.Boat);
                }
                Park(boot);
                if (bot == null) { Debug.Log("BOTTEST no bot (use -sailsim-mode bot)"); Finish(1); return; }
                var rep = bot.Boat.gameObject.AddComponent<CollisionReporter>();
                rep.Hit += c => OnHit(race, c);
                race.WaypointPassed += (e, i) =>
                {
                    if (e != bot.Entrant) return;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture, "BOTTEST pass {0} {1} at {2}",
                        i, race.GetWaypoint(i).label, RaceManager.FormatClock(race.RaceClock)));
                };
                RaceTest.LogLegDepths(race, boot.Islands);
                Debug.Log("BOTTEST map=" + race.Map.name + " bot=" + boot.botDifficulty + " delay=" + delay.ToString(CultureInfo.InvariantCulture));
                if (delay <= 0f) restarted = true;
            }
            if (!restarted)
            {
                if (t < delay) return;
                restarted = true;
                boot.ResetBoat();   // as the R key: every boat back on its slot, fresh autopilot, countdown restarted
                Park(boot);
            }

            RaceEntrant e2 = bot.Entrant;
            Vector3 p3 = bot.Boat.transform.position;
            Vector2 pos = new Vector2(p3.x, p3.z);
            if (track.Count == 0 || (track[track.Count - 1] - pos).sqrMagnitude > 4f) track.Add(pos);

            foreach (Whirlpool w in race.Whirlpools)
                if ((pos - w.center).sqrMagnitude < w.radius * w.radius) whirlTime += Time.deltaTime;

            foreach (Whale w in race.Whales)
            {
                bool warn = w.Warning && (w.SurfaceSpot - pos).sqrMagnitude < 40f * 40f;
                if (warn && !warned.Contains(w))
                    Debug.Log(string.Format(CultureInfo.InvariantCulture, "BOTTEST WHALE {0} bubbles at ({1:F0},{2:F0}) hdg={3:F0}, bot at ({4:F0},{5:F0}) {6:F0} m",
                        RaceManager.FormatClock(race.RaceClock), w.SurfaceSpot.x, w.SurfaceSpot.y, w.SurfaceHeadingDeg, pos.x, pos.y, (w.SurfaceSpot - pos).magnitude));
                if (warn) warned.Add(w); else if (!w.Warning) warned.Remove(w);
            }

            float depth = boot.Islands != null ? boot.Islands.GetWaterDepth(p3) : 99f;
            if (depth < 1.7f && t - lastAground > 5f)
            {
                lastAground = t;
                groundings++;
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "BOTTEST AGROUND {0} pos=({1:F0},{2:F0}) depth={3:F1} wp={4}",
                    RaceManager.FormatClock(race.RaceClock), pos.x, pos.y, depth, e2.NextWaypoint));
            }

            if (t >= nextLog)
            {
                nextLog = t + logEvery;
                var pilot = bot.Pilot;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "BOTTEST {0} wp={1} pos=({2:F0},{3:F0}) kn={4:F1} heel={12:F0} hdg={5:F0} want={6:F0} bend={9:F0} target=({7:F0},{8:F0}) aim=({10:F0},{11:F0})",
                    RaceManager.FormatClock(race.RaceClock), e2.NextWaypoint, pos.x, pos.y, bot.Boat.SpeedKnots,
                    bot.Boat.HeadingDeg, pilot.DesiredHeading, pilot.CurrentTarget.x, pilot.CurrentTarget.y, pilot.HazardBend, pilot.CurrentAim.x, pilot.CurrentAim.y, bot.Boat.HeelDeg));
            }

            if (e2.Finished || race.RaceClock > timeLimit)
            {
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "BOTTEST {0} {1} bot={2} delay={3} contacts={4} aground={5} whirlpool={6:F1}s touches={7}",
                    e2.Finished ? "FINISHED" : "TIMEOUT", RaceManager.FormatClock(e2.Finished ? e2.FinishTime : race.RaceClock),
                    boot.botDifficulty, delay, contacts, groundings, whirlTime, e2.MarkTouches));
                RaceTest.WriteChart(race, boot.Islands,
                    Path.Combine(OutDir, "chart-" + ArgString("-bottest-tag", "") + boot.botDifficulty + "-" + delay.ToString("F0", CultureInfo.InvariantCulture) + ".png"), track, 40f);
                Finish(e2.Finished ? 0 : 2);
            }
        }

        // the player's boat: out of the way, frozen
        static void Park(GameBootstrap boot)
        {
            foreach (Racer r in boot.Racers)
            {
                if (r.IsBot) continue;
                r.Boat.Body.isKinematic = true;
                r.Boat.transform.position = new Vector3(-150f, 0f, 200f);
                r.Boat.Body.position = r.Boat.transform.position;
                r.Boat.ControlSource = null;
            }
        }

        static void OnHit(RaceManager race, Collision c)
        {
            Transform o = c.collider.transform;
            string name = o.name;
            for (Transform a = o.parent; a != null; a = a.parent)
                if (a.name == "Hazards") { name = o.root == o ? name : (o.parent.name + "/" + name); break; }
            if (o.GetComponentInParent<Sailboat>() != null) name = "boat " + o.GetComponentInParent<Sailboat>().name;
            contacts++;
            Vector3 p = c.contactCount > 0 ? c.GetContact(0).point : o.position;
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "BOTTEST HIT {0} {1} at ({2:F0},{3:F0}) rel={4:F1}",
                RaceManager.FormatClock(race.RaceClock), name, p.x, p.z, c.relativeVelocity.magnitude));
        }

        static string ArgString(string name, string def)
        {
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return def;
        }

        static float ArgFloat(string name, float def)
        {
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return float.Parse(args[i + 1], CultureInfo.InvariantCulture);
            return def;
        }

        static void Finish(int code)
        {
            SessionState.SetBool(ActiveKey, false);
            EditorApplication.Exit(code);
        }
    }
}
