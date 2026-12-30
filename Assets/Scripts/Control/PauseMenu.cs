using UnityEngine;

namespace SailSim
{
    // Esc pauses the game (Time.timeScale = 0, so physics and SimTime stop) and opens a settings
    // panel: wind and waves on the left, game mode / bot level / restart on the right. Esc or
    // "Resume" closes it. IMGUI, drawn over the HUDs.
    public class PauseMenu : MonoBehaviour
    {
        private const float RowH = 22f;
        private const float SliderRowH = 40f;
        private const float ColW = 300f;
        private const float Pad = 16f;

        public bool Paused { get; private set; }

        private float savedTimeScale = 1f;
        private bool escWasHeld;

        private GUIStyle titleStyle;
        private GUIStyle headerStyle;
        private GUIStyle labelStyle;
        private GUIStyle smallStyle;
        private GUIStyle toggleStyle;
        private GUIStyle buttonStyle;
        private bool stylesCreated;

        private void Update()
        {
            bool esc = KeyInput.IsHeld(GameKey.Escape) || KeyInput.IsPadHeld(PadButton.Start);
            if (esc && !escWasHeld) SetPaused(!Paused);
            escWasHeld = esc;
        }

        public void SetPaused(bool paused)
        {
            if (paused == Paused) return;
            Paused = paused;
            if (paused)
            {
                savedTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
                Time.timeScale = 0f;
            }
            else
            {
                Time.timeScale = savedTimeScale;
            }
        }

        private void OnDestroy()
        {
            // mode switches reload the scene from inside the menu
            if (Paused) Time.timeScale = savedTimeScale;
        }

        private void OnGUI()
        {
            if (!Paused) return;
            EnsureStyles();
            GUI.depth = -100;   // in front of the HUDs

            Matrix4x4 savedMatrix = GUI.matrix;
            Color savedColor = GUI.color;

            GUI.color = new Color(0f, 0f, 0f, 0.45f);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);

