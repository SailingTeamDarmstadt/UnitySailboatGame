using UnityEngine;

namespace SailSim
{
    // IMGUI heads-up display: boat telemetry, compass dial, minimap, race info and key help
    // (wind / wave settings are in the Esc PauseMenu).
    // H toggles the whole HUD. Draws inside the viewport of 'cam', so split screen gets one Hud per player.
    public class Hud : MonoBehaviour
    {
        public Sailboat boat;
        /// <summary>The view this HUD belongs to (null = Camera.main, full screen).</summary>
        public Camera cam;
        /// <summary>The player this HUD belongs to (colours, records); optional.</summary>
        public Racer racer;
        /// <summary>Split screen: no own minimap / key help; those are in the shared centre box.</summary>
        public bool splitScreen;
        /// <summary>Split screen: draw the divider and the shared centre box (minimap + keys for both players). Set on one HUD only.</summary>
        public bool drawSplitOverlay;
        public string helpText = HelpText;

        private const float Margin = 10f;
        private const float RowH = 20f;
        private const float LeftPanelW = 270f;
        private const float DialRadius = 72f;
        private const float MinimapSize = 240f;
        private const float SharedMinimapSize = 340f;
        private const int MinimapResolution = 160;
        private const string HelpText = "A/D rudder · W/S sail out/in · R reset · RMB orbit · scroll zoom · H hide HUD · Esc settings";

        private const string PadHelpText = "Gamepad: left stick rudder · LT/RT sail out/in · Y restart · View HUD · Menu settings";

        private bool visible = true;
        private bool hWasHeld;

        private GUIStyle labelStyle;
        private GUIStyle headerStyle;
        private GUIStyle alertStyle;
        private GUIStyle smallStyle;
        private GUIStyle centredStyle;
        private GUIStyle bannerStyle;
        private GUIStyle helpStyle;
        private GUIStyle tagStyle;
        private GUIStyle keyStyle;
        private GUIStyle keyHeaderStyle;
        private GUIStyle boostStyle;
        private bool stylesCreated;

        private Texture2D discTexture;
        private Texture2D minimapTexture;
        private float minimapSignature;
        private float minimapExtent = 500f;
        private Vector2 minimapCenter = Vector2.zero;
        private readonly Vector2[] trail = new Vector2[200];
        private int trailStart;
        private int trailCount;

        private void Update()
        {
            bool h = IsHKeyHeld();
            if (h && !hWasHeld) visible = !visible;
            hWasHeld = h;

            RecordTrail();
        }

        private void OnGUI()
        {
            if (!visible) return;
            GameBootstrap boot = GameBootstrap.Instance;
            if (boot != null && boot.Pause != null && boot.Pause.Paused) return;   // the pause menu has the screen

            EnsureStyles();

            Matrix4x4 savedMatrix = GUI.matrix;
            Color savedColor = GUI.color;


            // viewport in GUI pixels (origin top-left)
            Camera view = ViewCamera();
            Rect px = view != null ? view.pixelRect : new Rect(0f, 0f, Screen.width, Screen.height);
            Vector2 origin = new Vector2(px.x, Screen.height - px.yMax);

            float scale = HudScale(px);
            GUI.matrix = Matrix4x4.TRS(new Vector3(origin.x, origin.y, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));
            GUI.color = Color.white;

            float vw = px.width / scale;
            float vh = px.height / scale;

            if (boat != null)
            {
                DrawOpponentTags(view, px, scale, vw, vh);
                DrawNextMarkIndicator(view, px, scale, vw, vh);
                DrawTelemetry();
                if (!splitScreen) DrawMinimap(vw, vh);
                DrawRacePanel(vw);
                DrawRaceBanner(vw, vh);
                DrawBoost(vw);
            }

            if (!splitScreen) DrawHelp(vw, vh);
            if (drawSplitOverlay) DrawSplitOverlay(scale);

            GUI.matrix = savedMatrix;
            GUI.color = savedColor;
        }

        private void EnsureStyles()
        {
            if (stylesCreated) return;
            stylesCreated = true;

            labelStyle = new GUIStyle(GUI.skin.label);
            labelStyle.richText = true;
            SetTextColor(labelStyle, Color.white);

            headerStyle = new GUIStyle(GUI.skin.label);
            headerStyle.fontStyle = FontStyle.Bold;
            SetTextColor(headerStyle, Color.white);

            alertStyle = new GUIStyle(GUI.skin.label);
            alertStyle.fontStyle = FontStyle.Bold;
            SetTextColor(alertStyle, Color.red);


            smallStyle = new GUIStyle(GUI.skin.label);
            smallStyle.fontSize = 11;
            SetTextColor(smallStyle, new Color(1f, 1f, 1f, 0.85f));

            centredStyle = new GUIStyle(GUI.skin.label);
            centredStyle.alignment = TextAnchor.MiddleCenter;
            centredStyle.fontStyle = FontStyle.Bold;
            SetTextColor(centredStyle, Color.white);

            bannerStyle = new GUIStyle(GUI.skin.label);
            bannerStyle.alignment = TextAnchor.MiddleCenter;
            bannerStyle.fontStyle = FontStyle.Bold;
            bannerStyle.fontSize = 64;
            SetTextColor(bannerStyle, Color.white);

            helpStyle = new GUIStyle(labelStyle);
            helpStyle.wordWrap = true;

            tagStyle = new GUIStyle(centredStyle);
            tagStyle.fontSize = 13;

            keyStyle = new GUIStyle(labelStyle);
            keyStyle.fontSize = 15;

            keyHeaderStyle = new GUIStyle(headerStyle);
            keyHeaderStyle.fontSize = 16;

            boostStyle = new GUIStyle(centredStyle);
            boostStyle.fontSize = 26;
        }

