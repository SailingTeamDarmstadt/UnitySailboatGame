using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SailSim.EditorTools
{
    /// <summary>
    /// Batch check of <see cref="MapGenerator"/> (edit mode, no scene): generates many seeds per template,
    /// checks each map is deterministic and passes <see cref="MapGenerator.Check"/>, and logs attempts,
    /// time and contents ("MAPGEN ..." lines). Draws a chart of the first maps of each template to
    /// Logs/MapGen/ (land, shallows, course, hazards). Also checks the hand-made maps pass the same check.
    ///
    ///   Unity -batchmode -quit -projectPath . -executeMethod SailSim.EditorTools.MapGenTest.Run \
    ///     [-mapgen-count 50] [-mapgen-charts 4] [-mapgen-setting open|lake|river|coast] [-mapgen-islands 0.5] [-mapgen-hazards 0.5] -logFile mapgen.log
    ///   grep '^MAPGEN' mapgen.log
    /// </summary>
    public static class MapGenTest
    {
        const string OutDir = "Logs/MapGen";

        [MenuItem("SailSim/Generate Test Maps")]
        public static void Menu() { Execute(false); }

        public static void Run() { Execute(true); }

        /// <summary>
        /// One hash per map (4 templates x count seeds x the given densities, no hazards) to Logs/MapGen/fingerprint.txt:
        /// compare two runs to prove a change leaves existing maps as they were.
        ///   Unity -batchmode -quit -projectPath . -executeMethod SailSim.EditorTools.MapGenTest.Fingerprint [-mapgen-count 100] [-mapgen-variety 0]
        /// </summary>
        public static void Fingerprint()
        {
            int count = (int)Arg("-mapgen-count", 100);
            float variety = Arg("-mapgen-variety", 0f);
            float looks = Arg("-mapgen-looks", 0f);
            Directory.CreateDirectory(OutDir);
            var sb = new System.Text.StringBuilder();
            CourseTemplate[] templates = { CourseTemplate.WindwardLeeward, CourseTemplate.Triangle, CourseTemplate.Slalom, CourseTemplate.Random };
            foreach (float islands in new[] { 0.5f, 0.75f, 1f })
                foreach (CourseTemplate t in templates)
                    for (int seed = 0; seed < count; seed++)
                    {
                        var p = new MapGenParams { template = t, islands = islands, variety = variety, looks = looks, hazards = 0f };
                        // the islands' newer fields at their defaults (warp 0, kind Classic, lookSeed 0) and an empty land are left out,
                        // so maps compare by their old values
                        RaceMapDefinition gm = MapGenerator.Generate(seed, p);
                        string json = JsonUtility.ToJson(gm).Replace(",\"warp\":0.0", "").Replace(",\"kind\":0,\"lookSeed\":0", "");
                        if (gm.land == null || (gm.land.basins.Length == 0 && gm.land.channels.Length == 0 && gm.land.seas.Length == 0))
                            json = System.Text.RegularExpressions.Regex.Replace(json, ",\"land\":\\{.*\"seas\":\\[\\]\\}", "");
                        using (var sha = System.Security.Cryptography.SHA1.Create())
                            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} {3}", islands, MapGenParams.TemplateName(t), seed,
                                BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(json))).Replace("-", "")));
                    }
            string path = Path.Combine(OutDir, "fingerprint.txt");
            File.WriteAllText(path, sb.ToString());
            Log("fingerprint " + path + " maps=" + (3 * templates.Length * count));
        }

        static void Execute(bool batch)
        {
            int count = (int)Arg("-mapgen-count", 50);
            int charts = (int)Arg("-mapgen-charts", 4);
            float islands = Arg("-mapgen-islands", 0.5f);
            float variety = Arg("-mapgen-variety", 0f);
            float looks = Arg("-mapgen-looks", 0f);
            float hazards = Arg("-mapgen-hazards", 0.5f);
            MapSetting setting = MapSetting.Open;
            string settingName = StrArg("-mapgen-setting");
            if (settingName != null && !MapGenParams.TryParseSetting(settingName, out setting)) Log("unknown setting '" + settingName + "', using open");
            string tag = setting == MapSetting.Open ? "" : MapGenParams.SettingName(setting) + "_";
            Directory.CreateDirectory(OutDir);
            int failures = 0;

            foreach (var pair in new[] { new { name = "sprint", map = RaceMaps.Sprint() }, new { name = "archipelago", map = RaceMaps.Archipelago() } })
            {
                string why = MapGenerator.Check(pair.map);
                Log("handmade " + pair.name + " check=" + (why ?? "ok"));
            }

            CourseTemplate[] templates = { CourseTemplate.WindwardLeeward, CourseTemplate.Triangle, CourseTemplate.Slalom, CourseTemplate.Random };
            foreach (CourseTemplate t in templates)
            {
                var p = new MapGenParams { template = t, setting = setting, islands = islands, variety = variety, looks = looks, hazards = hazards };
                double totalMs = 0, maxMs = 0;
                int totalAttempts = 0, maxAttempts = 0, fallbacks = 0, islandsSum = 0, hazardsSum = 0;
                for (int seed = 0; seed < count; seed++)
                {
                    var sw = Stopwatch.StartNew();
                    int attempts;
                    RaceMapDefinition m = MapGenerator.Generate(seed, p, out attempts);
                    double ms = sw.Elapsed.TotalMilliseconds;
                    totalMs += ms; maxMs = Math.Max(maxMs, ms);
                    totalAttempts += attempts; maxAttempts = Math.Max(maxAttempts, attempts);
                    if (attempts > MapGenerator.MaxAttempts) fallbacks++;
                    islandsSum += m.islands.Length;
                    int nHaz = m.barrelFields.Length + m.rockClusters.Length + m.whirlpools.Length + m.whales.Length
                        + m.boostPickups.Length + m.npcRoutes.Length + m.windPatches.Length;
                    hazardsSum += nHaz;

                    string a = JsonUtility.ToJson(m);
                    string b = JsonUtility.ToJson(MapGenerator.Generate(seed, p));
                    string why = MapGenerator.Check(m);
                    bool bad = a != b || why != null;
                    if (bad) failures++;
                    if (bad || seed < charts)
                        Log(string.Format(CultureInfo.InvariantCulture,
                            "map {0} seed={1} attempts={2} ms={3:0} islands={4} hazards={5} deterministic={6} check={7} | {8}",
                            MapGenParams.TemplateName(t), seed, attempts, ms, m.islands.Length, nHaz, a == b, why ?? "ok", m.description));
                    if (seed < charts) Chart(m, Path.Combine(OutDir, tag + MapGenParams.TemplateName(t) + "_" + seed + ".png"));
                    if (seed < charts && looks > 0f)
                        foreach (IslandSpec s in m.islands)
                            Log(string.Format(CultureInfo.InvariantCulture, "  island {0} {1} seed={2} kind={3} x={4:0} z={5:0} r={6:0} h={7:0.#} stretch={8:0.0}",
                                MapGenParams.TemplateName(t), s.name, seed, s.kind, s.x, s.z, s.radius, s.height, s.stretch));
                    if (seed == 0)
                    {
                        foreach (string step in CourseInstruction.Steps(m)) Log("  step: " + step);
                        for (int k = 1; k <= 2; k++) Log("  paraphrase " + k + ": " + CourseInstruction.Text(m, k));
                    }
                }
                Log(string.Format(CultureInfo.InvariantCulture,
                    "summary {0}: {1} maps, attempts mean {2:0.0} max {3}, open-water fallbacks {4}, ms mean {5:0} max {6:0}, islands mean {7:0.0}, hazards mean {8:0.0}",
                    MapGenParams.TemplateName(t), count, totalAttempts / (double)count, maxAttempts, fallbacks,
                    totalMs / count, maxMs, islandsSum / (double)count, hazardsSum / (double)count));
            }
            Log(failures == 0 ? "PASS" : "FAIL " + failures + " maps");
            if (batch) EditorApplication.Exit(failures == 0 ? 0 : 1);
        }

        static void Log(string s) { Debug.Log("MAPGEN " + s); }

        static string StrArg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return null;
        }

        static float Arg(string name, float def)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                float v;
                if (args[i] == name && float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            }
            return def;
        }

        // ------------------------------------------------------------------ chart

        /// <summary>Top-down chart, north up, 2 m per pixel round the course: land, shallows, the course, hazards.</summary>
        static void Chart(RaceMapDefinition m, string path)
        {
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
            foreach (MarkSpec mk in m.marks) { x0 = Mathf.Min(x0, mk.x); x1 = Mathf.Max(x1, mk.x); z0 = Mathf.Min(z0, mk.z); z1 = Mathf.Max(z1, mk.z); }
            foreach (Vector2 s in m.startSlots) { x0 = Mathf.Min(x0, s.x); x1 = Mathf.Max(x1, s.x); z0 = Mathf.Min(z0, s.y); z1 = Mathf.Max(z1, s.y); }
            const float margin = 250f, mpp = 2f;
            x0 -= margin; z0 -= margin; x1 += margin; z1 += margin;
            int w = Mathf.Min(1400, Mathf.CeilToInt((x1 - x0) / mpp)), h = Mathf.Min(1400, Mathf.CeilToInt((z1 - z0) / mpp));
            float sx = (x1 - x0) / w, sz = (z1 - z0) / h;
            var field = new IslandManager.Field(m.islands, m.seabedDepth, m.land);
            var px = new Color32[w * h];
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    float y = field.Height(x0 + (i + 0.5f) * sx, z0 + (j + 0.5f) * sz);
                    Color c;
                    if (y > 0f) c = Color.Lerp(new Color(0.55f, 0.6f, 0.35f), new Color(0.85f, 0.85f, 0.8f), Mathf.Clamp01(y / 50f));
                    else if (y > -MapGenerator.Shallow) c = new Color(0.55f, 0.8f, 0.85f);
                    else c = Color.Lerp(new Color(0.35f, 0.6f, 0.8f), new Color(0.12f, 0.3f, 0.55f), Mathf.Clamp01(-y / m.seabedDepth));
                    px[j * w + i] = c;
                }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels32(px);
            Func<Vector2, Vector2> P = v => new Vector2((v.x - x0) / sx, (v.y - z0) / sz);

            // the river current: an arrow every 40 m, 25 m long per m/s, pointing down-stream
            for (float az = z0 + 20f; az < z1; az += 40f)
                for (float ax = x0 + 20f; ax < x1; ax += 40f)
                {
                    Vector2 cur = field.Current(ax, az);
                    if (cur.sqrMagnitude < 0.01f) continue;
                    Vector2 a0 = new Vector2(ax, az), a1 = a0 + cur * 25f;
                    Line(tex, P(a0), P(a1), new Color(0.75f, 0.95f, 1f));
                    Circle(tex, P(a1), 1.2f, new Color(0.75f, 0.95f, 1f), true);
                }
            foreach (WindPatchSpec wp in m.windPatches) Circle(tex, P(wp.center), wp.radius / sx, wp.factor > 1f ? new Color(0.1f, 0.15f, 0.35f) : new Color(0.8f, 0.9f, 0.95f), false);
            foreach (WhirlpoolSpec wh in m.whirlpools) Circle(tex, P(wh.center), wh.radius / sx, new Color(0.4f, 0.1f, 0.6f), false);
            foreach (BarrelFieldSpec b in m.barrelFields)
            {
                Vector2 al = MapGenerator.Dir(b.axisDeg), ac = MapGenerator.RightOf(al);
                Vector2 c = b.center;
                Vector2 p1 = c + al * b.depth * 0.5f + ac * b.across * 0.5f, p2 = c + al * b.depth * 0.5f - ac * b.across * 0.5f;
                Vector2 p3 = c - al * b.depth * 0.5f - ac * b.across * 0.5f, p4 = c - al * b.depth * 0.5f + ac * b.across * 0.5f;
                Color bc = new Color(0.9f, 0.4f, 0.1f);
                Line(tex, P(p1), P(p2), bc); Line(tex, P(p2), P(p3), bc); Line(tex, P(p3), P(p4), bc); Line(tex, P(p4), P(p1), bc);
            }
            foreach (RockClusterSpec r in m.rockClusters) Circle(tex, P(r.center), r.radius / sx, new Color(0.25f, 0.2f, 0.2f), true);
            foreach (WhaleSpec wh in m.whales) Circle(tex, P(wh.center), wh.loopRadius / sx, new Color(0.15f, 0.15f, 0.15f), false);
            foreach (BoostPickupSpec bp in m.boostPickups) Circle(tex, P(bp.position), 2f, new Color(0.2f, 1f, 0.3f), true);
            foreach (NpcRouteSpec n in m.npcRoutes) Line(tex, P(n.a), P(n.b), n.hull);

            // course: legs between waypoint centres, marks
            Vector2 prev = Vector2.zero;
            for (int i = 0; i < m.course.Length; i++)
            {
                CourseWaypoint wp = m.course[i];
                Vector2 a = m.FindMark(wp.markA).Position;
                Vector2 c = wp.IsLine ? 0.5f * (a + m.FindMark(wp.markB).Position) : a;
                if (wp.IsLine) Line(tex, P(a), P(m.FindMark(wp.markB).Position), Color.white);
                if (i > 0) Line(tex, P(prev), P(c), new Color(1f, 0.95f, 0.3f));
                prev = c;
            }
            foreach (MarkSpec mk in m.marks)
                Circle(tex, P(mk.Position), 3f, mk.kind == MarkKind.CommitteeBoat ? Color.white : mk.kind == MarkKind.CourseMark ? Color.yellow : new Color(1f, 0.5f, 0f), true);
            foreach (Vector2 s in m.startSlots) Circle(tex, P(s), 1.5f, Color.red, true);
            // wind arrow in the corner, pointing downwind
            Vector2 o = new Vector2(40f, h - 40f), d = -MapGenerator.Dir(m.designWindDeg);
            Line(tex, o - d * 25f, o + d * 25f, Color.white);
            Circle(tex, o + d * 25f, 3f, Color.white, true);

            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        static void Put(Texture2D t, int x, int y, Color c)
        {
            if (x >= 0 && y >= 0 && x < t.width && y < t.height) t.SetPixel(x, y, c);
        }

        static void Line(Texture2D t, Vector2 a, Vector2 b, Color c)
        {
            int n = Mathf.CeilToInt((b - a).magnitude) + 1;
            for (int s = 0; s <= n; s++)
            {
                Vector2 p = Vector2.Lerp(a, b, s / (float)n);
                Put(t, Mathf.RoundToInt(p.x), Mathf.RoundToInt(p.y), c);
                Put(t, Mathf.RoundToInt(p.x) + 1, Mathf.RoundToInt(p.y), c);
            }
        }

        static void Circle(Texture2D t, Vector2 c, float r, Color col, bool fill)
        {
            int ri = Mathf.CeilToInt(r) + 1;
            for (int dy = -ri; dy <= ri; dy++)
                for (int dx = -ri; dx <= ri; dx++)
                {
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (fill ? d <= r : Mathf.Abs(d - r) < 0.8f) Put(t, Mathf.RoundToInt(c.x) + dx, Mathf.RoundToInt(c.y) + dy, col);
                }
        }
    }
}