            float scale = Mathf.Clamp(Screen.height / 1080f, 0.6f, 3f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float sw = Screen.width / scale;
            float sh = Screen.height / scale;

            float w = 2f * ColW + 3f * Pad;
            float h = 560f;
            Rect box = new Rect((sw - w) * 0.5f, (sh - h) * 0.5f, w, h);
            GUI.color = new Color(0.04f, 0.06f, 0.1f, 0.92f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = Color.white;

            GUI.Label(new Rect(box.x, box.y + 10f, w, 36f), "Paused", titleStyle);
            float top = box.y + 56f;
            DrawEnvironment(box.x + Pad, top, ColW);
            DrawGame(box.x + 2f * Pad + ColW, top, ColW);

            GUI.Label(new Rect(box.x, box.yMax - 28f, w, 20f), "Esc to resume", smallStyle);

            GUI.matrix = savedMatrix;
            GUI.color = savedColor;
        }

        private void DrawEnvironment(float x, float y, float w)
        {
            EnvironmentManager env = EnvironmentManager.Instance;
            if (env == null || env.wind == null || env.waves == null) return;
            WindSettings wind = env.wind;
            WaveSettings waves = env.waves;
            bool changed = false;

            GUI.Label(new Rect(x, y, w, RowH), "Wind", headerStyle); y += RowH + 4f;
            changed |= FloatSlider(x, y, w, "Direction (from)", ref wind.directionDeg, 0f, 360f, "F0"); y += SliderRowH;
            changed |= FloatSlider(x, y, w, "Speed (m/s)", ref wind.speed, 0f, 20f, "F1"); y += SliderRowH;
            changed |= FloatSlider(x, y, w, "Gust strength", ref wind.gustStrength, 0f, 1f, "F2"); y += SliderRowH + 6f;

            GUI.Label(new Rect(x, y, w, RowH), "Waves", headerStyle); y += RowH + 4f;
            changed |= FloatSlider(x, y, w, "Height (m)", ref waves.height, 0f, 2.5f, "F2"); y += SliderRowH;
            changed |= FloatSlider(x, y, w, "Wavelength (m)", ref waves.wavelength, 5f, 60f, "F0"); y += SliderRowH;
            changed |= FloatSlider(x, y, w, "Steepness", ref waves.steepness, 0f, 1f, "F2"); y += SliderRowH;

            bool align = GUI.Toggle(new Rect(x, y, w, RowH), waves.alignWithWind, " Waves align with wind", toggleStyle);
            if (align != waves.alignWithWind)
            {
                waves.alignWithWind = align;
                changed = true;
            }
            y += RowH + 4f;
            if (!waves.alignWithWind)
                changed |= FloatSlider(x, y, w, "Wave direction (from)", ref waves.directionDeg, 0f, 360f, "F0");

            if (changed) env.MarkDirty();
        }

        private void DrawGame(float x, float y, float w)
        {
            GameBootstrap boot = GameBootstrap.Instance;
            if (boot == null) return;
            const float bh = 30f;

            float bw = (w - 8f) / 3f;
            GUI.Label(new Rect(x, y, w, RowH), "Map", headerStyle); y += RowH + 4f;
            if (ModeButton(new Rect(x, y, bw, bh), "Harbour", boot.map == MapKind.Harbour)) boot.SwitchMap(MapKind.Harbour);
            if (ModeButton(new Rect(x + bw + 4f, y, bw, bh), "Sprint", boot.map == MapKind.Sprint)) boot.SwitchMap(MapKind.Sprint);
            if (ModeButton(new Rect(x + 2f * (bw + 4f), y, bw, bh), "Archipelago", boot.map == MapKind.Archipelago)) boot.SwitchMap(MapKind.Archipelago);
            y += bh + 10f;

            GUI.Label(new Rect(x, y, w, RowH), "Game mode", headerStyle); y += RowH + 4f;
            if (ModeButton(new Rect(x, y, bw, bh), "Solo", boot.mode == GameMode.Solo)) boot.SwitchMode(GameMode.Solo);
            if (boot.HasCourse && ModeButton(new Rect(x + bw + 4f, y, bw, bh), "Vs bot", boot.mode == GameMode.VsBot))
                boot.SwitchMode(GameMode.VsBot);
            if (ModeButton(new Rect(x + 2f * (bw + 4f), y, bw, bh), "Split screen", boot.mode == GameMode.SplitScreen))
                boot.SwitchMode(GameMode.SplitScreen);
            y += bh + 4f;
            GUI.Label(new Rect(x, y, w, RowH), boot.RandomConditions ? "Changing map or mode draws new conditions." : "Changing map or mode resets wind and waves.", smallStyle);
            y += RowH + 10f;

            if (boot.mode == GameMode.VsBot)
            {
                GUI.Label(new Rect(x, y, w, RowH), "Bot level", headerStyle); y += RowH + 4f;
                for (int i = 0; i < 3; i++)
                {
                    var level = (BotDifficulty)i;
                    if (ModeButton(new Rect(x + i * (bw + 4f), y, bw, bh), level.ToString(), boot.botDifficulty == level)
                        && boot.botDifficulty != level)
                    {
                        boot.SetBotDifficulty(level);
                    }
                }
                y += bh + 4f;
                GUI.Label(new Rect(x, y, w, RowH), "Changing the level restarts the race.", smallStyle);
                y += RowH + 10f;
            }

            GUI.Label(new Rect(x, y, w, RowH), "Race", headerStyle); y += RowH + 4f;
            if (boot.mode != GameMode.Solo)
            {
                bool on = boot.BoatCollisions;
                bool now = GUI.Toggle(new Rect(x, y, w, RowH), on, " Boats collide with each other", toggleStyle);
                if (now != on) boot.SetBoatCollisions(now);
                y += RowH + 8f;
            }
            bool random = GUI.Toggle(new Rect(x, y, w, RowH), boot.RandomConditions, " Random conditions", toggleStyle);
            y += RowH;
            GUI.Label(new Rect(x, y, w, RowH), "Best times are not saved while this is on.", smallStyle);
            y += RowH + 6f;
            if (random != boot.RandomConditions) boot.SetRandomConditions(random);
            if (GUI.Button(new Rect(x, y, w, bh), "Restart race  (R)", buttonStyle))
            {
                boot.ResetBoat();
                SetPaused(false);
            }
            y += bh + 6f;
            if (GUI.Button(new Rect(x, y, w, bh), "Restart in new conditions  (T)", buttonStyle))
            {
                boot.RestartWithNewConditions();
                SetPaused(false);
            }
            y += bh + 6f;
            if (GUI.Button(new Rect(x, y, w, bh), "Resume  (Esc)", buttonStyle)) SetPaused(false);
        }

        // A button that shows the current choice highlighted.
        private bool ModeButton(Rect r, string text, bool selected)
        {
            Color prev = GUI.backgroundColor;
            if (selected) GUI.backgroundColor = new Color(0.35f, 0.75f, 1f);
            bool clicked = GUI.Button(r, text, buttonStyle);
            GUI.backgroundColor = prev;
            if (selected)
            {
                Color c = GUI.color;
                GUI.color = new Color(0.35f, 0.75f, 1f);
                GUI.DrawTexture(new Rect(r.x + 4f, r.yMax - 4f, r.width - 8f, 3f), Texture2D.whiteTexture);
                GUI.color = c;
            }
            return clicked;
        }

        private bool FloatSlider(float x, float y, float w, string label, ref float value, float min, float max, string format)
        {
            GUI.Label(new Rect(x, y, w, RowH), label + ": " + value.ToString(format), labelStyle);
            float v = GUI.HorizontalSlider(new Rect(x, y + RowH, w, 14f), value, min, max);
            if (Mathf.Approximately(v, value)) return false;
            value = v;
            return true;
        }

        private void EnsureStyles()
        {
            if (stylesCreated) return;
            stylesCreated = true;

            titleStyle = new GUIStyle(GUI.skin.label);
            titleStyle.fontSize = 28;
            titleStyle.fontStyle = FontStyle.Bold;
            titleStyle.alignment = TextAnchor.MiddleCenter;
            SetTextColor(titleStyle, Color.white);

            headerStyle = new GUIStyle(GUI.skin.label);
            headerStyle.fontSize = 17;
            headerStyle.fontStyle = FontStyle.Bold;
            SetTextColor(headerStyle, Color.white);

            labelStyle = new GUIStyle(GUI.skin.label);
            labelStyle.fontSize = 15;
            SetTextColor(labelStyle, Color.white);

            smallStyle = new GUIStyle(GUI.skin.label);
            smallStyle.fontSize = 12;
            smallStyle.alignment = TextAnchor.MiddleCenter;
            SetTextColor(smallStyle, new Color(1f, 1f, 1f, 0.7f));

            toggleStyle = new GUIStyle(GUI.skin.toggle);
            toggleStyle.fontSize = 15;
            SetTextColor(toggleStyle, Color.white);

            buttonStyle = new GUIStyle(GUI.skin.button);
            buttonStyle.fontSize = 15;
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
    }
}