        // GUI scale for a viewport: 1 up to 1080p, larger above; half-width views shrink so the panels still fit side by side.
        private float HudScale(Rect px)
        {
            float scale = Mathf.Max(1f, Screen.height / 1080f);
            const float minLayoutWidth = 900f;
            if (splitScreen && px.width / scale < minLayoutWidth) scale = Mathf.Max(0.5f, px.width / minLayoutWidth);
            return scale;
        }

        private Camera ViewCamera()
        {
            return cam != null ? cam : Camera.main;
        }

        private Color OwnColor()
        {
            return racer != null && racer.Livery != null ? racer.Livery.marker : Color.white;
        }

        // Vertical bar between the two views, from the top down to 'bottom' (screen pixels).
        private static void DrawSplitDivider(float bottom)
        {
            Matrix4x4 m = GUI.matrix;
            GUI.matrix = Matrix4x4.identity;
            GUI.color = new Color(0.05f, 0.05f, 0.08f, 1f);
            float w = Mathf.Max(3f, Screen.height / 360f);
            GUI.DrawTexture(new Rect(Screen.width * 0.5f - w * 0.5f, 0f, w, bottom), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.matrix = m;
        }

        private static void SetTextColor(GUIStyle s, Color c)
        {
            s.normal.textColor = c;
            s.hover.textColor = c;
            s.active.textColor = c;
            s.focused.textColor = c;
            s.onNormal.textColor = c;
            s.onHover.textColor = c;
            s.onActive.textColor = c;
            s.onFocused.textColor = c;
        }

        // Left panel: numeric telemetry on top, compass dial below.
        private void DrawTelemetry()
        {
            const int rows = 10;
            float x = Margin;
            float y = Margin;
            float textH = 12f + rows * RowH;
            float h = textH + DialRadius * 2f + 36f + 2f * RowH;
            DrawPanel(new Rect(x, y, LeftPanelW, h));

            float lx = x + 10f;
            float w = LeftPanelW - 20f;
            float ly = y + 6f;

            GUI.Label(new Rect(lx, ly, w, RowH), "Speed: " + boat.SpeedKnots.ToString("F1") + " kn", labelStyle); ly += RowH;
            GUI.Label(new Rect(lx, ly, w, RowH), "Heading: " + boat.HeadingDeg.ToString("F0") + "°", labelStyle); ly += RowH;
            GUI.Label(new Rect(lx, ly, w, RowH), "Heel: " + boat.HeelDeg.ToString("F1") + "°", labelStyle); ly += RowH;
            GUI.Label(new Rect(lx, ly, w, RowH), "App. wind: " + boat.ApparentWindSpeed.ToString("F1") + " m/s", labelStyle); ly += RowH;
            GUI.Label(new Rect(lx, ly, w, RowH), "App. wind angle: " + boat.ApparentWindAngleDeg.ToString("+0;-0;0") + "°", labelStyle); ly += RowH;
            GUI.Label(new Rect(lx, ly, w, RowH), "Boom: " + boat.BoomAngleDeg.ToString("+0;-0;0") + "°", labelStyle); ly += RowH;
            GUI.Label(new Rect(lx, ly, w, RowH), "Rudder: " + boat.RudderAngleDeg.ToString("+0;-0;0") + "°", labelStyle); ly += RowH;
            GUI.Label(new Rect(lx, ly, w, RowH), "Sheet: " + boat.CurrentControls.sheet.ToString("F2"), labelStyle); ly += RowH;
            IslandManager islands = IslandManager.Instance;
            if (islands != null)
            {
                GUI.Label(new Rect(lx, ly, w, RowH),
                    "Depth: " + islands.GetWaterDepth(boat.transform.position).ToString("F1") + " m", labelStyle);
            }
            ly += RowH;
            if (boat.IsCapsized)
            {
                GUI.Label(new Rect(lx, ly, w, RowH), "CAPSIZED – press R", alertStyle);
            }

            Vector2 centre = new Vector2(x + LeftPanelW * 0.5f, y + textH + DialRadius + 22f);
            DrawCompassDial(centre, DialRadius);

            float legendY = centre.y + DialRadius + 16f;
            DrawLegendEntry(lx, legendY, new Color(1f, 0.3f, 0.25f), "heading");
            DrawLegendEntry(lx + 90f, legendY, Color.yellow, "apparent wind");
            DrawLegendEntry(lx, legendY + RowH, Color.cyan, "true wind (arrows show where the wind comes from)");
        }

        private void DrawLegendEntry(float x, float y, Color c, string text)
        {
            GUI.color = c;
            GUI.DrawTexture(new Rect(x, y + 8f, 12f, 4f), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(x + 16f, y, 240f, RowH), text, smallStyle);
        }

        // North-up compass card. The red needle is the boat's heading; the yellow and
        // cyan arrows sit on the rim at the bearing the apparent / true wind comes
        // from and point inwards, the way the wind blows.
        private void DrawCompassDial(Vector2 c, float r)
        {
            if (discTexture == null) discTexture = MakeDiscTexture(128);
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(new Rect(c.x - r, c.y - r, 2f * r, 2f * r), discTexture);

            for (int deg = 0; deg < 360; deg += 15)
            {
                bool cardinal = deg % 90 == 0;
                bool major = deg % 45 == 0;
                Vector2 d = BearingToScreen(deg);
                GUI.color = new Color(1f, 1f, 1f, cardinal ? 0.95f : 0.5f);
                DrawLine(c + d * (r - (cardinal ? 12f : major ? 9f : 5f)), c + d * (r - 1f), cardinal ? 2.5f : 1.5f);
            }
            GUI.color = Color.white;
            DrawCentredLabel(c + new Vector2(0f, -(r + 9f)), "N");
            DrawCentredLabel(c + new Vector2(r + 9f, 0f), "E");
            DrawCentredLabel(c + new Vector2(0f, r + 9f), "S");
            DrawCentredLabel(c + new Vector2(-(r + 9f), 0f), "W");

            Vector3 tw = boat.TrueWind;
            if (tw.sqrMagnitude > 0.01f)
            {
                Vector2 from = BearingToScreen(Mathf.Atan2(-tw.x, -tw.z) * Mathf.Rad2Deg);
                GUI.color = Color.cyan;
                DrawArrow(c + from * (r - 2f), c + from * (r * 0.62f), 2.5f, 8f);
            }
            if (boat.ApparentWindSpeed > 0.1f)
            {
                Vector2 from = BearingToScreen(boat.HeadingDeg + boat.ApparentWindAngleDeg);
                GUI.color = Color.yellow;
                DrawArrow(c + from * (r - 2f), c + from * (r * 0.45f), 3f, 9f);
            }

            Vector2 bow = BearingToScreen(boat.HeadingDeg);
            GUI.color = new Color(1f, 1f, 1f, 0.85f);
            DrawLine(c, c - bow * (r * 0.45f), 4f);
            GUI.color = new Color(1f, 0.3f, 0.25f);
            DrawArrow(c, c + bow * (r * 0.8f), 4f, 11f);
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(c.x - 3f, c.y - 3f, 6f, 6f), discTexture);
        }

