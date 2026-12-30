using System;
using System.Globalization;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// The conditions drawn with "Random conditions" on (at the start, and again with T): light and weather, wind and waves, drawn from
    /// a seed. Kept to what the courses can be sailed in: the wind stays near the direction the map is laid for, waves
    /// grow with the wind, and the fog never closes in on the next mark altogether.
    /// </summary>
    public class RaceConditions
    {
        public const float MaxShift = 15f;              // deg either side of the map's wind
        public const float MinWind = 6f, MaxWind = 10f; // m/s
        public const float MinVisibility = 350f;        // m
        public const float MinSun = 5f;                 // deg above the horizon

        public int seed;
        public float windDirectionDeg, windSpeed, gustStrength, waveHeight, wavelength;
        public AppearanceSpec appearance;
        public string weather;

        /// <summary>Deterministic: the same seed on the same map gives the same conditions.</summary>
        public static RaceConditions Draw(int seed, float mapWindDeg, string setting)
        {
            var r = new System.Random(seed);
            Func<float, float, float> R = (a, b) => a + (b - a) * (float)r.NextDouble();
            var c = new RaceConditions { seed = seed };
            c.windDirectionDeg = Mathf.Repeat(mapWindDeg + R(-MaxShift, MaxShift), 360f);
            c.windSpeed = R(MinWind, MaxWind);
            c.gustStrength = R(0.1f, 0.35f);
            float t = Mathf.InverseLerp(MinWind, MaxWind, c.windSpeed);
            c.waveHeight = Mathf.Lerp(0.25f, 0.7f, t) * R(0.7f, 1.3f);
            c.wavelength = Mathf.Lerp(14f, 24f, t) * R(0.9f, 1.1f);
            c.appearance = new AppearanceSpec { seed = r.Next() };
            AppearanceLook look = c.appearance.Resolve(setting);
            if (look.visibility < MinVisibility) c.appearance.visibility = MinVisibility;
            if (look.sunElevation < MinSun)
            {
                c.appearance.sunElevation = MinSun;
                c.appearance.sunAzimuth = look.sunAzimuth;
            }
            c.weather = c.appearance.Resolve(setting).weather;
            return c;
        }

        public void Apply(EnvironmentManager env, RaceMapDefinition map)
        {
            env.wind.directionDeg = windDirectionDeg;
            env.wind.speed = windSpeed;
            env.wind.gustStrength = gustStrength;
            env.wind.seed = seed;
            env.waves.height = waveHeight;
            env.waves.wavelength = wavelength;
            env.waves.seed = unchecked(seed + 1);
            env.MarkDirty();
            Appearance.Apply(appearance, map);
        }

        /// <summary>What was drawn: "fair, 8.4 m/s, waves 0.5 m".</summary>
        public string Summary { get { return Text(windSpeed, waveHeight); } }

        /// <summary>For the HUD: the same with the wind and waves as they are now (the Esc menu's sliders still work).</summary>
        public string Now(EnvironmentManager env) { return env == null ? Summary : Text(env.wind.speed, env.waves.height); }

        string Text(float wind, float waves)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}, {1:F1} m/s, waves {2:F1} m", weather, wind, waves);
        }
    }
}
