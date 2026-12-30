using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// Smooth IMGUI drawing for the HUD and the Esc menu. Callers lay things out in units of a 1080 line screen; here they
    /// become whole pixels, with letters made at the size they are shown (a scaled GUI.matrix enlarges small letters,
    /// which blurs them) and soft edges on lines, circles and corners. Everything takes GUI.color.
    /// </summary>
    public static class Ui
    {
        /// <summary>Pixels per unit, and the pixel the layout starts at.</summary>
        public static float Scale { get; private set; } = 1f;
        static Vector2 s_origin;

        static readonly Dictionary<int, GUIStyle> s_lines = new Dictionary<int, GUIStyle>();
        static GUIStyle s_track, s_thumb;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            foreach (GUIStyle s in s_lines.Values)
                if (s.normal.background != null) Object.Destroy(s.normal.background);
            s_lines.Clear();
            s_track = s_thumb = null;
        }

        public static void Begin(Vector2 origin, float scale)
        {
            s_origin = origin;
            Scale = scale;
            GUI.matrix = Matrix4x4.identity;
        }

        /// <summary>How many pixels the display packs into what used to be one: 1 on ordinary screens, about 2 on Retina.</summary>
        public static float DisplayDensity()
        {
#if UNITY_EDITOR
            return Mathf.Clamp(UnityEditor.EditorGUIUtility.pixelsPerPoint, 1f, 3f);
#else
            float dpi = Screen.dpi;
            if (dpi <= 0f) return 1f;
            bool web = Application.platform == RuntimePlatform.WebGLPlayer;     // there 96 per CSS pixel, elsewhere the real one
            return Mathf.Clamp(Mathf.Round(dpi / (web ? 96f : 127f) * 2f) * 0.5f, 1f, 3f);
#endif
        }

        // ---- text

        /// <summary>A text style for the current scale: make it again when Scale has changed. size in units.</summary>
        public static GUIStyle Text(float size, Color color, bool bold = false, TextAnchor align = TextAnchor.UpperLeft, bool wrap = false)
        {
            var s = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.Max(6, Mathf.RoundToInt(size * Scale)),
                fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                alignment = align, wordWrap = wrap, richText = true, clipping = TextClipping.Overflow,
            };
            int p = Mathf.RoundToInt(2f * Scale);
            s.padding = new RectOffset(p, p, p, p);
            s.normal.textColor = s.hover.textColor = s.active.textColor = s.focused.textColor = color;
            s.onNormal.textColor = s.onHover.textColor = s.onActive.textColor = s.onFocused.textColor = color;
            return s;
        }

        public static void Label(Rect r, string text, GUIStyle style) { GUI.Label(Pixels(r), text, style); }

        /// <summary>Height in units of a text wrapped to a width.</summary>
        public static float Height(GUIStyle style, string text, float width)
        {
            return style.CalcHeight(new GUIContent(text), width * Scale) / Scale;
        }

        // ---- shapes

        static Vector2 At(Vector2 p) { return s_origin + p * Scale; }

        static Rect Pixels(Rect r)
        {
            Vector2 a = At(r.min), b = At(r.max);
            return Rect.MinMaxRect(Mathf.Round(a.x), Mathf.Round(a.y), Mathf.Round(b.x), Mathf.Round(b.y));
        }

        static void Shape(Rect px, Texture tex, float border, float radius)
        {
            GUI.DrawTexture(px, tex, ScaleMode.StretchToFill, true, 0f, GUI.color, border, radius);
        }

        /// <summary>A filled rectangle, its corners rounded.</summary>
        public static void Fill(Rect r, float radius = 0f)
        {
            if (radius > 0f) Shape(Pixels(r), Texture2D.whiteTexture, 0f, radius * Scale);
            else GUI.DrawTexture(Pixels(r), Texture2D.whiteTexture);
        }

        public static void Image(Rect r, Texture tex, float radius) { Shape(Pixels(r), tex, 0f, radius * Scale); }

        public static void Disc(Vector2 c, float radius)
        {
            Vector2 p = At(c);
            float q = Mathf.Max(0.75f, radius * Scale);
            Shape(new Rect(p.x - q, p.y - q, 2f * q, 2f * q), Texture2D.whiteTexture, 0f, q);
        }

        public static void Ring(Vector2 c, float radius, float thickness)
        {
            Vector2 p = At(c);
            float t = Mathf.Max(1f, thickness * Scale), q = radius * Scale + 0.5f * t;
            Shape(new Rect(p.x - q, p.y - q, 2f * q, 2f * q), Texture2D.whiteTexture, Mathf.Min(t, q), q);
        }

        /// <summary>A line with round ends and soft edges, at any angle.</summary>
        public static void Line(Vector2 from, Vector2 to, float thickness)
        {
            if (Event.current.type != EventType.Repaint) return;
            Vector2 a = At(from), d = At(to) - a;
            float len = d.magnitude;
            if (len < 0.5f) return;
            GUIStyle s = LineStyle(Mathf.Max(1f, thickness * Scale));
            float h = s.normal.background.height;
            Matrix4x4 m = GUI.matrix;
            GUI.matrix = m * Matrix4x4.TRS(a, Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg), Vector3.one);
            s.Draw(new Rect(-0.5f * h, -0.5f * h, len + h, h), GUIContent.none, false, false, false, false);
            GUI.matrix = m;
        }

        // a round dot of the line's thickness (in quarter pixels), stretched in the middle only
        static GUIStyle LineStyle(float px)
        {
            int key = Mathf.RoundToInt(px * 4f);
            GUIStyle s;
            if (s_lines.TryGetValue(key, out s) && s.normal.background != null) return s;
            float r = key * 0.125f;
            int n = 2 * Mathf.CeilToInt(r + 1f);
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false)
                { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var c = new Color32[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float x = i + 0.5f - 0.5f * n, y = j + 0.5f - 0.5f * n;
                    c[j * n + i] = new Color32(255, 255, 255, (byte)(255f * Mathf.Clamp01(r + 0.5f - Mathf.Sqrt(x * x + y * y))));
                }
            // the two middle columns are stretched: they are the line's own profile
            for (int j = 0; j < n; j++)
            {
                byte a = (byte)(255f * Mathf.Clamp01(r + 0.5f - Mathf.Abs(j + 0.5f - 0.5f * n)));
                c[j * n + n / 2 - 1].a = c[j * n + n / 2].a = a;
            }
            tex.SetPixels32(c);
            tex.Apply(false);
            s = new GUIStyle { border = new RectOffset(n / 2 - 1, n / 2 - 1, 0, 0) };
            s.normal.background = tex;
            s_lines[key] = s;
            return s;
        }

        // ---- controls

        static readonly Color Accent = new Color(0.35f, 0.75f, 1f);

        static bool Under(Rect px) { return GUI.enabled && px.Contains(Event.current.mousePosition); }

        /// <summary>A button; the chosen one of several is lit.</summary>
        public static bool Button(Rect r, string text, GUIStyle style, bool selected = false)
        {
            Rect px = Pixels(r);
            Color was = GUI.color;
            float light = Under(px) ? 0.24f : 0.14f;
            GUI.color = selected ? new Color(Accent.r, Accent.g, Accent.b, 0.38f + light * 0.5f) : new Color(1f, 1f, 1f, light);
            Shape(px, Texture2D.whiteTexture, 0f, 6f * Scale);
            if (selected)
            {
                GUI.color = Accent;
                Shape(px, Texture2D.whiteTexture, Mathf.Max(1f, 1.5f * Scale), 6f * Scale);
            }
            GUI.color = was;
            GUI.Label(px, text, style);
            return GUI.Button(px, GUIContent.none, GUIStyle.none);
        }

        public static bool Toggle(Rect r, bool on, string text, GUIStyle style)
        {
            float box = 16f, y = r.y + 0.5f * (r.height - box);
            var b = new Rect(r.x + 2f, y, box, box);
            Color was = GUI.color;
            GUI.color = on ? Accent : new Color(1f, 1f, 1f, Under(Pixels(r)) ? 0.35f : 0.22f);
            Fill(b, 4f);
            if (on)
            {
                GUI.color = new Color(0.04f, 0.06f, 0.1f);
                Line(new Vector2(b.x + 4f, b.y + 8.2f), new Vector2(b.x + 7f, b.y + 11.2f), 2f);
                Line(new Vector2(b.x + 7f, b.y + 11.2f), new Vector2(b.x + 12f, b.y + 5.2f), 2f);
            }
            GUI.color = was;
            Label(new Rect(r.x + 24f, r.y, r.width - 24f, r.height), text, style);
            return GUI.Toggle(Pixels(r), on, GUIContent.none, GUIStyle.none);
        }

        public static float Slider(Rect r, float value, float min, float max)
        {
            Rect px = Pixels(r);
            float d = Mathf.Round(14f * Scale);
            if (s_track == null) { s_track = new GUIStyle(); s_thumb = new GUIStyle(); }
            s_thumb.fixedWidth = s_thumb.fixedHeight = d;
            value = GUI.HorizontalSlider(px, value, min, max, s_track, s_thumb);
            float k = max > min ? Mathf.Clamp01((value - min) / (max - min)) : 0f;
            float x = px.x + k * (px.width - d) + 0.5f * d, y = px.y + 0.5f * d, h = Mathf.Max(2f, 4f * Scale);
            Color was = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.2f);
            Shape(new Rect(px.x, y - 0.5f * h, px.width, h), Texture2D.whiteTexture, 0f, 0.5f * h);
            GUI.color = Accent;
            Shape(new Rect(px.x, y - 0.5f * h, Mathf.Max(h, x - px.x), h), Texture2D.whiteTexture, 0f, 0.5f * h);
            GUI.color = Color.white;
            Shape(new Rect(x - 0.5f * d, y - 0.5f * d, d, d), Texture2D.whiteTexture, 0f, 0.5f * d);
            GUI.color = was;
            return value;
        }
    }
}