        // Compass bearing (0 = north = up, 90 = east = right) to a GUI direction (y down).
        private static Vector2 BearingToScreen(float bearingDeg)
        {
            float a = bearingDeg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
        }

        private void DrawCentredLabel(Vector2 centre, string text)
        {
            GUI.Label(new Rect(centre.x - 12f, centre.y - 10f, 24f, 20f), text, centredStyle);
        }

        private static Texture2D MakeDiscTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.HideAndDontSave;
            Color32[] px = new Color32[size * size];
            float half = size * 0.5f;
            for (int j = 0; j < size; j++)
            {
                for (int i = 0; i < size; i++)
                {
                    float d = Mathf.Sqrt((i + 0.5f - half) * (i + 0.5f - half) + (j + 0.5f - half) * (j + 0.5f - half));
                    byte alpha = (byte)(255f * Mathf.Clamp01(half - d));
                    px[j * size + i] = new Color32(255, 255, 255, alpha);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false);
            return tex;
        }

        // ---- minimap -----------------------------------------------------------

        // North-up chart of the island area, bottom-right. Fixed (not boat-centred),
        // so the islands are a static texture rebuilt only when the layout changes.
        private void DrawMinimap(float vw, float vh)
        {
            Rect r = new Rect(vw - MinimapSize - Margin, vh - MinimapSize - Margin, MinimapSize, MinimapSize);
            DrawPanel(new Rect(r.x - 4f, r.y - 4f, r.width + 8f, r.height + 8f));
            DrawMinimapContents(r, false);
        }

        // shared = split-screen centre map: every player's trail, next mark and boat in their colour.
        private void DrawMinimapContents(Rect r, bool shared)
        {
            RefreshMinimap();
            GUI.color = Color.white;
            GUI.DrawTexture(r, minimapTexture);

            DrawMinimapCourse(r, shared);
            DrawMinimapHazards(r);

            GameBootstrap boot = GameBootstrap.Instance;
            if (shared && boot != null)
            {
                foreach (Racer rc in boot.Racers)
                    if (rc.Hud != null) rc.Hud.DrawTrailDots(r, this, WithAlpha(MarkerColor(rc), 0.75f));
            }
            else
            {
                DrawTrailDots(r, this, new Color(1f, 1f, 1f, 0.6f));
            }

            if (boot != null)
            {
                foreach (Racer other in boot.Racers)
                {
                    if (other.Boat == null || other.Boat == boat) continue;
                    Vector3 op = other.Boat.transform.position;
                    Vector2 ob = WorldToMinimap(r, op.x, op.z);
                    Vector2 obow = BearingToScreen(other.Boat.HeadingDeg);
                    if (shared && other.Hud != null) DrawBoatArrow(ob - obow * 7f, ob + obow * 9f, 3f, 8f, MarkerColor(other));
                    else DrawBoatArrow(ob - obow * 6f, ob + obow * 7f, 2.5f, 7f, MarkerColor(other));
                }
            }

            Vector3 pos = boat.transform.position;
            Vector2 b = WorldToMinimap(r, pos.x, pos.z);
            Vector2 bow = BearingToScreen(boat.HeadingDeg);
            DrawBoatArrow(b - bow * 7f, b + bow * 9f, 3f, 8f, OwnColor());

            // True wind in the top-left corner, pointing the way it blows.
            Vector3 tw = boat.TrueWind;
            if (tw.sqrMagnitude > 0.01f)
            {
                Vector2 c = new Vector2(r.x + 22f, r.y + 22f);
                Vector2 from = BearingToScreen(Mathf.Atan2(-tw.x, -tw.z) * Mathf.Rad2Deg);
                GUI.color = Color.cyan;
                DrawArrow(c + from * 14f, c - from * 14f, 2.5f, 8f);
            }

            GUI.color = Color.white;
            GUI.Label(new Rect(r.xMax - 20f, r.y + 2f, 20f, 18f), "N", centredStyle);
            GUI.Label(new Rect(r.x + 4f, r.yMax - 18f, 120f, 18f),
                (minimapExtent * 2f).ToString("F0") + " m across", smallStyle);
        }

