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
    /// Batch check of <see cref="MapGenerator"/> (edit mode, no scene): generates many seeds per setting, checks each map
    /// is deterministic and passes <see cref="MapGenerator.Check"/>, and logs attempts, time and contents ("MAPGEN ..."
    /// lines). Draws a chart of the first maps of each setting to Logs/MapGen/ (land, shallows, buoys, landmarks, start).
    /// Also checks the hand-made maps and prints a hash of their terrain, to show a change leaves them as they were.
    ///
    ///   Unity -batchmode -quit -projectPath . -executeMethod SailSim.EditorTools.MapGenTest.Run \
    ///     [-mapgen-count 50] [-mapgen-charts 4] [-mapgen-setting open|lake|river|coast] [-mapgen-area 1000] [-mapgen-islands 0.5] \
    ///     [-mapgen-landmarks 0.5] [-mapgen-shoals 0.5] [-mapgen-navmarks 0.5] -logFile mapgen.log
    ///   grep '^MAPGEN' mapgen.log
    /// </summary>
    public static class MapGenTest
    {
        const string OutDir = "Logs/MapGen";

        [MenuItem("SailSim/Generate Test Maps")]
        public static void Menu() { Execute(false); }

        public static void Run() { Execute(true); }

        static void Execute(bool batch)
        {
            int count = (int)Arg("-mapgen-count", 50);
            int charts = (int)Arg("-mapgen-charts", 4);
            MapSetting[] settings = { MapSetting.Open, MapSetting.Lake, MapSetting.River, MapSetting.Coast };
            string settingName = StrArg("-mapgen-setting");
            if (settingName != null)
            {
                MapSetting only;
                if (MapGenParams.TryParseSetting(settingName, out only)) settings = new[] { only };
                else Log("unknown setting '" + settingName + "', using all");
            }
            Directory.CreateDirectory(OutDir);
            int failures = 0;

            foreach (var pair in new[] { new { name = "sprint", map = RaceMaps.Sprint() }, new { name = "archipelago", map = RaceMaps.Archipelago() },
                                          new { name = "harbour", map = RaceMaps.Harbour() } })
            {
                string why = MapGenerator.Check(pair.map);
                if (why != null) failures++;
                Log("handmade " + pair.name + " check=" + (why ?? "ok") + " terrain=" + TerrainHash(pair.map));
            }

            foreach (MapSetting setting in settings)
            {
                string name = MapGenParams.SettingName(setting);
                var p = new MapGenParams
                {
                    setting = setting, areaSize = Arg("-mapgen-area", 1000f), islands = Arg("-mapgen-islands", 0.5f), landmarks = Arg("-mapgen-landmarks", 0.5f),
                    shoals = Arg("-mapgen-shoals", 0.5f), navMarks = Arg("-mapgen-navmarks", 0.5f),
                };
                double totalMs = 0, maxMs = 0;
                var big = new int[6];          // bridges, turbines, ships: in the map area, outside it
                int totalAttempts = 0, maxAttempts = 0, fallbacks = 0, islands = 0, landmarks = 0, buoys = 0, shoals = 0, features = 0;
                for (int seed = 0; seed < count; seed++)
                {
                    var sw = Stopwatch.StartNew();
                    int attempts;
                    RaceMapDefinition m = MapGenerator.Generate(seed, p, out attempts);
                    double ms = sw.Elapsed.TotalMilliseconds;
                    totalMs += ms; maxMs = Math.Max(maxMs, ms);
                    totalAttempts += attempts; maxAttempts = Math.Max(maxAttempts, attempts);
                    if (attempts > MapGenerator.MaxAttempts) fallbacks++;
                    islands += m.islands.Length; landmarks += m.landmarks.Length; buoys += m.marks.Length; features += m.features.Length;
                    foreach (MapFeatureSpec f in m.features) if (f.kind == "shoal") shoals++;
                    foreach (LandmarkSpec l in m.landmarks)
                    {
                        int far = l.kind == LandmarkKind.Bridge ? 0 : l.kind == LandmarkKind.WindTurbine ? 1 : l.kind == LandmarkKind.CargoShip ? 2 : -1;
                        if (far >= 0) big[2 * far + (m.Area.Contains(l.Position) ? 0 : 1)]++;
                    }

                    bool same = JsonUtility.ToJson(m) == JsonUtility.ToJson(MapGenerator.Generate(seed, p));
                    string why = MapGenerator.Check(m) ?? Contents(m);
                    bool bad = !same || why != null;
                    if (bad) failures++;
                    if (bad || seed < charts)
                        Log(string.Format(CultureInfo.InvariantCulture, "map {0} seed={1} attempts={2} ms={3:0} deterministic={4} check={5} | {6}",
                            name, seed, attempts, ms, same, why ?? "ok", m.description));
                    if (seed < charts)
                    {
                        Chart(m, Path.Combine(OutDir, name + "_" + seed + ".png"));
                        foreach (MapFeatureSpec f in m.features) Log("  feature " + name + " seed=" + seed + " " + f.kind + ": " + f.description);
                    }
                }
                Log(string.Format(CultureInfo.InvariantCulture,
                    "summary {0}: {1} maps, attempts mean {2:0.0} max {3}, fallbacks {4}, ms mean {5:0} max {6:0}, per map: islands {7:0.0}, landmarks {8:0.0}, buoys {9:0.0}, shoals {10:0.0}, features {11:0.0}",
                    name, count, totalAttempts / (double)count, maxAttempts, fallbacks, totalMs / count, maxMs,
                    islands / (double)count, landmarks / (double)count, buoys / (double)count, shoals / (double)count, features / (double)count));
                Log(string.Format("big {0}: in the area / outside: bridges {1}/{2}, turbines {3}/{4}, ships {5}/{6}", name, big[0], big[1], big[2], big[3], big[4], big[5]));
            }
            if (breakwaters[1] > 0) failures++;
            Log(string.Format("breakwater lights: {0} right, {1} wrong, {2} land about equal on both sides", breakwaters[0], breakwaters[1], breakwaters[2]));
            Log(failures == 0 ? "PASS" : "FAIL " + failures + " maps");
            if (batch) EditorApplication.Exit(failures == 0 ? 0 : 1);
        }

        static readonly int[] breakwaters = new int[3];   // light the right colour for its side, wrong, land about equal on both sides

        /// <summary>What a generated map must hold to: buoys in the area with ids of their own, features recorded and told apart.</summary>
        static string Contents(RaceMapDefinition m)
        {
            var ids = new System.Collections.Generic.HashSet<string>();
            foreach (MarkSpec k in m.marks)
            {
                if (!ids.Add(k.id)) return "buoy id " + k.id + " twice";
                if (k.kind == MarkKind.PortHand && k.look.colors[0] != "red") return k.id + ": a port hand mark that is not red (IALA region A)";
                if (k.kind == MarkKind.StarboardHand && k.look.colors[0] != "green") return k.id + ": a starboard hand mark that is not green (IALA region A)";
                if (!m.Area.Contains(k.Position)) return "buoy " + k.id + " outside the map area";
            }
            if (m.course.Length > 0) return "has a course";
            IslandManager.Field field = null;
            foreach (LandmarkSpec l in m.landmarks)
            {
                if (l.kind == LandmarkKind.Breakwater)
                {
                    // the land on both sides of the line from its foot to the light, on the finished terrain
                    if (field == null) field = new IslandManager.Field(m.islands, m.seabedDepth, m.land);
                    LandmarkPart first = l.parts[3];
                    Vector2 foot = first.Position - MapGenerator.Dir(first.heading) * (0.5f * first.length - 4f), tip = l.parts[2].Position;
                    Vector2 u = (tip - foot).normalized, r = MapGenerator.RightOf(u);
                    float len = (tip - foot).magnitude;
                    int right = 0, left = 0;
                    for (float y = 3f; y <= len + 20f; y += 6f)
                        for (float x = 3f; x <= 200f; x += 6f)
                        {
                            Vector2 a = foot + u * y + r * x, b = foot + u * y - r * x;
                            if (field.Height(a.x, a.y) > 0f) right++;
                            if (field.Height(b.x, b.y) > 0f) left++;
                        }
                    bool unclear = Mathf.Abs(right - left) < 5 + 0.1f * (right + left);
                    breakwaters[unclear ? 2 : (right > left) == l.description.Contains("green") ? 0 : 1]++;
                }
                if (l.kind != LandmarkKind.Bridge) continue;
                foreach (LandmarkPart p in l.parts)
                    if (p.type == 0 && p.y - 1.6f < BoatGeometry.MastTopY + 2f) return l.id + " is too low for a mast";
            }
            if (m.setting != "open" && m.features.Length == 0) return "no features";
            var words = new System.Collections.Generic.HashSet<string>();
            foreach (MapFeatureSpec f in m.features) if (!words.Add(f.description)) return "two features are '" + f.description + "'";
            return null;
        }

        /// <summary>A hash of a map's terrain heights, bit for bit, on a 4 m grid over 2.4 km.</summary>
        static string TerrainHash(RaceMapDefinition m)
        {
            var field = new IslandManager.Field(m.islands, m.seabedDepth, m.land);
            var bytes = new System.Collections.Generic.List<byte>();
            for (float z = -1200f; z <= 1200f; z += 4f)
                for (float x = -1200f; x <= 1200f; x += 4f) bytes.AddRange(BitConverter.GetBytes(field.Height(x, z)));
            using (var sha = System.Security.Cryptography.SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes.ToArray())).Replace("-", "").Substring(0, 12);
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

        /// <summary>Top-down chart, north up, of the map area (outlined) and 250 m round it.</summary>
        static void Chart(RaceMapDefinition m, string path)
        {
            const float margin = 250f, mpp = 2f;
            Rect area = m.Area;
            float x0 = area.xMin - margin, z0 = area.yMin - margin, x1 = area.xMax + margin, z1 = area.yMax + margin;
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
            Vector2 c0 = area.min, c2 = area.max, c1 = new Vector2(c2.x, c0.y), c3 = new Vector2(c0.x, c2.y);
            foreach (var e in new[] { new[] { c0, c1 }, new[] { c1, c2 }, new[] { c2, c3 }, new[] { c3, c0 } }) Line(tex, P(e[0]), P(e[1]), Color.white);
            foreach (LandmarkSpec l in m.landmarks) Circle(tex, P(l.Position), Mathf.Max(3f, l.radius / sx), new Color(0.5f, 0.1f, 0.5f), false);
            foreach (MarkSpec mk in m.marks)
                Circle(tex, P(mk.Position), 3f, mk.look != null && mk.look.colors[0] == "green" ? new Color(0f, 0.7f, 0.2f) : mk.look != null && mk.look.colors[0] == "red" ? Color.red
                    : mk.kind == MarkKind.Mooring ? Color.white : Color.yellow, true);
            foreach (Vector2 s in m.startSlots) Circle(tex, P(s), 1.5f, Color.black, true);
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
