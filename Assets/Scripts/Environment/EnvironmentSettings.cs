using System;

namespace SailSim
{
    [Serializable]
    public class WindSettings
    {
        public float directionDeg = 0f;        // from-direction
        public float speed = 6f;               // mean, m/s
        public float gustStrength = 0.2f;      // 0..1, fraction of mean speed
        public float gustPeriod = 12f;         // s
        public float directionVariationDeg = 8f;
        public int seed = 1;
    }

    [Serializable]
    public class WaveSettings
    {
        public float height = 0.4f;            // approx. significant wave height, m
        public float wavelength = 18f;         // dominant wavelength, m
        public bool alignWithWind = true;      // if true, directionDeg is ignored
        public float directionDeg = 0f;        // from-direction
        public float spreadDeg = 30f;
        public float steepness = 0.5f;         // 0..1 choppiness (Gerstner)
        public int waveCount = 6;              // 1..8 components
        public int seed = 1;
    }

    /// <summary>Wrapper used for JSON (de)serialisation of the environment.</summary>
    [Serializable]
    public class EnvironmentSettingsDto
    {
        public WindSettings wind;
        public WaveSettings waves;
    }
}