        // Power-ups as cyan diamonds, rocks as dark dots, barrels as small dots, motor boats as grey arrows.
        private void DrawMinimapHazards(Rect r)
        {
            RaceManager race = RaceManager.Instance;
            if (race == null) return;
            if (discTexture == null) discTexture = MakeDiscTexture(128);
            GUI.color = new Color(0.12f, 0.11f, 0.1f, 0.95f);
            foreach (Vector3 rock in race.Rocks)
            {
                Vector2 sp = WorldToMinimap(r, rock.x, rock.y);
                GUI.DrawTexture(new Rect(sp.x - 2.5f, sp.y - 2.5f, 5f, 5f), discTexture);
            }
            float mapScale = r.width / (2f * minimapExtent);   // GUI px per metre
            foreach (WindPatchMarker w in race.WindPatches)
            {
                GUI.color = w.IsGust ? new Color(0.05f, 0.12f, 0.25f, 0.8f) : new Color(0.85f, 0.95f, 1f, 0.7f);
                DrawRing(WorldToMinimap(r, w.center.x, w.center.y), w.radius * mapScale, 1.5f);
            }
            foreach (Whirlpool wp in race.Whirlpools)
            {
                Vector2 c = WorldToMinimap(r, wp.center.x, wp.center.y);
                float rad = wp.radius * mapScale;
                GUI.color = new Color(0.02f, 0.08f, 0.2f, 0.9f);
                DrawRing(c, rad, 2f);
                DrawRing(c, rad * 0.5f, 1.5f);
                GUI.color = new Color(0.85f, 0.95f, 1f, 0.9f);
                float a = Time.unscaledTime * (wp.clockwise ? 3f : -3f);
                DrawLine(c, c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rad, 1.5f);
            }
            foreach (Whale wh in race.Whales)
            {
                if (wh.Warning)
                {
                    Vector2 c = WorldToMinimap(r, wh.SurfaceSpot.x, wh.SurfaceSpot.y);
                    GUI.color = new Color(1f, 1f, 1f, 0.5f + 0.5f * Mathf.PingPong(Time.unscaledTime * 4f, 1f));
                    DrawRing(c, Mathf.Max(3f, 9f * mapScale), 1.5f);
                }
                else if (wh.Surfaced)
                {
                    Vector2 c = WorldToMinimap(r, wh.Position.x, wh.Position.y);
                    Vector2 bow = BearingToScreen(wh.HeadingDeg);
                    GUI.color = new Color(0.25f, 0.35f, 0.5f, 1f);
                    DrawLine(c - bow * 5f, c + bow * 5f, 4f);
                }
            }
            GUI.color = new Color(0.4f, 0.95f, 1f, 0.95f);
            foreach (BoostPickup p in race.BoostPickups)
            {
                if (!p.Available) continue;
                Vector2 sp = WorldToMinimap(r, p.position.x, p.position.y);
                DrawLine(sp + new Vector2(0f, -4f), sp + new Vector2(4f, 0f), 2f);
                DrawLine(sp + new Vector2(4f, 0f), sp + new Vector2(0f, 4f), 2f);
                DrawLine(sp + new Vector2(0f, 4f), sp + new Vector2(-4f, 0f), 2f);
                DrawLine(sp + new Vector2(-4f, 0f), sp + new Vector2(0f, -4f), 2f);
            }
            GUI.color = new Color(0.9f, 0.35f, 0.2f, 0.9f);
            foreach (FloatingBarrel br in race.Barrels)
            {
                Vector2 sp = WorldToMinimap(r, br.Position.x, br.Position.y);
                GUI.DrawTexture(new Rect(sp.x - 1.5f, sp.y - 1.5f, 3f, 3f), Texture2D.whiteTexture);
            }
            // darker than any racer colour, so they are not mistaken for player 1's white arrow
            GUI.color = new Color(0.45f, 0.45f, 0.5f, 0.95f);
            foreach (NpcBoat npc in race.NpcBoats)
            {
                Vector2 sp = WorldToMinimap(r, npc.Position.x, npc.Position.y);
                Vector2 bow = BearingToScreen(npc.HeadingDeg);
                DrawArrow(sp - bow * 5f, sp + bow * 6f, 2f, 5f);
            }
            GUI.color = Color.white;
        }

        // This HUD's boat trail, placed with another HUD's minimap framing (all HUDs frame the same course).
        private void DrawTrailDots(Rect r, Hud map, Color color)
        {
            GUI.color = color;
            for (int i = 0; i < trailCount; i++)
            {
                Vector2 p = trail[(trailStart + i) % trail.Length];
                Vector2 sp = map.WorldToMinimap(r, p.x, p.y);
                GUI.DrawTexture(new Rect(sp.x - 1f, sp.y - 1f, 2f, 2f), Texture2D.whiteTexture);
            }
        }

        private static Color MarkerColor(Racer r)
        {
            return r != null && r.Livery != null ? r.Livery.marker : Color.white;
        }

        private static Color WithAlpha(Color c, float a)
        {
            c.a = a;
            return c;
        }

        private Vector2 WorldToMinimap(Rect r, float x, float z)
        {
            float u = Mathf.Clamp01((x - minimapCenter.x + minimapExtent) / (2f * minimapExtent));
            float v = Mathf.Clamp01((z - minimapCenter.y + minimapExtent) / (2f * minimapExtent));
            return new Vector2(r.x + u * r.width, r.y + (1f - v) * r.height);
        }

