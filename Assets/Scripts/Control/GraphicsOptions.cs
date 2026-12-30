using System.Globalization;
using UnityEngine;

namespace SailSim
{
    public enum GraphicsLevel { Low = 0, Medium = 1, High = 2 }

    /// <summary>
    /// How much the picture may cost: a level (Low, Medium, High) and a limit on the frames per second. The Esc menu
    /// sets both and they are remembered (PlayerPrefs). Only the picture changes, never the simulation.
    ///
    /// Checks, recordings and the protocol server (batch mode, a running server, a set Time.captureDeltaTime) take
    /// neither: they render as the project's quality settings say, as fast as they can, whatever this player chose.
    /// Command line, there too: -sailsim-graphics low|medium|high, -sailsim-fps N (0 = the display's rate).
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public class GraphicsOptions : MonoBehaviour
    {
        /// <summary>The limits the menu offers; 0 = as many as the display shows.</summary>
        public static readonly int[] Limits = { 30, 60, 120, 0 };
        /// <summary>Frames per second while another program is in front.</summary>
        public const int BackgroundRate = 10;

        public const string LevelArg = "-sailsim-graphics", LimitArg = "-sailsim-fps";
        const string LevelKey = "SailSim.Graphics", LimitKey = "SailSim.FrameLimit";
        const string SimpleWater = "SAILSIM_WATER_SIMPLE";

        public static GraphicsLevel Level { get; private set; }
        public static int Limit { get; private set; }
        /// <summary>Frames per second just now, smoothed.</summary>
        public static float Measured { get; private set; }

        static bool s_levelArg, s_limitArg;

        // what the project's quality level says, put back at the end (the editor would keep the changes)
        UnityEngine.ShadowQuality _shadows;
        int _cascades, _vSync, _rate;
        float _shadowDistance, _lodBias;
        bool _levelOn;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var go = new GameObject("Graphics options");
            DontDestroyOnLoad(go);
            go.AddComponent<GraphicsOptions>();
        }

        static bool Web { get { return Application.platform == RuntimePlatform.WebGLPlayer; } }

        /// <summary>Nobody is watching live: a check, a recording or a protocol server.</summary>
        static bool Automated
        {
            get { return Application.isBatchMode || Protocol.ProtocolServer.Instance != null || Time.captureDeltaTime > 0f; }
        }

        void Awake()
        {
            _shadows = QualitySettings.shadows;
            _cascades = QualitySettings.shadowCascades;
            _shadowDistance = QualitySettings.shadowDistance;
            _lodBias = QualitySettings.lodBias;
            _vSync = QualitySettings.vSyncCount;
            _rate = Application.targetFrameRate;

            Level = (GraphicsLevel)Mathf.Clamp(PlayerPrefs.GetInt(LevelKey, (int)(Web ? GraphicsLevel.Medium : GraphicsLevel.High)), 0, 2);
            Limit = PlayerPrefs.GetInt(LimitKey, 60);
            if (System.Array.IndexOf(Limits, Limit) < 0) Limit = 60;
            ReadArgs();
            WaterQuality.ReadArgs();
        }

        static void ReadArgs()
        {
            s_levelArg = s_limitArg = false;
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                string v = a[i + 1].ToLowerInvariant();
                if (a[i] == LevelArg)
                {
                    s_levelArg = true;
                    if (v == "low") Level = GraphicsLevel.Low;
                    else if (v == "medium") Level = GraphicsLevel.Medium;
                    else if (v == "high") Level = GraphicsLevel.High;
                    else { s_levelArg = false; Debug.LogWarning("SailSim: " + LevelArg + " " + v + ": use low, medium or high"); }
                }
                else if (a[i] == LimitArg)
                {
                    int n;
                    s_limitArg = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n >= 0;
                    if (s_limitArg) Limit = n;
                    else Debug.LogWarning("SailSim: " + LimitArg + " " + v + ": use a number, 0 for the display's rate");
                }
            }
        }

        public static void SetLevel(GraphicsLevel level)
        {
            Level = level;
            PlayerPrefs.SetInt(LevelKey, (int)level);
            PlayerPrefs.Save();
        }

        public static void SetLimit(int framesPerSecond)
        {
            Limit = framesPerSecond;
            PlayerPrefs.SetInt(LimitKey, framesPerSecond);
            PlayerPrefs.Save();
        }

        void Update()
        {
            if (Time.unscaledDeltaTime > 0f)
                Measured = Measured <= 0f ? 1f / Time.unscaledDeltaTime : Mathf.Lerp(Measured, 1f / Time.unscaledDeltaTime, 0.05f);
            // looked at every frame, so that whatever starts or ends (a server, a recording) is noticed
            bool level = !Automated || s_levelArg;
            if (level) ApplyLevel();
            else if (_levelOn) RestoreLevel();
            _levelOn = level;
            if (!Automated || s_limitArg) ApplyLimit();
            else SetRate(-1, _vSync);
        }

        // What each part costs was measured one by one (README, Graphics settings): the water's shader by far the most,
        // then shadows and the reflection. Anti-aliasing is nearly free and stays.
        static void ApplyLevel()
        {
            bool high = Level == GraphicsLevel.High, low = Level == GraphicsLevel.Low;
            QualitySettings.shadows = low ? UnityEngine.ShadowQuality.Disable : UnityEngine.ShadowQuality.All;
            QualitySettings.shadowCascades = high ? 4 : 2;
            QualitySettings.shadowDistance = high ? 150f : 70f;
            QualitySettings.lodBias = high ? 2f : low ? 0.7f : 1.2f;
            WaterQuality.SetLevel(!low, high ? 0.5f : 0.25f, high ? 32 : low ? 8 : 16);
            if (high) Shader.DisableKeyword(SimpleWater); else Shader.EnableKeyword(SimpleWater);
        }

        void RestoreLevel()
        {
            QualitySettings.shadows = _shadows;
            QualitySettings.shadowCascades = _cascades;
            QualitySettings.shadowDistance = _shadowDistance;
            QualitySettings.lodBias = _lodBias;
            WaterQuality.SetLevel(true, Web ? 0.25f : 0.5f, WaterEffects.MaxFoamObjects);
            Shader.DisableKeyword(SimpleWater);
        }

        static void ApplyLimit()
        {
            if (Web)
            {
                // the browser already calls once per picture of the display, and stops for a hidden tab
                if (Limit == 0) SetRate(-1, 1); else SetRate(Limit, 0);
                return;
            }
            if (!Application.isBatchMode && !InFront()) { SetRate(BackgroundRate, 0); return; }
            int display = Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value);
            if (display < 24) display = 60;
            int rate = Limit == 0 ? display : Limit;
            // in step with the display where the limit divides its rate, so nothing tears; the editor's Game view has no
            // such step (its own VSync button aside) and takes the number
            int step = !Application.isEditor && display % Mathf.Min(rate, display) == 0 ? display / Mathf.Min(rate, display) : 0;
            SetRate(rate, step <= 4 ? step : 0);
        }

        static bool InFront()
        {
#if UNITY_EDITOR
            return UnityEditorInternal.InternalEditorUtility.isApplicationActive;    // also while the Inspector has the keys
#else
            return Application.isFocused;
#endif
        }

        static void SetRate(int rate, int vSync)
        {
            if (QualitySettings.vSyncCount != vSync) QualitySettings.vSyncCount = vSync;
            if (Application.targetFrameRate != rate) Application.targetFrameRate = rate;
        }

        void OnDestroy()
        {
            if (_levelOn) RestoreLevel();
            SetRate(_rate, _vSync);
        }
    }
}
