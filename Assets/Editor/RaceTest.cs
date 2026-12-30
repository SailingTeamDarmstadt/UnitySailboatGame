using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SailSim.EditorTools
{
    /// <summary>
    /// Headless race check: the <see cref="CourseAutopilot"/> sails the race map's course
    /// ("RACE ..." / "RACETEST ..." log lines), a chart of the map with the boat's track is
    /// written to Logs/Race/chart.png and camera frames to Logs/Race/. Run with
    /// Unity -batchmode -projectPath . -executeMethod SailSim.EditorTools.RaceTest.Run
    /// (no -quit; the test exits the editor itself).
    /// </summary>
    [InitializeOnLoad]
    public static class RaceTest
    {
        const string ActiveKey = "SailSim.RaceTest.Active";
        const string OutDir = "Logs/Race";
        const float TimeLimit = 3600f;

        static bool started;
        static CourseAutopilot pilot;
        static float nextLog;
        static float nextShot;
        static float lastAground = -999f;
        static int shots;
        static readonly List<Vector2> track = new List<Vector2>();

        static RaceTest()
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
                Debug.Log("RACETEST no race on this map");
                Finish(1);
                return;
            }
            var env = boot.Env;
            float t = env.Environment.SimTime;

            if (!started)
            {
                started = true;
                Directory.CreateDirectory(OutDir);
                Time.timeScale = 8f;
                pilot = new CourseAutopilot(boot.Boat, boot.PlayerEntrant, race);
                boot.Boat.ControlSource = pilot;
                race.WaypointPassed += (e, i) => Shot("pass-" + i + "-" + Slug(race.GetWaypoint(i).label));
                LogLegDepths(race, boot.Islands);
                Shot("start");
            }

            var o = env.GetObservation();
            var e2 = boot.PlayerEntrant;
            if (track.Count == 0 || (track[track.Count - 1] - new Vector2(o.position.x, o.position.z)).sqrMagnitude > 25f)
                track.Add(new Vector2(o.position.x, o.position.z));

            if (o.waterDepth < 1.7f && t - lastAground > 10f)
            {
                lastAground = t;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "RACETEST AGROUND t={0:F0} pos=({1:F0},{2:F0}) depth={3:F1} leg={4}",
                    t, o.position.x, o.position.z, o.waterDepth, e2.NextWaypoint));
            }

            if (t >= nextLog)
            {
                nextLog += 15f;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "RACETEST t={0:F0} clock={1} wp={2} target=({3:F0},{4:F0}) pos=({5:F0},{6:F0}) hdg={7:F0} want={8:F0} kn={9:F2} heel={10:F1} depth={11:F1} dist={12:F0} ocs={13}",
                    t, RaceManager.FormatClock(o.raceClock), o.nextWaypoint, pilot.CurrentTarget.x, pilot.CurrentTarget.y,
                    o.position.x, o.position.z, o.headingDeg, pilot.DesiredHeading, o.speedMps * 1.94384f, o.heelDeg,
                    o.waterDepth, o.nextWaypointDistance, o.overEarly));
            }
            if (t >= nextShot)
            {
                nextShot += 240f;
                if (t > 1f) Shot("t" + Mathf.RoundToInt(t));
            }

            if (e2.Finished || t > TimeLimit)
            {
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "RACETEST {0} clock={1} touches={2}",
                    e2.Finished ? "FINISHED" : "TIMEOUT", RaceManager.FormatClock(e2.Finished ? e2.FinishTime : o.raceClock), e2.MarkTouches));
                WriteChart(race, boot.Islands, Path.Combine(OutDir, "chart.png"), track);
                MarkShots(race);
                Finish(e2.Finished ? 0 : 2);
            }
        }

        static void Finish(int code)
        {
            SessionState.SetBool(ActiveKey, false);
            EditorApplication.Exit(code);
        }

        static string Slug(string s)
        {
            return s.ToLowerInvariant().Replace(' ', '-');
        }

        static void Shot(string name)
        {
            var boot = GameBootstrap.Instance;
            var frame = boot.Env.CaptureFrame(960, 540);
            if (frame != null)
                File.WriteAllBytes(Path.Combine(OutDir, (shots++).ToString("00") + "-" + name + ".png"), frame.EncodeToPNG());
        }

        // Close-up of one mark of each kind (the chase camera only moves in LateUpdate).
        static void MarkShots(RaceManager race)
        {
            var cam = Camera.main;
            var seen = new HashSet<MarkKind>();
            foreach (var m in race.Marks)
            {
                if (!seen.Add(m.kind)) continue;
                Vector3 a = m.transform.position;
                float dist = m.kind == MarkKind.CommitteeBoat ? 28f : 14f;
                cam.transform.position = a + new Vector3(dist * 0.7f, 3.5f, -dist * 0.7f);
                cam.transform.LookAt(a + Vector3.up * 1.8f);
                Shot("mark-" + m.kind);
            }
        }

        // Minimum depth along each leg's straight line (via points included).
        internal static void LogLegDepths(RaceManager race, IslandManager islands)
        {
            foreach (var m in race.Marks)
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "RACETEST mark {0} ({1}) at ({2:F0},{3:F0}) depth {4:F1} m",
                    m.id, m.kind, m.anchor.x, m.anchor.y, islands.GetWaterDepth(new Vector3(m.anchor.x, 0f, m.anchor.y))));
            for (int i = 1; i < race.WaypointCount; i++)
            {
                var pts = new List<Vector2> { race.WaypointPoint(i - 1) };
                var wp = race.GetWaypoint(i);
                if (wp.autopilotVia != null) pts.AddRange(wp.autopilotVia);
                pts.Add(race.WaypointPoint(i));
                float minDepth = float.MaxValue;
                Vector2 at = Vector2.zero;
                float length = 0f;
                for (int k = 0; k + 1 < pts.Count; k++)
                {
                    float len = (pts[k + 1] - pts[k]).magnitude;
                    length += len;
                    int steps = Mathf.CeilToInt(len / 5f);
                    for (int s = 0; s <= steps; s++)
                    {
                        Vector2 p = Vector2.Lerp(pts[k], pts[k + 1], s / (float)steps);
                        float d = islands.GetWaterDepth(new Vector3(p.x, 0f, p.y));
                        if (d < minDepth) { minDepth = d; at = p; }
                    }
                }
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "RACETEST leg {0} -> {1}: {2:F0} m, min depth {3:F1} m at ({4:F0},{5:F0})",
                    i, wp.label, length, minDepth, at.x, at.y));
            }
        }

        /// <summary>Chart of the course (islands, legs, hazards) with a boat track in red.</summary>
        internal static void WriteChart(RaceManager race, IslandManager islands, string path, List<Vector2> track, float margin = 350f)
        {
            const int n = 1024;
            Rect b = race.CourseBounds();
            Vector2 c = b.center;
            float ext = Mathf.Max(b.width, b.height) * 0.5f + margin;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            var px = new Color[n * n];
            for (int j = 0; j < n; j++)
            {
                for (int i = 0; i < n; i++)
                {
                    float x = c.x - ext + (i + 0.5f) / n * 2f * ext;
                    float z = c.y - ext + (j + 0.5f) / n * 2f * ext;
                    float h = islands.GetTerrainHeight(new Vector3(x, 0f, z));
                    Color col;
                    if (h < -3f) col = Color.Lerp(new Color(0.3f, 0.58f, 0.7f), new Color(0.1f, 0.24f, 0.42f), Mathf.Clamp01((-h - 3f) / 10f));
                    else if (h < -1.5f) col = new Color(0.45f, 0.7f, 0.75f);
                    else if (h < 0f) col = new Color(0.6f, 0.75f, 0.7f);
                    else if (h < 1.5f) col = new Color(0.86f, 0.79f, 0.56f);
                    else col = Color.Lerp(new Color(0.33f, 0.55f, 0.27f), new Color(0.55f, 0.53f, 0.5f), Mathf.Clamp01(h / 50f));
                    // 100 m grid
                    if (Mathf.Abs(Mathf.Repeat(x, 100f)) < ext / n * 1.1f || Mathf.Abs(Mathf.Repeat(z, 100f)) < ext / n * 1.1f)
                        col = Color.Lerp(col, Color.white, 0.12f);
                    px[j * n + i] = col;
                }
            }
            System.Func<Vector2, Vector2Int> toPx = p => new Vector2Int(
                Mathf.RoundToInt((p.x - c.x + ext) / (2f * ext) * n), Mathf.RoundToInt((p.y - c.y + ext) / (2f * ext) * n));

            for (int i = 0; i + 1 < race.WaypointCount; i++)
            {
                var pts = new List<Vector2> { race.WaypointPoint(i) };
                var wp = race.GetWaypoint(i + 1);
                if (wp.autopilotVia != null) pts.AddRange(wp.autopilotVia);
                pts.Add(race.WaypointPoint(i + 1));
                for (int k = 0; k + 1 < pts.Count; k++)
                    Line(px, n, toPx(pts[k]), toPx(pts[k + 1]), new Color(1f, 1f, 1f, 1f), 0.5f);
            }
            DrawHazards(race, px, n, toPx, 2f * ext / n);
            for (int i = 0; i + 1 < track.Count; i++)
                Line(px, n, toPx(track[i]), toPx(track[i + 1]), new Color(0.9f, 0.1f, 0.1f), 1f);
            foreach (var m in race.Marks)
            {
                Color col;
                switch (m.kind)
                {
                    case MarkKind.CourseMark: col = Color.yellow; break;
                    case MarkKind.PortHand: col = Color.red; break;
                    case MarkKind.StarboardHand: col = Color.green; break;
                    case MarkKind.IsolatedDanger: col = Color.black; break;
                    default: col = new Color(1f, 0.5f, 0f); break;
                }
                Dot(px, n, toPx(m.anchor), 5, Color.black);
                Dot(px, n, toPx(m.anchor), 4, col);
            }
            tex.SetPixels(px);
            tex.Apply(false);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "RACETEST chart {0}: {1:F0} m across, centre ({2:F0},{3:F0}), 100 m grid", path, 2f * ext, c.x, c.y));
        }

        // rocks (dark grey), barrels (brown), whirlpools (purple ring), whale circles (blue ring),
        // motorboat routes (orange), boosts (cyan), gusts / calms (dark / pale ring)
        static void DrawHazards(RaceManager race, Color[] px, int n, System.Func<Vector2, Vector2Int> toPx, float mPerPx)
        {
            RaceMapDefinition map = race.Map;
            if (map.landmarks != null)
                foreach (LandmarkSpec s in map.landmarks)
                    foreach (LandmarkPart p in s.parts)
                    {
                        Vector2[] o = LandmarkBuilder.Outline(p);
                        for (int i = 0; i < o.Length; i++)
                            Line(px, n, toPx(o[i]), toPx(o[(i + 1) % o.Length]), p.solid ? new Color(0.5f, 0.1f, 0.5f) : new Color(0.35f, 0.2f, 0.15f), 0.9f);
                    }
            if (map.windPatches != null)
                foreach (var w in map.windPatches)
                    Ring(px, n, toPx(w.center), w.radius / mPerPx, w.factor > 1f ? new Color(0.1f, 0.2f, 0.35f) : new Color(0.85f, 0.95f, 1f));
            if (map.whirlpools != null)
                foreach (var w in map.whirlpools) Ring(px, n, toPx(w.center), w.radius / mPerPx, new Color(0.6f, 0.2f, 0.8f));
            if (map.whales != null)
                foreach (var w in map.whales) Ring(px, n, toPx(w.center), Mathf.Max(2f, w.loopRadius / mPerPx), new Color(0.2f, 0.3f, 1f));
            if (map.npcRoutes != null)
                foreach (var r in map.npcRoutes) Line(px, n, toPx(r.a), toPx(r.b), new Color(1f, 0.55f, 0f), 0.8f);
            foreach (Vector3 r in race.Rocks) Dot(px, n, toPx(new Vector2(r.x, r.y)), Mathf.Max(1, Mathf.RoundToInt(r.z / mPerPx)), new Color(0.2f, 0.2f, 0.2f));
            foreach (FloatingBarrel b in race.Barrels) if (b != null) Dot(px, n, toPx(b.anchor), 1, new Color(0.5f, 0.25f, 0.1f));
            foreach (BoostPickup b in race.BoostPickups) if (b != null) Dot(px, n, toPx(b.position), 2, Color.cyan);
        }

        static void Ring(Color[] px, int n, Vector2Int c, float r, Color col)
        {
            int steps = Mathf.Max(16, Mathf.RoundToInt(r * 7f));
            for (int s = 0; s < steps; s++)
            {
                float a = s * 2f * Mathf.PI / steps;
                int x = c.x + Mathf.RoundToInt(Mathf.Cos(a) * r), y = c.y + Mathf.RoundToInt(Mathf.Sin(a) * r);
                if (x < 0 || y < 0 || x >= n || y >= n) continue;
                px[y * n + x] = col;
            }
        }

        static void Line(Color[] px, int n, Vector2Int a, Vector2Int b, Color col, float alpha)
        {
            int steps = Mathf.Max(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y), 1);
            for (int s = 0; s <= steps; s++)
            {
                int x = Mathf.RoundToInt(Mathf.Lerp(a.x, b.x, s / (float)steps));
                int y = Mathf.RoundToInt(Mathf.Lerp(a.y, b.y, s / (float)steps));
                if (x < 0 || y < 0 || x >= n || y >= n) continue;
                px[y * n + x] = Color.Lerp(px[y * n + x], col, alpha);
            }
        }

        static void Dot(Color[] px, int n, Vector2Int c, int r, Color col)
        {
            for (int y = -r; y <= r; y++)
                for (int x = -r; x <= r; x++)
                {
                    if (x * x + y * y > r * r) continue;
                    int xx = c.x + x, yy = c.y + y;
                    if (xx < 0 || yy < 0 || xx >= n || yy >= n) continue;
                    px[yy * n + xx] = col;
                }
        }
    }
}