        private void RefreshMinimap()
        {
            IslandManager islands = IslandManager.Instance;
            int count = islands != null ? islands.IslandCount : 0;

            float extent = 300f;
            Vector2 center = Vector2.zero;
            float signature = count;
            for (int i = 0; i < count; i++)
            {
                Vector3 c = islands.GetIslandCenter(i);
                float rad = islands.GetIslandRadius(i);
                extent = Mathf.Max(extent, new Vector2(c.x, c.z).magnitude + rad * 1.6f);
                signature += c.x * 0.37f + c.z * 0.73f + rad * 1.9f + islands.GetTerrainHeight(c);
            }
            extent *= 1.1f;
            RaceManager race = RaceManager.Instance;
            if (race != null && race.Map != null)
            {
                // race map: frame the course closely, not the whole world
                Rect b = race.CourseBounds();
                center = b.center;
                float half = Mathf.Max(b.width, b.height) * 0.5f;
                extent = half + Mathf.Max(70f, half * 0.15f);
                signature += center.x * 0.11f + center.y * 0.13f + extent;
            }
            if (minimapTexture != null && Mathf.Approximately(signature, minimapSignature)) return;
            minimapSignature = signature;
            minimapExtent = extent;
            minimapCenter = center;

            const int n = MinimapResolution;
            if (minimapTexture == null)
            {
                minimapTexture = new Texture2D(n, n, TextureFormat.RGBA32, false);
                minimapTexture.wrapMode = TextureWrapMode.Clamp;
                minimapTexture.hideFlags = HideFlags.HideAndDontSave;
            }

            Color deep = new Color(0.10f, 0.24f, 0.42f);
            Color shallow = new Color(0.30f, 0.58f, 0.70f);
            Color sand = new Color(0.86f, 0.79f, 0.56f);
            Color grass = new Color(0.33f, 0.55f, 0.27f);
            Color rock = new Color(0.55f, 0.53f, 0.50f);
            float rockHeight = islands != null && islands.settings != null ? islands.settings.maxHeight * 0.6f : 20f;

            Color[] px = new Color[n * n];
            for (int j = 0; j < n; j++)
            {
                float z = minimapCenter.y - minimapExtent + (j + 0.5f) / n * 2f * minimapExtent;
                for (int i = 0; i < n; i++)
                {
                    float x = minimapCenter.x - minimapExtent + (i + 0.5f) / n * 2f * minimapExtent;
                    float h = islands != null ? islands.GetTerrainHeight(new Vector3(x, 0f, z)) : -100f;
                    Color col;
                    if (h < -3f) col = Color.Lerp(shallow, deep, Mathf.Clamp01((-h - 3f) / 8f));
                    else if (h < 0f) col = shallow;
                    else if (h < 1.5f) col = sand;
                    else if (h < rockHeight) col = grass;
                    else col = rock;
                    px[j * n + i] = col;
                }
            }
            minimapTexture.SetPixels(px);
            minimapTexture.Apply(false);
        }

        // ---- race --------------------------------------------------------------

        private RaceEntrant PlayerEntrant()
        {
            RaceManager race = RaceManager.Instance;
            return race != null && boat != null ? race.FindEntrant(boat) : null;
        }

        private static Color MarkColor(MarkKind kind)
        {
            switch (kind)
            {
                case MarkKind.CourseMark: return new Color(1f, 0.85f, 0.1f);
                case MarkKind.GateMark:
                case MarkKind.StartPin:
                case MarkKind.CommitteeBoat: return new Color(1f, 0.5f, 0.1f);
                case MarkKind.PortHand: return new Color(0.95f, 0.15f, 0.12f);
                case MarkKind.StarboardHand: return new Color(0.15f, 0.85f, 0.3f);
                default: return new Color(0.1f, 0.1f, 0.1f);
            }
        }

        // Course legs as thin lines, marks as dots, the next waypoint ringed.
        private void DrawMinimapCourse(Rect r, bool shared)
        {
            RaceManager race = RaceManager.Instance;
            if (race == null || race.Map == null) return;
            RaceEntrant e = shared ? null : PlayerEntrant();
            int next = e != null ? e.NextWaypoint : 0;

            int n = race.WaypointCount;
            for (int i = 0; i + 1 < n; i++)
            {
                Vector2 a = race.WaypointPoint(i);
                Vector2 b = race.WaypointPoint(i + 1);
                bool done = e != null && (i + 1 < next || e.Finished);
                GUI.color = done ? new Color(1f, 1f, 1f, 0.2f) : new Color(1f, 1f, 1f, 0.45f);
                DrawLine(WorldToMinimap(r, a.x, a.y), WorldToMinimap(r, b.x, b.y), 1f);
            }
            for (int i = 0; i < n; i++)
            {
                CourseWaypoint wp = race.GetWaypoint(i);
                if (!wp.IsLine) continue;
                Vector2 a, b;
                race.GetLine(i, out a, out b);
                GUI.color = new Color(1f, 0.6f, 0.2f, 0.9f);
                DrawLine(WorldToMinimap(r, a.x, a.y), WorldToMinimap(r, b.x, b.y), 2f);
            }

            foreach (FloatingMark m in race.Marks)
            {
                Vector2 sp = WorldToMinimap(r, m.anchor.x, m.anchor.y);
                float sz = m.kind == MarkKind.CourseMark || m.kind == MarkKind.GateMark ? 5f : 3f;
                GUI.color = Color.black;
                GUI.DrawTexture(new Rect(sp.x - sz * 0.5f - 1f, sp.y - sz * 0.5f - 1f, sz + 2f, sz + 2f), discTexture);
                GUI.color = MarkColor(m.kind);
                GUI.DrawTexture(new Rect(sp.x - sz * 0.5f, sp.y - sz * 0.5f, sz, sz), discTexture);
            }

            float pulse = 0.5f + 0.5f * Mathf.PingPong(Time.unscaledTime * 2f, 1f);
            if (e != null && !e.Finished)
            {
                Vector2 t = race.WaypointPoint(next);
                Vector2 sp = WorldToMinimap(r, t.x, t.y);
                GUI.color = new Color(1f, 1f, 1f, pulse);
                DrawRing(sp, 8f, 1.5f);
            }

            // shared map: each player's next waypoint, ringed in their colour (rings nest when both aim for the same one)
            GameBootstrap boot = GameBootstrap.Instance;
            if (shared && boot != null)
            {
                int k = 0;
                foreach (Racer rc in boot.Racers)
                {
                    if (rc.Hud == null || rc.Entrant == null) continue;
                    if (!rc.Entrant.Finished)
                    {
                        Vector2 t = race.WaypointPoint(rc.Entrant.NextWaypoint);
                        GUI.color = WithAlpha(MarkerColor(rc), pulse);
                        DrawRing(WorldToMinimap(r, t.x, t.y), 8f + 4f * k, 2f);
                    }
                    k++;
                }
            }
        }

