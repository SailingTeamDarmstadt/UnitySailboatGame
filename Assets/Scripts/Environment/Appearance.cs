using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>
    /// The look of a world apart from its geometry: light, sky, weather, water colour. Drawn from a seed of its own,
    /// so one map can be shown under many looks; any value can also be given outright.
    ///
    /// Keys (protocol options.appearance, the config's "appearance" block; -sailsim-appearance-seed N sets only seed).
    /// Every key but seed is optional: a missing one is drawn from the seed, a given one replaces the draw.
    ///   seed           int >= 0          the draw (default 0)
    ///   time_of_day    hours 5-20        local solar time; sets the sun from a simple sun model (season and latitude
    ///                                    drawn from the seed); sun_elevation / sun_azimuth win over it
    ///   sun_elevation  deg 1-75          the sun above the horizon
    ///   sun_azimuth    deg 0-360         compass direction of the sun (0 north, 90 east)
    ///   cloud_cover    0-1               0 clear, 0.3 scattered, 0.7 broken, 1 overcast
    ///   visibility     m 150-2500        where the fog swallows everything (fog end)
    ///   haze           0-1               milky horizon, fog starting closer
    ///   rain           0-1               falling rain round the camera, darker grey sky (0.6+ only under cloud)
    ///   water_color    name or [r,g,b]   the deep water: blue, teal, green, brown, dark, or 0-1 rgb
    ///   turbidity      0-1               0 clear (sand shows to 4 m), 1 murky (no bottom seen)
    ///   exposure       0.6-1.4           overall brightness (default 1)
    /// </summary>
    [Serializable]
    public class AppearanceSpec
    {
        public int seed;
        public float? timeOfDay, sunElevation, sunAzimuth, cloudCover, visibility, haze, rain, turbidity, exposure;
        public Color? waterColor;
        public string waterName;

        public static readonly string[] Keys = { "seed", "time_of_day", "sun_elevation", "sun_azimuth", "cloud_cover",
            "visibility", "haze", "rain", "water_color", "turbidity", "exposure" };

        public static readonly string[] WaterNames = { "blue", "teal", "green", "brown", "dark" };

        /// <summary>options.appearance (protocol) or the config's appearance block, checked; ArgumentException if not valid.</summary>
        public static AppearanceSpec Parse(Dictionary<string, object> d, string where)
        {
            var s = new AppearanceSpec();
            if (d == null) return s;
            foreach (string k in d.Keys)
                if (Array.IndexOf(Keys, k) < 0)
                    throw new ArgumentException(where + ": unknown key '" + k + "' (known: " + string.Join(", ", Keys) + ")");
            if (d.ContainsKey("seed"))
            {
                double v = Num(d, "seed", where, 0, int.MaxValue);
                if (Math.Floor(v) != v) throw new ArgumentException(where + ".seed must be a whole number");
                s.seed = (int)v;
            }
            s.timeOfDay = Opt(d, "time_of_day", where, 5, 20);
            s.sunElevation = Opt(d, "sun_elevation", where, 1, 75);
            s.sunAzimuth = Opt(d, "sun_azimuth", where, 0, 360);
            s.cloudCover = Opt(d, "cloud_cover", where, 0, 1);
            s.visibility = Opt(d, "visibility", where, 150, 2500);
            s.haze = Opt(d, "haze", where, 0, 1);
            s.rain = Opt(d, "rain", where, 0, 1);
            s.turbidity = Opt(d, "turbidity", where, 0, 1);
            s.exposure = Opt(d, "exposure", where, 0.6, 1.4);
            object w;
            if (d.TryGetValue("water_color", out w) && w != null)
            {
                var name = w as string;
                var list = w as System.Collections.IList;
                if (name != null)
                {
                    name = name.Trim().ToLowerInvariant();
                    if (Array.IndexOf(WaterNames, name) < 0)
                        throw new ArgumentException(where + ".water_color must be one of " + string.Join(", ", WaterNames) + " or [r, g, b], got '" + name + "'");
                    s.waterName = name;
                }
                else if (list != null && list.Count == 3)
                {
                    var c = new float[3];
                    for (int i = 0; i < 3; i++)
                    {
                        double v;
                        if (!TryNumber(list[i], out v) || v < 0 || v > 1)
                            throw new ArgumentException(where + ".water_color: [r, g, b] each in [0, 1]");
                        c[i] = (float)v;
                    }
                    s.waterColor = new Color(c[0], c[1], c[2], 1f);
                }
                else throw new ArgumentException(where + ".water_color must be a name or [r, g, b]");
            }
            return s;
        }

        static float? Opt(Dictionary<string, object> d, string key, string where, double min, double max)
        {
            if (!d.ContainsKey(key) || d[key] == null) return null;
            return (float)Num(d, key, where, min, max);
        }

        static double Num(Dictionary<string, object> d, string key, string where, double min, double max)
        {
            double v;
            if (!TryNumber(d[key], out v)) throw new ArgumentException(where + "." + key + " must be a number");
            if (double.IsNaN(v) || v < min || v > max)
                throw new ArgumentException(where + "." + key + " must be in [" + min.ToString(CultureInfo.InvariantCulture) + ", "
                    + max.ToString(CultureInfo.InvariantCulture) + "], got " + v.ToString(CultureInfo.InvariantCulture));
            return v;
        }

        static bool TryNumber(object o, out double v)
        {
            v = 0;
            if (o == null || o is bool || o is string) return false;
            try { v = Convert.ToDouble(o, CultureInfo.InvariantCulture); return true; }
            catch (Exception) { return false; }
        }

        /// <summary>The look this spec gives on a map of this setting ("open", "lake", "river", "coast"). Deterministic.</summary>
        public AppearanceLook Resolve(string setting)
        {
            return AppearanceLook.Draw(this, setting ?? "open");
        }
    }

    /// <summary>A resolved look: what was drawn, and the colours and lights it gives.</summary>
    public class AppearanceLook
    {
        // ---- what was drawn (ground truth for clients)
        public int seed;
        public string weather;              // clear, fair, broken, overcast, hazy, fog, rain
        public float timeOfDay;             // h, local solar time (NaN when the sun was given outright)
        public float sunElevation, sunAzimuth;
        public float cloudCover, visibility, haze, rain, turbidity, exposure;
        public string waterName;            // blue, teal, green, brown, dark, or custom
        public Color waterColor;            // the deep water's own colour (unlit)

        // ---- what that gives
        public Vector3 toSun;
        public Color sunColor;
        public float sunIntensity, shadowStrength;
        public Color zenith, horizon, glow;
        public float glowStrength, sunDisc;
        public Color ambientSky, ambientEquator, ambientGround;
        public Color cloudDark, cloudLit;
        public float cloudBrightness, overcast;
        public float fogStart, fogEnd;
        public Color deep, shallow, crest, waterSky, waterLight, shallowTint, sand, sss;
        public float shallowDepth, lightFloor;
        public float skyGradient, fogginess;
        public Color rainColor;
        public bool navLights;              // sea marks and boats lit: dusk, and by day in poor visibility (KVR rule 20)
        public bool houseLights;            // street lamps on, windows lit: when it is dark

        // ---- the draw

        /// <summary>A tiny deterministic generator (no UnityEngine.Random: the look must not depend on anything else).</summary>
        struct Rng
        {
            uint _s;
            public Rng(int seed, uint salt) { _s = (uint)seed * 2654435761u ^ salt * 0x9E3779B9u ^ 0x5A17A5EEu; Next(); Next(); }
            public uint Next() { _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5; return _s; }
            public float U() { return (Next() & 0xFFFFFF) / 16777216f; }
            public float R(float a, float b) { return a + (b - a) * U(); }
        }

        static float S(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }

        public static AppearanceLook Draw(AppearanceSpec spec, string setting)
        {
            var L = new AppearanceLook { seed = spec.seed };
            var rng = new Rng(spec.seed, 0xA11CEu);

            // ---- weather
            float w = rng.U();
            float cloud, haze, vis, rain = 0f;
            if (w < 0.30f) { L.weather = "clear"; cloud = rng.R(0f, 0.15f); haze = rng.R(0f, 0.25f); vis = rng.R(1600f, 2500f); }
            else if (w < 0.52f) { L.weather = "fair"; cloud = rng.R(0.2f, 0.5f); haze = rng.R(0.05f, 0.35f); vis = rng.R(1300f, 2500f); }
            else if (w < 0.66f) { L.weather = "broken"; cloud = rng.R(0.55f, 0.85f); haze = rng.R(0.1f, 0.4f); vis = rng.R(1000f, 2200f); }
            else if (w < 0.78f) { L.weather = "overcast"; cloud = rng.R(0.9f, 1f); haze = rng.R(0.2f, 0.6f); vis = rng.R(700f, 1800f); }
            else if (w < 0.87f) { L.weather = "hazy"; cloud = rng.R(0f, 0.4f); haze = rng.R(0.6f, 1f); vis = rng.R(500f, 1100f); }
            else if (w < 0.93f) { L.weather = "fog"; cloud = rng.R(0.6f, 1f); haze = rng.R(0.8f, 1f); vis = rng.R(150f, 450f); }
            else { L.weather = "rain"; cloud = rng.R(0.85f, 1f); haze = rng.R(0.4f, 0.8f); vis = rng.R(350f, 1100f); rain = rng.R(0.35f, 1f); }

            // ---- the sun: a simple sun model (latitude and season from the seed), daylight hours weighted to the
            // mornings and evenings (low sun: glare and long shadows are what a camera finds hard)
            float lat = rng.R(30f, 58f) * Mathf.Deg2Rad;
            float decl = rng.R(-12f, 23f) * Mathf.Deg2Rad;
            float hour = 12f, elev = 45f, az = 180f;
            for (int k = 0; k < 12; k++)
            {
                float u = rng.U();
                // half the draws within 3 h of sunrise or sunset
                float dayLen = DayLength(lat, decl);
                float rise = 12f - dayLen * 0.5f, set = 12f + dayLen * 0.5f;
                if (u < 0.25f) hour = rise + rng.R(0.3f, 3f);
                else if (u < 0.5f) hour = set - rng.R(0.3f, 3f);
                else hour = rng.R(rise + 1f, set - 1f);
                SunAt(lat, decl, hour, out elev, out az);
                if (elev >= 2f) break;
            }
            float timeOfDay = hour;

            // ---- water
            float turb;
            string wname;
            Color wc = WaterFor(setting, ref rng, out wname, out turb);

            // ---- the spec's own values win
            if (spec.timeOfDay.HasValue)
            {
                timeOfDay = spec.timeOfDay.Value;
                SunAt(lat, decl, timeOfDay, out elev, out az);
                elev = Mathf.Max(1f, elev);
            }
            if (spec.sunElevation.HasValue || spec.sunAzimuth.HasValue) timeOfDay = float.NaN;
            if (spec.sunElevation.HasValue) elev = spec.sunElevation.Value;
            if (spec.sunAzimuth.HasValue) az = spec.sunAzimuth.Value;
            if (spec.cloudCover.HasValue) cloud = spec.cloudCover.Value;
            if (spec.visibility.HasValue) vis = spec.visibility.Value;
            if (spec.haze.HasValue) haze = spec.haze.Value;
            if (spec.rain.HasValue) rain = spec.rain.Value;
            if (spec.turbidity.HasValue) turb = spec.turbidity.Value;
            if (spec.waterName != null) { wname = spec.waterName; wc = Named(wname); }
            if (spec.waterColor.HasValue) { wname = "custom"; wc = spec.waterColor.Value; }
            float exposure = spec.exposure ?? rng.R(0.92f, 1.08f);
            if (spec.cloudCover.HasValue || spec.rain.HasValue || spec.visibility.HasValue || spec.haze.HasValue)
                L.weather = Classify(cloud, haze, vis, rain);

            L.timeOfDay = timeOfDay;
            L.sunElevation = elev;
            L.sunAzimuth = Mathf.Repeat(az, 360f);
            L.cloudCover = cloud;
            L.visibility = vis;
            L.haze = haze;
            L.rain = rain;
            L.turbidity = turb;
            L.exposure = exposure;
            L.waterName = wname;
            L.waterColor = wc;
            L.Derive();
            return L;
        }

        static string Classify(float cloud, float haze, float vis, float rain)
        {
            if (rain > 0.2f) return "rain";
            if (vis < 500f) return "fog";
            if (cloud >= 0.88f) return "overcast";
            if (haze >= 0.6f) return "hazy";
            if (cloud >= 0.52f) return "broken";
            if (cloud >= 0.18f) return "fair";
            return "clear";
        }

        static float DayLength(float lat, float decl)
        {
            float c = -Mathf.Tan(lat) * Mathf.Tan(decl);
            return 2f * Mathf.Acos(Mathf.Clamp(c, -1f, 1f)) * Mathf.Rad2Deg / 15f;
        }

        /// <summary>Sun elevation and compass azimuth (deg) at a solar hour, latitude and declination (rad).</summary>
        static void SunAt(float lat, float decl, float hour, out float elev, out float az)
        {
            float H = (hour - 12f) * 15f * Mathf.Deg2Rad;
            float sinE = Mathf.Sin(lat) * Mathf.Sin(decl) + Mathf.Cos(lat) * Mathf.Cos(decl) * Mathf.Cos(H);
            float e = Mathf.Asin(Mathf.Clamp(sinE, -1f, 1f));
            float cosA = (Mathf.Sin(decl) - Mathf.Sin(e) * Mathf.Sin(lat)) / Mathf.Max(1e-4f, Mathf.Cos(e) * Mathf.Cos(lat));
            float a = Mathf.Acos(Mathf.Clamp(cosA, -1f, 1f)) * Mathf.Rad2Deg;   // from north, through east
            if (H > 0f) a = 360f - a;
            elev = e * Mathf.Rad2Deg;
            az = a;
        }

        static Color Named(string n)
        {
            switch (n)
            {
                case "teal": return new Color(0.02f, 0.17f, 0.21f);
                case "green": return new Color(0.05f, 0.16f, 0.12f);
                case "brown": return new Color(0.15f, 0.13f, 0.07f);
                case "dark": return new Color(0.02f, 0.06f, 0.09f);
            }
            return new Color(0.02f, 0.13f, 0.24f);   // blue: the default deep colour
        }

        static Color WaterFor(string setting, ref Rng rng, out string name, out float turb)
        {
            float u = rng.U();
            switch (setting)
            {
                case "river":
                    if (u < 0.45f) { name = "brown"; turb = rng.R(0.6f, 1f); }
                    else if (u < 0.85f) { name = "green"; turb = rng.R(0.45f, 0.9f); }
                    else { name = "dark"; turb = rng.R(0.4f, 0.8f); }
                    break;
                case "lake":
                    if (u < 0.4f) { name = "green"; turb = rng.R(0.3f, 0.8f); }
                    else if (u < 0.7f) { name = "dark"; turb = rng.R(0.2f, 0.6f); }
                    else if (u < 0.85f) { name = "teal"; turb = rng.R(0.1f, 0.4f); }
                    else { name = "brown"; turb = rng.R(0.5f, 0.9f); }
                    break;
                case "coast":
                    if (u < 0.45f) { name = "teal"; turb = rng.R(0f, 0.3f); }
                    else if (u < 0.8f) { name = "blue"; turb = rng.R(0f, 0.3f); }
                    else { name = "green"; turb = rng.R(0.25f, 0.6f); }
                    break;
                default:
                    if (u < 0.65f) { name = "blue"; turb = rng.R(0f, 0.25f); }
                    else if (u < 0.85f) { name = "teal"; turb = rng.R(0f, 0.3f); }
                    else { name = "dark"; turb = rng.R(0.1f, 0.4f); }
                    break;
            }
            Color c = Named(name);
            // a little of its own: +-15 % brightness, a slight hue shift
            float b = rng.R(0.85f, 1.15f);
            return new Color(Mathf.Clamp01(c.r * b * rng.R(0.9f, 1.1f)), Mathf.Clamp01(c.g * b), Mathf.Clamp01(c.b * b * rng.R(0.9f, 1.1f)), 1f);
        }

        // ---- what the drawn values give (colours in gamma space, like the rest of the project)

        void Derive()
        {
            float e = sunElevation;
            float low = 1f - S(2f, 25f, e);                 // 1 at the horizon, 0 from 25 deg up
            float day = S(-1f, 22f, e);                      // how much daylight
            overcast = Mathf.Max(S(0.62f, 1f, cloudCover), S(0.05f, 0.35f, rain));
            fogginess = 1f - S(300f, 1200f, visibility);
            skyGradient = Mathf.Lerp(0.5f, 2.2f, Mathf.Max(0.4f * haze, fogginess));
            float ex = exposure;

            float er = e * Mathf.Deg2Rad, ar = sunAzimuth * Mathf.Deg2Rad;
            toSun = new Vector3(Mathf.Sin(ar) * Mathf.Cos(er), Mathf.Sin(er), Mathf.Cos(ar) * Mathf.Cos(er)).normalized;

            // sun: warm and weak when low, dimmed by cloud, haze and fog
            Color high = new Color(1f, 0.96f, 0.88f);
            Color mid = new Color(1f, 0.84f, 0.64f);
            Color red = new Color(1f, 0.52f, 0.26f);
            sunColor = low > 0.5f ? Color.Lerp(mid, red, (low - 0.5f) * 2f) : Color.Lerp(high, mid, low * 2f);
            float direct = Mathf.Lerp(0.45f, 1.1f, S(2f, 35f, e));
            direct *= 1f - 0.85f * overcast;
            direct *= 1f - 0.35f * Mathf.Max(haze * 0.6f, fogginess);
            direct *= 1f - 0.25f * S(0.3f, 0.8f, cloudCover) * (1f - overcast);   // broken cloud: the sun now and then
            sunIntensity = direct * ex;
            shadowStrength = Mathf.Lerp(1f, 0.15f, Mathf.Max(overcast, fogginess * 0.7f));
            sunDisc = (1f - overcast) * (1f - 0.8f * fogginess);

            // sky
            float bright = Mathf.Lerp(0.5f, 1f, day) * Mathf.Lerp(1f, 0.78f, overcast) * Mathf.Lerp(1f, 0.85f, S(0.3f, 1f, rain)) * ex;
            Color clearZen = Color.Lerp(new Color(0.24f, 0.45f, 0.80f), new Color(0.20f, 0.30f, 0.58f), low);
            Color clearHor = Color.Lerp(new Color(0.70f, 0.80f, 0.90f), new Color(0.78f, 0.74f, 0.74f), low);
            Color grey = Color.Lerp(new Color(0.66f, 0.68f, 0.71f), new Color(0.46f, 0.49f, 0.54f), S(0.2f, 1f, rain));
            Color hazeCol = Color.Lerp(new Color(0.80f, 0.81f, 0.81f), new Color(0.86f, 0.78f, 0.70f), low * (1f - overcast));
            zenith = Color.Lerp(clearZen, grey * 0.92f, overcast);
            zenith = Color.Lerp(zenith, hazeCol * 0.9f, 0.35f * haze + 0.5f * fogginess);
            horizon = Color.Lerp(clearHor, grey, overcast);
            horizon = Color.Lerp(horizon, hazeCol, Mathf.Max(0.6f * haze, 0.85f * fogginess));
            zenith *= bright;
            horizon *= bright;
            if (overcast > 0f) zenith = Color.Lerp(zenith, grey * bright * 0.92f, overcast * 0.5f);
            glow = Color.Lerp(new Color(1f, 0.62f, 0.32f), new Color(1f, 0.85f, 0.65f), 1f - low) * bright * 1.05f;
            glowStrength = (0.25f + 0.75f * low) * (1f - 0.8f * overcast) * (1f - 0.6f * fogginess);

            // clouds
            cloudLit = Color.Lerp(new Color(1f, 0.98f, 0.95f), new Color(1f, 0.78f, 0.6f), low);
            cloudDark = Color.Lerp(new Color(0.62f, 0.65f, 0.7f), new Color(0.45f, 0.43f, 0.48f), low);
            cloudDark = Color.Lerp(cloudDark, grey * 0.9f, overcast);
            cloudLit = Color.Lerp(cloudLit, grey * 1.15f, overcast * 0.6f);
            cloudBrightness = bright * Mathf.Lerp(1f, 0.85f, S(0.3f, 1f, rain));

            // ambient (trilight): sky above, horizon round, the water below
            float amb = Mathf.Lerp(0.45f, 1f, day) * ex;
            ambientSky = Color.Lerp(zenith, horizon, 0.3f + 0.4f * overcast) * 0.85f;
            ambientEquator = horizon * 0.7f;
            ambientGround = new Color(0.16f, 0.18f, 0.2f) * amb;

            // fog: as far as one can see
            fogEnd = visibility;
            fogStart = visibility * Mathf.Lerp(0.16f, 0.03f, Mathf.Max(haze, fogginess));

            // water: the deep colour lit by the day, sky reflection from the sky itself
            float lightLevel = Mathf.Lerp(0.55f, 1f, day) * Mathf.Lerp(1f, 0.8f, overcast) * ex;
            Color tint = Color.Lerp(Color.white, new Color(1f, 0.88f, 0.75f), low * (1f - overcast));
            Color wcol = waterColor;
            float lum = 0.3f * wcol.r + 0.59f * wcol.g + 0.11f * wcol.b;
            wcol = Color.Lerp(wcol, new Color(lum, lum, lum) * 1.1f, 0.35f * overcast);   // grey days, greyer water
            deep = wcol * lightLevel * tint;
            shallow = Color.Lerp(waterColor * 2.6f, new Color(0.08f, 0.40f, 0.50f), 0.4f) * lightLevel * tint;
            crest = Color.Lerp(horizon, new Color(0.60f, 0.80f, 0.85f) * lightLevel, 0.5f);
            waterSky = zenith;
            waterLight = new Color(1f, 1f, 1f) * Mathf.Lerp(0.55f, 1f, day) * Mathf.Lerp(1f, 0.82f, overcast) * ex * tint;
            // what the bottom looks like through the water: clear = turquoise over sand, murky = the water's own colour
            Color clearShallow = new Color(0.10f, 0.55f, 0.55f);
            Color murky = waterColor * 2.2f + new Color(0.02f, 0.03f, 0.01f);
            shallowTint = Color.Lerp(clearShallow, murky, S(0f, 0.7f, turbidity)) * lightLevel * tint;
            sand = new Color(0.80f, 0.74f, 0.56f);
            sss = Color.Lerp(new Color(0.05f, 0.42f, 0.36f), murky, turbidity);
            shallowDepth = Mathf.Lerp(4f, 0.8f, turbidity);
            lightFloor = Mathf.Lerp(0.55f, 1f, day) * Mathf.Lerp(1f, 0.85f, overcast) * ex;
            // lamps: the sun never sets here, so a low sun, or a higher one behind thick cloud and fog, counts as dusk
            float light = day * Mathf.Lerp(1f, 0.6f, overcast) * Mathf.Lerp(1f, 0.8f, S(0.3f, 1f, rain)) * Mathf.Lerp(1f, 0.6f, fogginess);
            houseLights = light < 0.45f;
            navLights = houseLights || visibility < 1000f;
            rainColor = Color.Lerp(horizon, Color.white * bright, 0.35f);
        }

        /// <summary>Linear fog distances for Unity's own fog (Standard materials: buoys, boats, hazards).</summary>
        public Color FogColor { get { return horizon; } }
    }

    /// <summary>Applies an <see cref="AppearanceSpec"/> to the scene. Null = the look the game always had.</summary>
    public static class Appearance
    {
        /// <summary>The spec in use, or null for the default look.</summary>
        public static AppearanceSpec Current { get; private set; }
        /// <summary>The resolved look in use, or null for the default look (WaterSurface and the rain read it).</summary>
        public static AppearanceLook Look { get; private set; }

        static Material s_sky;
        static Cubemap s_reflection;

        static readonly int IdSkyOn = Shader.PropertyToID("_SailSimSkyOn");
        static readonly int IdZenith = Shader.PropertyToID("_SailSimSkyZenith");
        static readonly int IdHorizon = Shader.PropertyToID("_SailSimSkyHorizon");
        static readonly int IdGlow = Shader.PropertyToID("_SailSimSkyGlow");
        static readonly int IdSunDir = Shader.PropertyToID("_SailSimSunDirG");
        static readonly int IdSunColor = Shader.PropertyToID("_SailSimSunColorG");
        static readonly int IdCloud = Shader.PropertyToID("_SailSimCloud");
        static readonly int IdCloudDark = Shader.PropertyToID("_SailSimCloudDark");
        static readonly int IdCloudLit = Shader.PropertyToID("_SailSimCloudLit");
        static readonly int IdHaze = Shader.PropertyToID("_SailSimHaze");
        static readonly int IdLightFloor = Shader.PropertyToID("_SailSimLightFloor");
        static readonly int IdRain = Shader.PropertyToID("_SailSimRain");
        static readonly int IdRainColor = Shader.PropertyToID("_SailSimRainColor");

        /// <summary>Called once per world, after the sun exists and before the islands and water are built.</summary>
        public static void Apply(AppearanceSpec spec, RaceMapDefinition map)
        {
            Current = spec;
            if (spec == null)
            {
                // the default look: the scene's own sky, light and ambient (a scene load restores those); only the
                // globals outlive a scene, so put them back
                Look = null;
                Lamps.Apply(null);
                Shader.SetGlobalFloat(IdSkyOn, 0f);
                Shader.SetGlobalFloat(IdLightFloor, 1f);
                Shader.SetGlobalVector(IdRain, Vector4.zero);
                return;
            }
            AppearanceLook L = spec.Resolve(map != null ? map.setting : "open");
            Look = L;
            Lamps.Apply(L);

            // sun
            Light sun = RenderSettings.sun;
            if (sun != null)
            {
                sun.transform.rotation = Quaternion.LookRotation(-L.toSun, Vector3.up);
                sun.color = L.sunColor;
                sun.intensity = L.sunIntensity;
                sun.shadowStrength = L.shadowStrength;
            }

            // sky
            if (s_sky == null)
            {
                Shader sh = Shader.Find("SailSim/Sky");
                if (sh != null) s_sky = new Material(sh) { name = "SailSimSky" };
            }
            if (s_sky != null) RenderSettings.skybox = s_sky;
            Shader.SetGlobalFloat(IdSkyOn, 1f);
            Shader.SetGlobalVector(IdZenith, L.zenith);
            Shader.SetGlobalVector(IdHorizon, L.horizon);
            Shader.SetGlobalVector(IdGlow, new Vector4(L.glow.r, L.glow.g, L.glow.b, L.glowStrength));
            Shader.SetGlobalVector(IdSunDir, L.toSun);
            Color sc = L.sunColor * Mathf.Lerp(0.8f, 1.1f, Mathf.Clamp01(L.sunIntensity));
            Shader.SetGlobalVector(IdSunColor, new Vector4(sc.r, sc.g, sc.b, L.sunDisc));
            Shader.SetGlobalVector(IdCloud, new Vector4(L.cloudCover, L.overcast, L.cloudBrightness, L.seed % 997 * 37f));
            Shader.SetGlobalVector(IdCloudDark, L.cloudDark);
            Shader.SetGlobalVector(IdCloudLit, L.cloudLit);
            Shader.SetGlobalVector(IdHaze, new Vector4(L.haze, 0.08f, L.skyGradient, L.fogginess));
            Shader.SetGlobalFloat(IdLightFloor, L.lightFloor);
            Shader.SetGlobalVector(IdRain, new Vector4(L.rain, 7f, 0f, 0f));
            Shader.SetGlobalVector(IdRainColor, L.rainColor);

            // ambient light: sky, horizon, water
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = L.ambientSky;
            RenderSettings.ambientEquatorColor = L.ambientEquator;
            RenderSettings.ambientGroundColor = L.ambientGround;
            RenderSettings.ambientIntensity = 1f;

            // reflections on shiny things (boats, buoys): a small cube of the sky without clouds
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = ReflectionCube(L);
            RenderSettings.reflectionIntensity = Mathf.Lerp(1f, 0.6f, L.overcast);

            // Unity's fog for everything not drawn with the SailSim water and terrain shaders (buoys, boats, hazards)
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = L.FogColor;
            RenderSettings.fogStartDistance = L.fogStart;
            RenderSettings.fogEndDistance = L.fogEnd;

            if (L.rain > 0.01f) RainCurtain.Ensure();
        }

        static Cubemap ReflectionCube(AppearanceLook L)
        {
            const int n = 16;
            if (s_reflection == null) s_reflection = new Cubemap(n, TextureFormat.RGBA32, false) { name = "SailSimSkyReflection" };
            var px = new Color[n * n];
            for (int f = 0; f < 6; f++)
            {
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                        Vector3 d;
                        switch (f)
                        {
                            case 0: d = new Vector3(1f, -v, -u); break;    // +X
                            case 1: d = new Vector3(-1f, -v, u); break;    // -X
                            case 2: d = new Vector3(u, 1f, v); break;      // +Y
                            case 3: d = new Vector3(u, -1f, -v); break;    // -Y
                            case 4: d = new Vector3(u, -v, 1f); break;     // +Z
                            default: d = new Vector3(-u, -v, -1f); break;  // -Z
                        }
                        d.Normalize();
                        Color c = d.y >= 0f ? Color.Lerp(L.horizon, L.zenith, Mathf.Sqrt(d.y)) : Color.Lerp(L.horizon, L.deep * 1.5f, Mathf.Clamp01(-d.y * 3f));
                        c.a = 1f;
                        px[y * n + x] = c;
                    }
                s_reflection.SetPixels(px, (CubemapFace)f);
            }
            s_reflection.Apply(false);
            return s_reflection;
        }

        /// <summary>loaded.appearance: what was drawn (sun, sky, weather), or null for the default look.</summary>
        public static object ProtocolJson()
        {
            AppearanceLook L = Look;
            if (L == null) return null;
            var d = new Dictionary<string, object>
            {
                { "seed", L.seed },
                { "weather", L.weather },
                { "time_of_day", float.IsNaN(L.timeOfDay) ? null : (object)R2(L.timeOfDay) },
                { "sun_elevation", R2(L.sunElevation) },
                { "sun_azimuth", R2(L.sunAzimuth) },
                { "cloud_cover", R2(L.cloudCover) },
                { "visibility", Math.Round(L.visibility) },
                { "haze", R2(L.haze) },
                { "rain", R2(L.rain) },
                { "water_color", L.waterName },
                { "water_rgb", new List<object> { R2(L.waterColor.r), R2(L.waterColor.g), R2(L.waterColor.b) } },
                { "turbidity", R2(L.turbidity) },
                { "exposure", R2(L.exposure) },
            };
            return d;
        }

        static double R2(float v) { return Math.Round(v, 2); }
    }
}