        // ---- split screen centre box -------------------------------------------

        // Bottom centre, across the divider: a large minimap for both players, below it each player's keys.
        private void DrawSplitOverlay(float scale)
        {
            GameBootstrap boot = GameBootstrap.Instance;
            if (boot == null || boat == null) return;

            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float sw = Screen.width / scale;
            float sh = Screen.height / scale;

            const float pad = 10f;
            const float keyRowH = 21f;
            float w = SharedMinimapSize + 2f * pad;
            float colW = (w - 3f * pad) * 0.5f;
            float keysH = 24f + 2f * keyRowH;
            float h = pad + SharedMinimapSize + pad + keysH + 6f + keyRowH + pad;
            Rect box = new Rect((sw - w) * 0.5f, sh - h - Margin, w, h);
            DrawSplitDivider(box.y * scale);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUI.color = new Color(0f, 0f, 0f, 0.75f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);

            Rect map = new Rect(box.x + pad, box.y + pad, SharedMinimapSize, SharedMinimapSize);
            DrawMinimapContents(map, true);

            float ky = map.yMax + pad;
            int col = 0;
            foreach (Racer rc in boot.Racers)
            {
                if (rc.Input == null || col > 1) continue;
                float kx = box.x + pad + col * (colW + pad);
                bool arrows = rc.Input.keys == KeyScheme.Arrows;
                GUI.color = MarkerColor(rc);
                GUI.DrawTexture(new Rect(kx, ky + 5f, 4f, 14f), Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.Label(new Rect(kx + 10f, ky, colW - 10f, 24f), rc.Name, keyHeaderStyle);
                GUI.Label(new Rect(kx + 10f, ky + 24f, colW - 10f, keyRowH), arrows ? "← / →   rudder" : "A / D   rudder", keyStyle);
                GUI.Label(new Rect(kx + 10f, ky + 24f + keyRowH, colW - 10f, keyRowH), arrows ? "↑ / ↓   sail out / in" : "W / S   sail out / in", keyStyle);
                col++;
            }

            GUI.color = new Color(1f, 1f, 1f, 0.85f);
            GUI.Label(new Rect(box.x + pad, ky + keysH + 6f, w - 2f * pad, keyRowH),
                "Esc menu · R restart · T new weather · H HUD", centredStyle);
            GUI.color = Color.white;
        }

        private static void DrawRing(Vector2 c, float radius, float thickness)
        {
            const int seg = 16;
            for (int i = 0; i < seg; i++)
            {
                float a0 = Mathf.PI * 2f * i / seg;
                float a1 = Mathf.PI * 2f * (i + 1) / seg;
                DrawLine(c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * radius,
                         c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * radius, thickness);
            }
        }

        // Top centre: race clock, leg, next waypoint with distance and bearing.
        private void DrawRacePanel(float vw)
        {
            RaceManager race = RaceManager.Instance;
            RaceEntrant e = PlayerEntrant();
            if (race == null || e == null) return;

            float w = Mathf.Clamp(vw - 2f * (LeftPanelW + 2f * Margin), 300f, 420f);
            float x = (vw - w) * 0.5f;
            float y = Margin;
            bool multi = race.Entrants.Count > 1;
            float h = 6f + (multi ? 5f : 4f) * RowH + 6f;
            DrawPanel(new Rect(x, y, w, h));
            float lx = x + 10f;
            float iw = w - 20f;
            float ly = y + 6f;

            string clock;
            if (e.Finished) clock = "FINISHED  " + RaceManager.FormatClock(e.FinishTime);
            else if (!race.GunFired) clock = "Start in " + RaceManager.FormatClock(-race.RaceClock);
            else clock = "Race time " + RaceManager.FormatClock(race.RaceClock);
            GUI.Label(new Rect(lx, ly, iw, RowH), race.Map.name + "   ·   " + clock, headerStyle); ly += RowH;

            int legs = race.WaypointCount - 1;
            string leg = !e.Started ? "Pre-start" : e.Finished ? "Course complete" : "Leg " + e.NextWaypoint + " / " + legs;
            if (e.MarkTouches > 0) leg += "   ·   mark touches: " + e.MarkTouches;
            float best = RaceManager.GetBestTime(race.Map.name);
            RaceConditions cond = GameBootstrap.Instance != null ? GameBootstrap.Instance.Conditions : null;
            if (cond != null) leg += "   ·   " + cond.Now(EnvironmentManager.Instance);      // no best time: such races do not count for it
            else if (!float.IsNaN(best)) leg += "   ·   best " + RaceManager.FormatClock(best);
            GUI.Label(new Rect(lx, ly, iw, RowH), leg, labelStyle); ly += RowH;

            string instr = race.Instruction(e);
            GUI.Label(new Rect(lx, ly, iw, RowH), instr, e.Ocs ? alertStyle : labelStyle); ly += RowH;

            if (!e.Finished)
            {
                Vector3 t = race.WaypointWorld(e.NextWaypoint);
                Vector3 d = t - boat.transform.position;
                d.y = 0f;
                float brg = Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 360f);
                GUI.Label(new Rect(lx, ly, iw, RowH),
                    "Next: " + d.magnitude.ToString("F0") + " m, bearing " + brg.ToString("000") + "°", labelStyle);
            }
            else
            {
                string splits = "";
                for (int i = 1; i < e.PassTimes.Length; i++)
                    splits += (i > 1 ? "  " : "") + race.GetWaypoint(i).label + " " + RaceManager.FormatClock(e.PassTimes[i]);
                GUI.Label(new Rect(lx, ly, iw, RowH), splits, smallStyle);
            }

            if (multi)
            {
                ly += RowH;
                GUI.Label(new Rect(lx, ly, iw, RowH), StandingsText(race, e), labelStyle);
            }
        }

        // "1st of 2   ·   1. You  2. Bot 2:58.1"
        private static string StandingsText(RaceManager race, RaceEntrant me)
        {
            var list = race.Standings();
            int place = list.IndexOf(me) + 1;
            string text = RaceManager.Ordinal(place) + " of " + list.Count + "  ·  ";
            for (int i = 0; i < list.Count; i++)
            {
                RaceEntrant o = list[i];
                text += (i > 0 ? "   " : "") + (i + 1) + ". " + (o == me ? "<b>" + o.Name + "</b>" : o.Name);
                if (o.Finished) text += " " + RaceManager.FormatClock(o.FinishTime);
            }
            return text;
        }

        private BoatBoost boost;

        // "BOOST!" / "WHALE!" flashed under the race panel right after the event.
        private void DrawBoost(float vw)
        {
            if (boost == null) boost = boat.GetComponent<BoatBoost>();
            if (boost == null || boost.FlashRemaining <= 0f) return;
            float a = Mathf.Clamp01(boost.FlashRemaining / 0.4f);
            const float w = 240f;
            float x = (vw - w) * 0.5f;
            float y = Margin + 6f * RowH + 24f;
            string text = string.IsNullOrEmpty(boost.FlashText) ? "BOOST!" : boost.FlashText;
            Color c = boost.FlashColor;
            GUI.color = new Color(0f, 0f, 0f, 0.6f * a);
            GUI.Label(new Rect(x + 2f, y + 2f, w, 34f), text, boostStyle);
            GUI.color = new Color(c.r, c.g, c.b, a);
            GUI.Label(new Rect(x, y, w, 34f), text, boostStyle);
            GUI.color = Color.white;
        }

        // Big centre text: countdown, GO!, finish time.
        private void DrawRaceBanner(float vw, float vh)
        {
            RaceManager race = RaceManager.Instance;
            RaceEntrant e = PlayerEntrant();
            if (race == null || e == null) return;

            string text = null;
            string sub = null;
            Color col = Color.white;
            float clock = race.RaceClock;
            if (e.Finished && clock - e.FinishTime < 8f)
            {
                text = RaceManager.FormatClock(e.FinishTime);
                GameBootstrap boot = GameBootstrap.Instance;
                bool record = racer != null ? racer.FinishWasRecord : boot != null && boot.LastFinishWasRecord;
                sub = record ? "NEW BEST TIME!  ·  R to race again  ·  T new conditions" : "Finished  ·  R to race again  ·  T new conditions";
                col = record ? new Color(1f, 0.85f, 0.2f) : Color.white;
                if (race.Entrants.Count > 1)
                {
                    int place = race.Place(e);
                    text = RaceManager.Ordinal(place) + "   " + text;
                    if (place == 1)
                    {
                        sub = (racer != null && racer.Input != null && racer.Input.keys != KeyScheme.Both ? e.Name + " wins!" : "You win!")
                              + (record ? "  ·  NEW BEST TIME!" : "") + "  ·  R to race again  ·  T new conditions";
                        col = new Color(1f, 0.85f, 0.2f);
                    }
                }
            }
            else if (!race.GunFired && clock > -5f)
            {
                text = Mathf.CeilToInt(-clock).ToString();
            }
            else if (race.GunFired && clock < 1.5f && !e.Ocs)
            {
                text = "GO!";
                col = new Color(0.4f, 1f, 0.4f);
            }
            else if (e.Ocs)
            {
                text = "OVER EARLY";
                sub = "go back behind the start line";
                col = new Color(1f, 0.35f, 0.3f);
            }
            if (text == null) return;

            Rect r = new Rect(0f, vh * 0.28f, vw, 80f);
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.Label(new Rect(r.x + 3f, r.y + 3f, r.width, r.height), text, bannerStyle);
            GUI.color = col;
            GUI.Label(r, text, bannerStyle);
            if (sub != null)
            {
                GUI.color = Color.white;
                GUI.Label(new Rect(0f, r.yMax, vw, 26f), sub, centredStyle);
            }
            GUI.color = Color.white;
        }

        // Diamond over the next waypoint in the 3D view, or an arrow at the screen edge when it is off-screen.
        private void DrawNextMarkIndicator(Camera view, Rect px, float scale, float vw, float vh)
        {
            RaceManager race = RaceManager.Instance;
            RaceEntrant e = PlayerEntrant();
            if (race == null || e == null || e.Finished || view == null) return;
            if (discTexture == null) discTexture = MakeDiscTexture(128);

            Vector3 world = race.WaypointWorld(e.NextWaypoint) + Vector3.up * 6f;
            Vector3 sp = view.WorldToScreenPoint(world);
            bool behind = sp.z < 0f;
            Vector2 p = new Vector2((sp.x - px.x) / scale, (px.yMax - sp.y) / scale);
            if (behind) p = new Vector2(vw - p.x, vh - p.y);

            const float pad = 40f;
            Rect inner = new Rect(pad, pad, vw - 2f * pad, vh - 2f * pad);
            float dist = (race.WaypointWorld(e.NextWaypoint) - boat.transform.position).magnitude;
            string label = race.GetWaypoint(e.NextWaypoint).label + "  " + dist.ToString("F0") + " m";

            if (!behind && inner.Contains(p))
            {
                GUI.color = new Color(1f, 0.9f, 0.2f, 0.95f);
                DrawLine(p + new Vector2(0f, -9f), p + new Vector2(9f, 0f), 2.5f);
                DrawLine(p + new Vector2(9f, 0f), p + new Vector2(0f, 9f), 2.5f);
                DrawLine(p + new Vector2(0f, 9f), p + new Vector2(-9f, 0f), 2.5f);
                DrawLine(p + new Vector2(-9f, 0f), p + new Vector2(0f, -9f), 2.5f);
                GUI.color = Color.white;
                GUI.Label(new Rect(p.x - 80f, p.y - 32f, 160f, 20f), label, centredStyle);
                return;
            }

            // clamp the direction from the screen centre to the inner rect
            Vector2 c = new Vector2(vw * 0.5f, vh * 0.5f);
            Vector2 dir = p - c;
            if (dir.sqrMagnitude < 1f) dir = Vector2.up;
            float tx = Mathf.Abs(dir.x) > 1e-3f ? (inner.width * 0.5f) / Mathf.Abs(dir.x) : float.MaxValue;
            float ty = Mathf.Abs(dir.y) > 1e-3f ? (inner.height * 0.5f) / Mathf.Abs(dir.y) : float.MaxValue;
            Vector2 edge = c + dir * Mathf.Min(tx, ty);
            Vector2 nd = dir.normalized;
            GUI.color = new Color(1f, 0.9f, 0.2f, 0.95f);
            DrawArrow(edge - nd * 26f, edge, 3f, 10f);
            GUI.color = Color.white;
            Vector2 lp = edge - nd * 44f;
            GUI.Label(new Rect(lp.x - 80f, lp.y - 10f, 160f, 20f), label, centredStyle);
        }

        // Name and distance above the other boats when they are in view.
        private void DrawOpponentTags(Camera view, Rect px, float scale, float vw, float vh)
        {
            GameBootstrap boot = GameBootstrap.Instance;
            if (boot == null || view == null) return;
            foreach (Racer other in boot.Racers)
            {
                if (other.Boat == null || other.Boat == boat) continue;
                Vector3 top = other.Boat.transform.position + Vector3.up * 10f;
                float dist = (other.Boat.transform.position - boat.transform.position).magnitude;
                if (dist > 800f) continue;
                Vector3 sp = view.WorldToScreenPoint(top);
                if (sp.z <= 0f) continue;
                Vector2 p = new Vector2((sp.x - px.x) / scale, (px.yMax - sp.y) / scale);
                if (p.x < 0f || p.y < 0f || p.x > vw || p.y > vh) continue;
                string label = other.Name + "  " + dist.ToString("F0") + " m";
                Rect lr = new Rect(p.x - 90f, p.y - 22f, 180f, 20f);
                GUI.color = new Color(0f, 0f, 0f, 0.7f);
                GUI.Label(new Rect(lr.x + 1f, lr.y + 1f, lr.width, lr.height), label, tagStyle);
                GUI.color = other.Livery != null ? other.Livery.marker : Color.white;
                GUI.Label(lr, label, tagStyle);
                DrawLine(p + new Vector2(0f, -3f), p + new Vector2(0f, 6f), 2f);
            }
            GUI.color = Color.white;
        }

        private void RecordTrail()
        {
            if (boat == null) return;
            Vector3 p = boat.transform.position;
            Vector2 now = new Vector2(p.x, p.z);
            if (trailCount > 0)
            {
                Vector2 last = trail[(trailStart + trailCount - 1) % trail.Length];
                float d = (now - last).magnitude;
                if (d > 60f) trailCount = 0;          // reset or teleport
                else if (d < 8f) return;
            }
            if (trailCount < trail.Length)
            {
                trail[(trailStart + trailCount) % trail.Length] = now;
                trailCount++;
            }
            else
            {
                trail[trailStart] = now;
                trailStart = (trailStart + 1) % trail.Length;
            }
        }

        // ---- drawing helpers ---------------------------------------------------

        // Line segment drawn as a stretched 1x1 texture in a rotated local frame, so
        // it stays correct under the DPI scale already in GUI.matrix.
        private static void DrawLine(Vector2 from, Vector2 to, float thickness)
        {
            Vector2 d = to - from;
            float len = d.magnitude;
            if (len < 0.5f) return;

            float angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            Matrix4x4 prev = GUI.matrix;
            GUI.matrix = prev * Matrix4x4.TRS(new Vector3(from.x, from.y, 0f), Quaternion.Euler(0f, 0f, angle), Vector3.one);
            GUI.DrawTexture(new Rect(0f, -thickness * 0.5f, len, thickness), Texture2D.whiteTexture);
            GUI.matrix = prev;
        }

        // A racer's minimap arrow in its livery colour over a dark outline, so light colours read on sand and shallows.
        private static void DrawBoatArrow(Vector2 from, Vector2 to, float thickness, float head, Color color)
        {
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            DrawArrow(from, to, thickness + 2f, head + 1f);
            GUI.color = color;
            DrawArrow(from, to, thickness, head);
        }

        private static void DrawArrow(Vector2 from, Vector2 to, float thickness, float head)
        {
            Vector2 d = to - from;
            if (d.sqrMagnitude < 0.25f) return;
            d.Normalize();
            Vector2 n = new Vector2(-d.y, d.x);
            DrawLine(from, to, thickness);
            DrawLine(to + d * (thickness * 0.4f), to - d * head + n * (head * 0.6f), thickness);
            DrawLine(to + d * (thickness * 0.4f), to - d * head - n * (head * 0.6f), thickness);
        }

        private void DrawHelp(float vw, float vh)
        {
            if (string.IsNullOrEmpty(helpText)) return;
            string text = KeyInput.AnyGamepad ? helpText + "\n" + PadHelpText : helpText;
            float w = Mathf.Min(760f, vw - MinimapSize - 4f * Margin);
            if (w < 100f) return;
            float h = helpStyle.CalcHeight(new GUIContent(text), w - 16f) + 6f;
            Rect r = new Rect(Margin, vh - h - Margin, w, h);
            DrawPanel(r);
            GUI.Label(new Rect(r.x + 8f, r.y + 3f, w - 16f, h - 6f), text, helpStyle);
        }

        private static void DrawPanel(Rect r)
        {
            Color prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = prev;
        }

        private static bool IsHKeyHeld()
        {
            return KeyInput.IsHeld(GameKey.H) || KeyInput.IsPadHeld(PadButton.Select);
        }
    }
}
