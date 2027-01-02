using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SailSim
{
    /// <summary>
    /// Builds the whole game from code: environment, water, boat, camera, HUD and
    /// the agent-facing <see cref="SailboatEnv"/>. Works in any scene; if no
    /// GameBootstrap is present one is created automatically on play.
    /// </summary>
    public enum MapKind
    {
        Archipelago = 0,    // long buoyed triangle course, realistic boat (RaceMaps.Archipelago)
        RandomIslands = 1,  // seeded random islands around the origin, no course
        Sprint = 2,         // 2-3 minute downwind minigame course, arcade boat (RaceMaps.Sprint)
        Generated = 3,      // a random course from MapGenerator (mapSeed, generator); N draws the next one
        Harbour = 4         // 3-4 minute minigame course from the sea into a harbour town, arcade boat (RaceMaps.Harbour)
    }

    public enum GameMode
    {
        Solo = 0,          // one player against the clock
        VsBot = 1,         // one player against the CourseAutopilot (race maps only)
        SplitScreen = 2    // two players on one keyboard: WASD (left view) vs arrow keys (right view)
    }

    public enum BotDifficulty
    {
        Easy = 0,
        Normal = 1,
        Hard = 2
    }

    /// <summary>One boat in the game: a human player (keyboard + camera + HUD) or the bot.</summary>
    public class Racer
    {
        public string Name;
        public Sailboat Boat;
        public BoatLivery Livery;
        public RaceEntrant Entrant;          // null on maps without a course
        public HumanControlSource Input;     // null for the bot
        public CourseAutopilot Pilot;        // bot only
        public Camera Camera;                // null for the bot
        public Hud Hud;
        /// <summary>Rounding arrow per course waypoint (null where there is none); shown until that mark is rounded.</summary>
        public RoundingMarker[] Arrows;
        public bool IsBot;
        public Vector3 StartPosition;
        public float StartHeadingDeg;
        public float BaseSailArea;
        public float BaseFriction;
        public float BaseWaveDrag;
        /// <summary>True when this racer's finish set a new best time (until the next restart).</summary>
        public bool FinishWasRecord;
    }

    /// <summary>Who sails a boat in a <see cref="SessionSetup"/>.</summary>
    public enum SessionController
    {
        External = 0,   // code outside the game (the simulator protocol) sets its ControlSource
        Builtin = 1,    // the CourseAutopilot
        Human = 2       // the keyboard (at most two: WASD and arrows)
    }

    public class SessionBoat
    {
        public string name;
        public Vector3 start;
        public float headingDeg;
        public SessionController controller;
    }

    /// <summary>
    /// A world described from outside (the simulator protocol) instead of a game mode: a race map,
    /// the weather and any number of boats. Set <see cref="GameBootstrap.Session"/>, then reload the
    /// scene (<see cref="GameBootstrap.ReloadScene"/>); the config file and the mode keys are ignored.
    /// </summary>
    public class SessionSetup
    {
        public RaceMapDefinition map;
        public WindSettings wind = new WindSettings();
        public WaveSettings waves = new WaveSettings();
        public float roundingRadius = 250f;
        public bool boatCollisions = true;
        /// <summary>Light, sky, weather and water colour; null = the default look.</summary>
        public AppearanceSpec appearance;
        public readonly List<SessionBoat> boats = new List<SessionBoat>();
    }

    [DefaultExecutionOrder(-200)]
    public class GameBootstrap : MonoBehaviour
    {
        /// <summary>When set, the next GameBootstrap builds this session instead of a game mode.</summary>
        public static SessionSetup Session { get; set; }
        /// <summary>The session this world was built from, or null for the game.</summary>
        public SessionSetup ActiveSession { get; private set; }

        public const string ConfigFileName = "SailSimConfig.json";
        public const string ConfigArg = "-sailsim-config";
        public const string MapArg = "-sailsim-map";
        public const string ModeArg = "-sailsim-mode";
        public const string BotArg = "-sailsim-bot";
        public const string MapSeedArg = "-sailsim-map-seed";
        public const string MapSettingArg = "-sailsim-map-setting";
        public const string AppearanceSeedArg = "-sailsim-appearance-seed";

        /// <summary>Random conditions from the start: "off", or on (also in batch mode) with an optional number that seeds the draws (each new draw uses the next number).</summary>
        public const string RandomConditionsArg = "-sailsim-random-conditions";

        /// <summary>Random conditions: light, wind and waves are drawn at the start and again with T (Esc menu switches it off).
        /// On by default, but not in batch mode or when the config sets wind, waves or appearance. Such races do not count for the best time.</summary>
        public bool RandomConditions { get { return s_randomConditions && ActiveSession == null; } }
        /// <summary>This race's drawn conditions, or null when they are the map's own.</summary>
        public RaceConditions Conditions { get; private set; }

        /// <summary>The look of the game's world (config "appearance" or -sailsim-appearance-seed); null = the default look.</summary>
        AppearanceSpec _appearance;
        bool _configSetConditions;      // the config file gives the wind or the waves

        // Per-player layers in split screen (water grid, rounding arrows); each camera hides the other player's.
        const int WaterLayerP1 = 29;
        const int WaterLayerP2 = 30;

        [Tooltip("Harbour (default) and Sprint = short minigame courses; Archipelago = long race course; RandomIslands = free sailing.")]
        public MapKind map = MapKind.Harbour;

        [Tooltip("Generated map: its seed. N in game goes to the next seed.")]
        public int mapSeed = 1;
        [Tooltip("Generated map: what MapGenerator makes.")]
        public MapGenParams generator = new MapGenParams();

        [Tooltip("Solo, against the bot, or two players in split screen. Keys 1 / 2 / 3 switch in game.")]
        public GameMode mode = GameMode.Solo;
        [Tooltip("Bot strength in VsBot mode. B cycles it in game.")]
        public BotDifficulty botDifficulty = BotDifficulty.Normal;
        [Tooltip("Split screen: the players' boats collide. Off (default): they sail through each other. Esc menu toggles it.")]
        public bool splitCollisions = false;
        [Tooltip("Vs bot: your boat and the bot collide (default). Esc menu toggles it.")]
        public bool botCollisions = true;

        [Tooltip("Used by RandomIslands only; race maps start boats at their start slots.")]
        public Vector3 startPosition = Vector3.zero;
        [Tooltip("Compass heading at start. 90 = east, a beam reach in the default northerly wind.")]
        public float startHeadingDeg = 90f;

        public static GameBootstrap Instance { get; private set; }

        public EnvironmentManager Environment { get; private set; }
        public IslandManager Islands { get; private set; }
        public Sailboat Boat { get; private set; }
        public SailboatEnv Env { get; private set; }
        public RaceMapDefinition RaceMap { get; private set; }
        /// <summary>Whether the map has a course to race (random and generated maps have none: free sailing).</summary>
        public bool HasCourse { get { return RaceMap != null && RaceMap.course.Length > 0; } }
        public RaceManager Race { get; private set; }
        public RaceEntrant PlayerEntrant { get; private set; }
        /// <summary>Esc menu: pauses the game, wind / wave settings, mode, bot level.</summary>
        public PauseMenu Pause { get; private set; }

        /// <summary>All boats: player 1 first, then player 2 or the bot.</summary>
        public IList<Racer> Racers { get { return _racers.AsReadOnly(); } }

        readonly List<Racer> _racers = new List<Racer>();
        readonly bool[] _keyWasHeld = new bool[6];

        // In-game mode switches reload the scene; these carry the choice across the reload.
        static GameMode? s_modeOverride;
        static BotDifficulty? s_botOverride;
        static MapKind? s_mapOverride;
        static int? s_mapSeedOverride;
        static bool? s_splitCollisions;
        static bool? s_botCollisions;
        static bool s_randomConditions;
        static bool s_conditionsArgRead;
        static int? s_conditionsSeed;       // given on the command line: the next draw's seed

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_modeOverride = null;
            s_botOverride = null;
            s_mapOverride = null;
            s_mapSeedOverride = null;
            s_splitCollisions = null;
            s_botCollisions = null;
            s_randomConditions = false;
            s_conditionsSeed = null;
            s_conditionsArgRead = false;
            Session = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void EnsureOnEveryLoad()
        {
            // not only at startup: map and mode switches reload the scene, and if its own GameBootstrap did not
            // load (seen in player builds: "script is missing") the world would stay empty
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            EnsureExists();
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode loadMode) { EnsureExists(); }

        static void EnsureExists()
        {
            if (Instance == null)
                new GameObject("GameBootstrap").AddComponent<GameBootstrap>();
        }

        void Awake()
        {
            if (Instance != null)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            Environment = new GameObject("Environment").AddComponent<EnvironmentManager>();
            // Inactive until configured, so the islands are generated once, for the right map.
            var islandsGo = new GameObject("Islands");
            islandsGo.SetActive(false);
            Islands = islandsGo.AddComponent<IslandManager>();
            if (Session != null)
            {
                BuildSession(Session, islandsGo);
                return;
            }
            bool configSetWind = LoadConfig();
            string mapArg = CommandLineValue(MapArg);
            if (mapArg != null)
            {
                MapKind kind;
                if (TryParseMap(mapArg, out kind)) map = kind;
            }
            string seedArg = CommandLineValue(MapSeedArg);
            int seedValue;
            if (seedArg != null && int.TryParse(seedArg, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out seedValue))
                mapSeed = seedValue;
            string settingArg = CommandLineValue(MapSettingArg);
            if (settingArg != null)
            {
                MapSetting st;
                if (MapGenParams.TryParseSetting(settingArg, out st)) generator.setting = st;
                else Debug.LogWarning("SailSim: unknown map setting '" + settingArg + "' (use open, lake, river, coast or any)");
            }
            string modeArg = CommandLineValue(ModeArg);
            if (modeArg != null)
            {
                GameMode m;
                if (TryParseMode(modeArg, out m)) mode = m;
                else Debug.LogWarning("SailSim: unknown mode '" + modeArg + "' (use solo, bot or split)");
            }
            string botArg = CommandLineValue(BotArg);
            if (botArg != null)
            {
                BotDifficulty d;
                if (TryParseBot(botArg, out d)) botDifficulty = d;
            }
            if (s_mapOverride.HasValue) map = s_mapOverride.Value;
            if (s_mapSeedOverride.HasValue) mapSeed = s_mapSeedOverride.Value;
            if (s_modeOverride.HasValue) mode = s_modeOverride.Value;
            if (s_botOverride.HasValue) botDifficulty = s_botOverride.Value;
            string lookArg = CommandLineValue(AppearanceSeedArg);
            int lookSeed;
            if (lookArg != null && int.TryParse(lookArg, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out lookSeed))
                _appearance = AppearanceSpec.Parse(new Dictionary<string, object> { { "seed", (double)lookSeed } }, AppearanceSeedArg);

            if (map == MapKind.Harbour) RaceMap = RaceMaps.Harbour();
            else if (map == MapKind.Sprint) RaceMap = RaceMaps.Sprint();
            else if (map == MapKind.Archipelago) RaceMap = RaceMaps.Archipelago();
            else if (map == MapKind.Generated)
            {
                RaceMap = MapGenerator.Generate(mapSeed, generator);
                Debug.Log("SailSim: " + RaceMap.name + ": " + RaceMap.description);
            }
            if (RaceMap != null)
            {
                if (RaceMap.windSpeed > 0f && !configSetWind)
                {
                    Environment.wind.speed = RaceMap.windSpeed;
                    // a generated map draws its own wind direction (the built-in maps are laid for the default, north)
                    if (map == MapKind.Generated) Environment.wind.directionDeg = RaceMap.designWindDeg;
                    Environment.MarkDirty();
                }
                Islands.authored = RaceMap.islands;
                Islands.authoredOnly = true;
                Islands.land = RaceMap.land;
                Islands.treeClear = LandmarkBuilder.TreeClearings(RaceMap);
                Islands.pads = LandmarkBuilder.Pads(RaceMap);
                Islands.settings.seabedDepth = RaceMap.seabedDepth;
                Islands.settings.maxHeight = RaceMap.maxIslandHeight;
                startPosition = RaceMap.StartPosition(0);
                startHeadingDeg = RaceMap.startHeadingDeg;
            }
            EnsureSun();
            Appearance.Apply(_appearance ?? (RaceMap != null ? RaceMap.appearance : null), RaceMap);
            ReadConditionsArg(_appearance != null || _configSetConditions);
            DrawConditions();
            islandsGo.SetActive(true);

            if (!HasCourse && mode == GameMode.VsBot)
            {
                Debug.LogWarning("SailSim: the bot needs a map with a course; playing solo");
                mode = GameMode.Solo;
            }

            EnsureSun();

            bool split = mode == GameMode.SplitScreen;
            if (RaceMap != null)
            {
                Race = new GameObject("Race").AddComponent<RaceManager>();
                Race.Build(RaceMap);
                Race.EntrantFinished += OnEntrantFinished;
            }

            // ---- player 1 (keeps the single-player API: Boat, PlayerEntrant, Env)
            // vs bot: the bot takes slot 0 (on the Sprint start the windward one), so any edge left goes to the bot
            int playerSlot = mode == GameMode.VsBot ? 1 : 0;
            Racer p1 = CreateRacer(split ? "Player 1" : "You", BoatLivery.Classic(), playerSlot);
            Boat = p1.Boat;
            PlayerEntrant = p1.Entrant;
            var human = gameObject.AddComponent<HumanControlSource>();
            human.keys = split ? KeyScheme.Wasd : KeyScheme.Both;
            human.ResetRequested += ResetBoat;
            p1.Input = human;
            Boat.ControlSource = human;

            // ---- opponent
            Racer p2 = null;
            if (split)
            {
                p2 = CreateRacer("Player 2", BoatLivery.Crimson(), 1);
                var go = new GameObject("Player 2");
                go.transform.SetParent(transform, false);
                var human2 = go.AddComponent<HumanControlSource>();
                human2.keys = KeyScheme.Arrows;
                human2.listenForReset = false;   // R is read once, by player 1's source
                p2.Input = human2;
                p2.Boat.ControlSource = human2;
            }
            else if (mode == GameMode.VsBot)
            {
                Racer bot = CreateRacer("Bot", BoatLivery.Bot(), 0);
                bot.IsBot = true;
                ApplyBotDifficulty(bot);
            }

            if (s_splitCollisions.HasValue) splitCollisions = s_splitCollisions.Value;
            if (s_botCollisions.HasValue) botCollisions = s_botCollisions.Value;
            if (!BoatCollisions) SetBoatsIgnoreEachOther(true);

            // ---- water: one grid per view, so each player's boat sits in the fine inner ring
            var water = CreateWater("Water", Boat.transform);
            Islands.water = water;

            var cam = Camera.main;
            if (cam == null)
            {
                var camGo = new GameObject("Main Camera");
                camGo.tag = "MainCamera";
                cam = camGo.AddComponent<Camera>();
                camGo.AddComponent<AudioListener>();
            }
            cam.farClipPlane = RaceMap != null ? Mathf.Max(3000f, RaceMap.fogEnd + 500f) : 3000f;
            SetupChaseCamera(cam, Boat);
            p1.Camera = cam;

            if (split)
            {
                var water2 = CreateWater("Water P2", p2.Boat.transform);
                water.gameObject.layer = WaterLayerP1;
                water2.gameObject.layer = WaterLayerP2;

                var cam2 = new GameObject("Camera P2").AddComponent<Camera>();
                cam2.CopyFrom(cam);
                cam.rect = new Rect(0f, 0f, 0.5f, 1f);
                cam2.rect = new Rect(0.5f, 0f, 0.5f, 1f);
                cam.cullingMask &= ~(1 << WaterLayerP2);
                cam2.cullingMask &= ~(1 << WaterLayerP1);
                SetupChaseCamera(cam2, p2.Boat);
                p2.Camera = cam2;
            }

            // ---- rounding arrows, one set per human player (in split screen on that player's layer)
            for (int i = 0; i < _racers.Count; i++)
            {
                Racer r = _racers[i];
                if (r.IsBot) continue;
                int layer = !split ? 0 : r == p1 ? WaterLayerP1 : WaterLayerP2;
                CreateArrows(r, layer);
            }

            // ---- HUDs
            for (int i = 0; i < _racers.Count; i++)
            {
                Racer r = _racers[i];
                if (r.IsBot) continue;
                GameObject host = r == p1 ? gameObject : r.Input.gameObject;
                Hud hud = host.AddComponent<Hud>();
                hud.boat = r.Boat;
                hud.cam = r.Camera;
                hud.racer = r;
                hud.splitScreen = split;
                hud.drawSplitOverlay = split && r == p1;
                r.Hud = hud;
            }
            RefreshHelpTexts();
            Pause = gameObject.AddComponent<PauseMenu>();

            Env = gameObject.AddComponent<SailboatEnv>();
            Env.Initialise(Boat, Environment, human, p1.StartPosition, p1.StartHeadingDeg);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        static void EnsureSun()
        {
            if (RenderSettings.sun != null) return;
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.1f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(40f, -30f, 0f);
            RenderSettings.sun = sun;
        }

        // ------------------------------------------------------------------ external session

        /// <summary>Builds the world of a <see cref="SessionSetup"/>: its map and weather, one racer per boat.</summary>
        void BuildSession(SessionSetup s, GameObject islandsGo)
        {
            ActiveSession = s;
            mode = GameMode.Solo;
            botDifficulty = BotDifficulty.Normal;

            Environment.wind = s.wind;
            Environment.waves = s.waves;
            Environment.MarkDirty();
            RaceMap = s.map;
            IslandManager kept = IslandManager.TakeKept(RaceMap, gameObject.scene);
            if (kept != null)
            {
                Destroy(islandsGo);         // never active: nothing was built
                islandsGo = kept.gameObject;
                Islands = kept;
            }
            else Islands.MarkKeepable(RaceMap);
            Islands.authored = RaceMap.islands;
            Islands.authoredOnly = true;
            Islands.land = RaceMap.land;
            Islands.treeClear = LandmarkBuilder.TreeClearings(RaceMap);
            Islands.pads = LandmarkBuilder.Pads(RaceMap);
            Islands.settings.seabedDepth = RaceMap.seabedDepth;
            Islands.settings.maxHeight = RaceMap.maxIslandHeight;
            EnsureSun();
            Appearance.Apply(s.appearance, RaceMap);
            islandsGo.SetActive(true);

            Race = new GameObject("Race").AddComponent<RaceManager>();
            Race.roundingRadius = s.roundingRadius;
            Race.Build(RaceMap);
            Race.EntrantFinished += OnEntrantFinished;

            var views = new List<Racer>();      // racers with a camera and a HUD: the human players, else the first boat
            int humans = 0;
            for (int i = 0; i < s.boats.Count; i++)
            {
                SessionBoat b = s.boats[i];
                Racer r = CreateRacerAt(b.name, SessionLivery(i), b.start, b.headingDeg);
                if (b.controller == SessionController.Builtin)
                {
                    r.IsBot = true;
                    ApplyBotDifficulty(r);
                }
                else if (b.controller == SessionController.Human)
                {
                    GameObject host = humans == 0 ? gameObject : new GameObject("Player " + (humans + 1));
                    if (humans > 0) host.transform.SetParent(transform, false);
                    var input = host.AddComponent<HumanControlSource>();
                    input.listenForReset = false;   // the client resets the session, not the R key
                    r.Input = input;
                    r.Boat.ControlSource = input;
                    humans++;
                    views.Add(r);
                }
            }
            if (views.Count == 0) views.Add(_racers[0]);
            bool split = views.Count >= 2;
            if (humans == 1) views[0].Input.keys = KeyScheme.Both;
            else if (split)
            {
                views[0].Input.keys = KeyScheme.Wasd;
                views[1].Input.keys = KeyScheme.Arrows;
            }
            if (!s.boatCollisions) SetBoatsIgnoreEachOther(true);

            Racer p1 = _racers[0];
            Boat = p1.Boat;
            PlayerEntrant = p1.Entrant;

            var water = CreateWater("Water", views[0].Boat.transform);
            Islands.water = water;
            var cam = Camera.main;
            if (cam == null)
            {
                var camGo = new GameObject("Main Camera");
                camGo.tag = "MainCamera";
                cam = camGo.AddComponent<Camera>();
                camGo.AddComponent<AudioListener>();
            }
            cam.farClipPlane = Mathf.Max(3000f, RaceMap.fogEnd + 500f);
            SetupChaseCamera(cam, views[0].Boat);
            views[0].Camera = cam;
            if (split)
            {
                var water2 = CreateWater("Water P2", views[1].Boat.transform);
                water.gameObject.layer = WaterLayerP1;
                water2.gameObject.layer = WaterLayerP2;
                var cam2 = new GameObject("Camera P2").AddComponent<Camera>();
                cam2.CopyFrom(cam);
                cam.rect = new Rect(0f, 0f, 0.5f, 1f);
                cam2.rect = new Rect(0.5f, 0f, 0.5f, 1f);
                cam.cullingMask &= ~(1 << WaterLayerP2);
                cam2.cullingMask &= ~(1 << WaterLayerP1);
                SetupChaseCamera(cam2, views[1].Boat);
                views[1].Camera = cam2;
            }
            for (int i = 0; i < views.Count && i < 2; i++)
            {
                Racer r = views[i];
                CreateArrows(r, !split ? 0 : i == 0 ? WaterLayerP1 : WaterLayerP2);
                GameObject host = r.Input != null ? r.Input.gameObject : gameObject;
                Hud hud = host.AddComponent<Hud>();
                hud.boat = r.Boat;
                hud.cam = r.Camera;
                hud.racer = r;
                hud.splitScreen = split;
                hud.drawSplitOverlay = split && i == 0;
                r.Hud = hud;
            }
            for (int i = 0; i < _racers.Count; i++)
                if (_racers[i].Hud != null) _racers[i].Hud.helpText = null;

            Env = gameObject.AddComponent<SailboatEnv>();
            Env.Initialise(Boat, Environment, p1.Input, p1.StartPosition, p1.StartHeadingDeg);
        }

        /// <summary>Paint for the i-th boat of a session: player 1's, player 2's and the bot's, then more colours.</summary>
        static BoatLivery SessionLivery(int i)
        {
            switch (i)
            {
                case 0: return BoatLivery.Classic();
                case 1: return BoatLivery.Crimson();
                case 2: return BoatLivery.Bot();
            }
            Color[] hulls =
            {
                new Color(0.10f, 0.45f, 0.25f), new Color(0.95f, 0.80f, 0.15f), new Color(0.15f, 0.35f, 0.75f),
                new Color(0.55f, 0.25f, 0.65f), new Color(0.95f, 0.50f, 0.65f), new Color(0.35f, 0.75f, 0.75f),
            };
            Color h = hulls[(i - 3) % hulls.Length];
            return new BoatLivery
            {
                hull = h,
                stripe = new Color(0.95f, 0.95f, 0.95f),
                marker = Color.Lerp(h, Color.white, 0.3f),
            };
        }

        /// <summary>
        /// Reload the scene, e.g. to build a new <see cref="Session"/>; statics carry choices across it. With ownPhysics
        /// the new world gets a physics scene of its own, which Unity does not step: the caller has to.
        /// </summary>
        public static void ReloadScene(bool ownPhysics = false)
        {
            var how = new LoadSceneParameters(LoadSceneMode.Single, ownPhysics ? LocalPhysicsMode.Physics3D : LocalPhysicsMode.None);
            Scene scene = SceneManager.GetActiveScene();
            if (scene.buildIndex >= 0)
            {
                SceneManager.LoadScene(scene.buildIndex, how);
                return;
            }
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path, how);
#else
            Debug.LogWarning("SailSim: scene '" + scene.name + "' is not in the build settings; cannot reload it");
#endif
        }

        // ------------------------------------------------------------------ racers

        Racer CreateRacer(string name, BoatLivery livery, int slot)
        {
            Vector3 pos;
            float heading;
            if (RaceMap != null)
            {
                pos = mode == GameMode.Solo || !HasCourse
                    ? RaceMap.StartPosition(slot % Mathf.Max(1, RaceMap.startSlots.Length))
                    : PairedStart(slot);
                heading = RaceMap.startHeadingDeg;
            }
            else
            {
                // free sailing: line abreast, 14 m apart to port of player 1
                Vector3 right = Quaternion.Euler(0f, startHeadingDeg, 0f) * Vector3.right;
                pos = startPosition - right * (14f * slot);
                heading = startHeadingDeg;
            }
            return CreateRacerAt(name, livery, pos, heading);
        }

        Racer CreateRacerAt(string name, BoatLivery livery, Vector3 position, float headingDeg)
        {
            var r = new Racer();
            r.Name = name;
            r.Livery = livery;
            r.StartPosition = position;
            r.StartHeadingDeg = headingDeg;
            r.Boat = BoatFactory.Create(r.StartPosition, r.StartHeadingDeg, livery);
            r.Boat.gameObject.name = "Sailboat " + name;
            r.Boat.gameObject.AddComponent<BoatBoost>();
            if (RaceMap != null && RaceMap.tuning != null) RaceMap.tuning.Apply(r.Boat);
            r.BaseSailArea = r.Boat.sailArea;
            r.BaseFriction = r.Boat.frictionCoeff;
            r.BaseWaveDrag = r.Boat.waveDragCoeff;
            // a map without a course has no race to enter
            if (Race != null && Race.WaypointCount > 0)
            {
                r.Entrant = Race.Register(r.Boat, name);
                r.Entrant.Color = livery.marker;
            }
            _racers.Add(r);
            return r;
        }

        /// <summary>Whether the boats collide in the current mode.</summary>
        public bool BoatCollisions
        {
            get { return mode == GameMode.VsBot ? botCollisions : splitCollisions; }
        }

        /// <summary>Turn boat-to-boat collisions on or off for the current mode, immediately (Esc menu).</summary>
        public void SetBoatCollisions(bool on)
        {
            if (mode == GameMode.VsBot) { botCollisions = on; s_botCollisions = on; }
            else { splitCollisions = on; s_splitCollisions = on; }
            SetBoatsIgnoreEachOther(!on);
        }

        void SetBoatsIgnoreEachOther(bool ignore)
        {
            for (int i = 0; i < _racers.Count; i++)
                for (int j = i + 1; j < _racers.Count; j++)
                    foreach (Collider a in _racers[i].Boat.GetComponentsInChildren<Collider>())
                        foreach (Collider b in _racers[j].Boat.GetComponentsInChildren<Collider>())
                            Physics.IgnoreCollision(a, b, ignore);
        }

        const float PairSpacing = 14f;   // m between the two boats at the start

        /// <summary>
        /// Two-boat start: side by side, mirrored about the line from the start line's middle to the
        /// point the boats pass the first mark (8 m off it, on the side it is rounded on), as far behind
        /// the line as the map's first slot. Both boats then sail the same distance to the first mark
        /// (the map's own slots favour slot 0). Slot 0 is on the left.
        /// </summary>
        Vector3 PairedStart(int slot)
        {
            Vector2 mid = Race.WaypointPoint(0);
            Vector2 fwd = Race.LineForward(0);
            Vector3 s0 = RaceMap.StartPosition(0);
            float back = Vector2.Dot(mid - new Vector2(s0.x, s0.z), fwd);
            int first = Mathf.Min(1, Race.WaypointCount - 1);
            Vector2 mark = Race.WaypointPoint(first);
            CourseWaypoint wp = Race.GetWaypoint(first);
            if (wp.kind == WaypointKind.RoundPort || wp.kind == WaypointKind.RoundStarboard)
            {
                // rounding to port passes the mark on its right-hand side (seen along the leg), to starboard on its left
                Vector2 inDir = (mark - mid).sqrMagnitude > 1f ? (mark - mid).normalized : fwd;
                float roundSide = wp.kind == WaypointKind.RoundPort ? 1f : -1f;
                mark += RaceManager.RightOf(inDir) * (roundSide * 8f);
            }
            Vector2 toMark = mark - mid;
            Vector2 u = toMark.sqrMagnitude > 1f ? toMark.normalized : fwd;
            Vector2 centre = mid - u * (back / Mathf.Max(0.2f, Vector2.Dot(u, fwd)));
            float side = slot == 0 ? -0.5f : 0.5f;
            Vector2 p = centre + RaceManager.RightOf(u) * (side * PairSpacing);
            return new Vector3(p.x, 0f, p.y);
        }

        WaterSurface CreateWater(string name, Transform follow)
        {
            var water = new GameObject(name).AddComponent<WaterSurface>();
            water.follow = follow;
            if (RaceMap != null)
            {
                water.fogStart = RaceMap.fogStart;
                water.fogEnd = RaceMap.fogEnd;
            }
            return water;
        }

        static void SetupChaseCamera(Camera cam, Sailboat boat)
        {
            cam.transform.position = boat.transform.position + new Vector3(0f, 5f, -12f);
            var chase = cam.GetComponent<ChaseCamera>();
            if (chase == null) chase = cam.gameObject.AddComponent<ChaseCamera>();
            chase.target = boat.transform;
        }

        /// <summary>
        /// Bot strength: sail-area and hull-drag factors (the autopilot itself sails the same lines at
        /// every level) and how wide it rounds the marks.
        /// </summary>
        public static void BotParameters(BotDifficulty level, out float sailFactor, out float dragFactor, out float markOffset)
        {
            switch (level)
            {
                case BotDifficulty.Easy: sailFactor = 0.8f; dragFactor = 1f; markOffset = 14f; break;
                case BotDifficulty.Hard: sailFactor = 1f; dragFactor = 0.7f; markOffset = 7f; break;
                default: sailFactor = 1f; dragFactor = 1f; markOffset = 8f; break;
            }
        }

        void ApplyBotDifficulty(Racer bot)
        {
            float sailFactor, dragFactor, markOffset;
            BotParameters(botDifficulty, out sailFactor, out dragFactor, out markOffset);
            bot.Boat.sailArea = bot.BaseSailArea * sailFactor;
            bot.Boat.frictionCoeff = bot.BaseFriction * dragFactor;
            bot.Boat.waveDragCoeff = bot.BaseWaveDrag * dragFactor;
            if (ActiveSession == null)   // a session keeps the client's boat names
            {
                bot.Name = "Bot (" + botDifficulty + ")";
                if (bot.Entrant != null) bot.Entrant.Name = bot.Name;
            }
            bot.Pilot = Race != null ? new CourseAutopilot(bot.Boat, bot.Entrant, Race)
            {
                markOffset = markOffset,
                startLaneOffset = StartLaneOffset(bot.StartPosition),
            } : null;
            bot.Boat.ControlSource = bot.Pilot;
        }

        /// <summary>Where a start slot lies along the start line (for <see cref="CourseAutopilot.startLaneOffset"/>).</summary>
        public float StartLaneOffset(Vector3 slot)
        {
            if (Race == null || Race.WaypointCount == 0) return 0f;
            Vector2 fwd = Race.LineForward(0);
            Vector2 d = new Vector2(slot.x, slot.z) - Race.WaypointPoint(0);
            return Vector2.Dot(d, RaceManager.RightOf(fwd));
        }

        void CreateArrows(Racer r, int layer)
        {
            if (Race == null || r.Entrant == null) return;
            var parent = new GameObject("Rounding arrows " + r.Name).transform;
            parent.SetParent(Race.transform, false);
            r.Arrows = new RoundingMarker[Race.WaypointCount];
            for (int i = 0; i < Race.WaypointCount; i++)
            {
                CourseWaypoint wp = Race.GetWaypoint(i);
                if (wp.kind != WaypointKind.RoundPort && wp.kind != WaypointKind.RoundStarboard) continue;
                Vector2 inDir, outDir;
                Race.LegDirections(i, out inDir, out outDir);
                RoundingMarker m = RoundingMarker.Create(Race.WaypointPoint(i), inDir, outDir,
                    wp.kind == WaypointKind.RoundPort, parent);
                m.gameObject.layer = layer;
                r.Arrows[i] = m;
            }
        }

        // An arrow disappears once its player has rounded that mark (and comes back on a restart).
        void UpdateArrows()
        {
            for (int k = 0; k < _racers.Count; k++)
            {
                Racer r = _racers[k];
                if (r.Arrows == null || r.Entrant == null) continue;
                for (int i = 0; i < r.Arrows.Length; i++)
                {
                    if (r.Arrows[i] == null) continue;
                    bool show = !r.Entrant.Finished && r.Entrant.NextWaypoint <= i;
                    if (r.Arrows[i].gameObject.activeSelf != show) r.Arrows[i].gameObject.SetActive(show);
                }
            }
        }

        Racer FindRacer(RaceEntrant e)
        {
            for (int i = 0; i < _racers.Count; i++)
                if (_racers[i].Entrant == e) return _racers[i];
            return null;
        }

        /// <summary>True when the player's finish set a new best time (until the next restart).</summary>
        public bool LastFinishWasRecord { get { return _racers.Count > 0 && _racers[0].FinishWasRecord; } }

        void OnEntrantFinished(RaceEntrant e)
        {
            Racer r = FindRacer(e);
            // only times sailed by hand count as records, and not in a session (its course may differ)
            if (ActiveSession != null || r == null || r.IsBot || r.Input == null || r.Boat.ControlSource != (IBoatControlSource)r.Input) return;
            if (Conditions != null) return;      // times in random conditions cannot be compared
            r.FinishWasRecord = RaceManager.SubmitTime(RaceMap.name, e.FinishTime);
        }

        /// <summary>With random conditions on: new light, wind and waves.</summary>
        void DrawConditions()
        {
            Conditions = null;
            if (!RandomConditions) return;
            int seed = s_conditionsSeed ?? (Guid.NewGuid().GetHashCode() & 0x3FFFFFFF);
            if (s_conditionsSeed.HasValue) s_conditionsSeed = unchecked(seed + 1);
            Conditions = RaceConditions.Draw(seed, RaceMap != null ? RaceMap.designWindDeg : 0f, RaceMap != null ? RaceMap.setting : "open");
            Conditions.Apply(Environment, RaceMap);
            Debug.Log("SailSim: random conditions (seed " + seed + "): " + Conditions.Summary + ", wind from " + Mathf.RoundToInt(Conditions.windDirectionDeg) + " deg");
        }

        // once per run: later the Esc menu and T decide
        static void ReadConditionsArg(bool conditionsGiven)
        {
            if (s_conditionsArgRead) return;
            s_conditionsArgRead = true;
            string[] args = System.Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, RandomConditionsArg);
            // checks and recordings run in batch mode: in the map's own conditions, so their results compare
            if (i < 0) { s_randomConditions = !Application.isBatchMode && !conditionsGiven; return; }
            s_randomConditions = i + 1 >= args.Length || args[i + 1] != "off";
            int seed;
            if (i + 1 < args.Length && int.TryParse(args[i + 1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out seed))
                s_conditionsSeed = seed;
        }

        /// <summary>Random conditions on (new ones at once) or off (back to the map's own: reloads the scene). Restarts the race.</summary>
        public void SetRandomConditions(bool on)
        {
            if (on == s_randomConditions || ActiveSession != null) return;
            s_randomConditions = on;
            if (on) { DrawConditions(); ResetBoat(); return; }
            s_modeOverride = mode;
            s_botOverride = botDifficulty;
            s_mapOverride = map;
            s_mapSeedOverride = mapSeed;
            ReloadCurrentScene();
        }

        /// <summary>T key: restart the race in newly drawn conditions (turns random conditions on if they were off).</summary>
        public void RestartWithNewConditions()
        {
            if (ActiveSession != null) return;
            s_randomConditions = true;
            DrawConditions();
            ResetBoat();
        }

        /// <summary>R key: put every boat back on its start slot and restart the race countdown, in the same conditions.</summary>
        public void ResetBoat()
        {
            for (int i = 0; i < _racers.Count; i++)
            {
                Racer r = _racers[i];
                r.Boat.ResetState(r.StartPosition, r.StartHeadingDeg);
                r.FinishWasRecord = false;
                if (r.IsBot) ApplyBotDifficulty(r);   // fresh autopilot state
            }
            if (Race != null) Race.Restart();
        }

        // ------------------------------------------------------------------ modes

        void Update()
        {
            UpdateArrows();
            if (ActiveSession != null) return;   // a session's client chooses the world, not the mode keys

            if (KeyPressed(GameKey.Digit1, 0)) SwitchMode(GameMode.Solo);
            if (KeyPressed(GameKey.Digit2, 1)) SwitchMode(GameMode.VsBot);
            if (KeyPressed(GameKey.Digit3, 2)) SwitchMode(GameMode.SplitScreen);
            if (KeyPressed(GameKey.B, 3) && mode == GameMode.VsBot)
                SetBotDifficulty((BotDifficulty)(((int)botDifficulty + 1) % 3));
            if (KeyPressed(KeyInput.IsHeld(GameKey.T) || KeyInput.IsPadHeld(PadButton.West), 5)) RestartWithNewConditions();
            if (KeyPressed(GameKey.N, 4) && map == MapKind.Generated) NextGeneratedMap();
        }

        bool KeyPressed(GameKey key, int slot) { return KeyPressed(KeyInput.IsHeld(key), slot); }

        bool KeyPressed(bool held, int slot)
        {
            bool pressed = held && !_keyWasHeld[slot];
            _keyWasHeld[slot] = held;
            return pressed;
        }

        /// <summary>Change the bot's level in place and restart the race.</summary>
        public void SetBotDifficulty(BotDifficulty level)
        {
            botDifficulty = level;
            s_botOverride = level;
            ResetBoat();
            RefreshHelpTexts();
        }

        /// <summary>Restart the game in another mode (reloads the scene; the choice survives the reload).</summary>
        public void SwitchMode(GameMode newMode)
        {
            if (newMode == mode) return;
            if (newMode == GameMode.VsBot && !HasCourse)
            {
                Debug.LogWarning("SailSim: the bot needs a map with a course");
                return;
            }
            s_modeOverride = newMode;
            s_botOverride = botDifficulty;
            s_mapOverride = map;
            s_mapSeedOverride = mapSeed;
            ReloadCurrentScene();
        }

        /// <summary>Restart the game on another map (reloads the scene, keeps mode and bot level).</summary>
        public void SwitchMap(MapKind newMap)
        {
            if (newMap == map) return;
            s_modeOverride = mode;
            s_botOverride = botDifficulty;
            s_mapOverride = newMap;
            s_mapSeedOverride = mapSeed;
            ReloadCurrentScene();
        }

        /// <summary>Generated map: build the next seed's map (reloads the scene, keeps mode and bot level).</summary>
        public void NextGeneratedMap()
        {
            if (map != MapKind.Generated) return;
            s_modeOverride = mode;
            s_botOverride = botDifficulty;
            s_mapOverride = map;
            s_mapSeedOverride = unchecked(mapSeed + 1);
            ReloadCurrentScene();
        }

        void ReloadCurrentScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.buildIndex >= 0)
            {
                SceneManager.LoadScene(scene.buildIndex);
                return;
            }
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path,
                new LoadSceneParameters(LoadSceneMode.Single));
#else
            Debug.LogWarning("SailSim: scene '" + scene.name + "' is not in the build settings; cannot reload it");
#endif
        }

        void RefreshHelpTexts()
        {
            string modes = "1 solo · 2 vs bot · 3 split screen";
            for (int i = 0; i < _racers.Count; i++)
            {
                Racer r = _racers[i];
                if (r.Hud == null) continue;
                string text;
                if (mode == GameMode.SplitScreen)
                {
                    text = null;   // keys are shown in the shared centre box under the minimap
                }
                else
                {
                    text = "A/D rudder · W/S sail out/in · R restart · T new conditions · RMB orbit · scroll zoom · H HUD · Esc settings, maps · " + modes;
                    if (mode == GameMode.VsBot) text += " · B bot: " + botDifficulty;
                    if (map == MapKind.Generated) text += " · N next map (seed " + mapSeed + ")";
                }
                r.Hud.helpText = text;
            }
        }

        static bool TryParseMode(string name, out GameMode m)
        {
            string n = (name ?? "").Trim().ToLowerInvariant();
            if (n == "solo" || n == "single") { m = GameMode.Solo; return true; }
            if (n == "bot" || n == "vsbot" || n == "vs-bot" || n == "ai") { m = GameMode.VsBot; return true; }
            if (n == "split" || n == "splitscreen" || n == "split-screen" || n == "2p" || n == "versus") { m = GameMode.SplitScreen; return true; }
            m = GameMode.Solo;
            return false;
        }

        static bool TryParseBot(string name, out BotDifficulty d)
        {
            string n = (name ?? "").Trim().ToLowerInvariant();
            if (n == "easy") { d = BotDifficulty.Easy; return true; }
            if (n == "normal" || n == "medium") { d = BotDifficulty.Normal; return true; }
            if (n == "hard") { d = BotDifficulty.Hard; return true; }
            d = BotDifficulty.Normal;
            return false;
        }

        [Serializable]
        class IslandConfig
        {
            public IslandSettings islands = new IslandSettings();
        }

        /// <summary>"mapSeed" and the "generator" block of the config file (missing fields keep MapGenParams' defaults).</summary>
        [Serializable]
        class GeneratorConfig
        {
            public int mapSeed = 1;
            public Block generator = new Block();

            [Serializable]
            public class Block
            {
                public string setting = "open";
                public float areaSize = 1000f;
                public float islands = 0.5f;
                public float landmarks = 0.5f;
                public float shoals = 0.5f;
                public float navMarks = 0.5f;
                public float current = 1f;
                public bool arcade = true;
            }
        }

        [Serializable]
        class MapConfig
        {
            public string map = "";
            public string mode = "";
            public string bot = "";
            public bool splitCollisions;
            public bool botCollisions;
        }

        static bool TryParseMap(string name, out MapKind kind)
        {
            string n = (name ?? "").Trim().ToLowerInvariant();
            if (n == "sprint" || n == "island-sprint" || n == "minigame") { kind = MapKind.Sprint; return true; }
            if (n == "harbour" || n == "harbor" || n == "harbour-run") { kind = MapKind.Harbour; return true; }
            if (n == "archipelago" || n == "race") { kind = MapKind.Archipelago; return true; }
            if (n == "random" || n == "randomislands" || n == "random-islands") { kind = MapKind.RandomIslands; return true; }
            if (n == "generated" || n == "generator" || n == "gen") { kind = MapKind.Generated; return true; }
            kind = MapKind.Sprint;
            return false;
        }

        static string CommandLineValue(string name)
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return null;
        }

        // Optional wind/wave/island config: "-sailsim-config <path>" on the command line,
        // otherwise SailSimConfig.json next to the Assets folder / the player.
        // Returns true if the file set the wind (race maps then keep it instead of their own).
        bool LoadConfig()
        {
            string path = CommandLineValue(ConfigArg);
            if (path == null)
                path = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", ConfigFileName);
            if (!File.Exists(path)) return false;

            try
            {
                string json = File.ReadAllText(path);
                Environment.ApplyJson(json);
                _configSetConditions = json.Contains("\"wind\"") || json.Contains("\"waves\"");
                // "map" and "islands" are optional; JsonUtility cannot tell a missing key from defaults.
                bool hasMap = json.Contains("\"map\"");
                if (hasMap)
                {
                    string name = JsonUtility.FromJson<MapConfig>(json).map;
                    MapKind kind;
                    if (TryParseMap(name, out kind)) map = kind;
                    else Debug.LogWarning("SailSim: unknown map '" + name + "' (use \"harbour\", \"sprint\", \"archipelago\", \"generated\" or \"random\")");
                }
                if (json.Contains("\"mode\"") || json.Contains("\"bot\"") || json.Contains("Collisions\""))
                {
                    MapConfig mc = JsonUtility.FromJson<MapConfig>(json);
                    if (json.Contains("\"splitCollisions\"")) splitCollisions = mc.splitCollisions;
                    if (json.Contains("\"botCollisions\"")) botCollisions = mc.botCollisions;
                    GameMode m;
                    if (TryParseMode(mc.mode, out m)) mode = m;
                    BotDifficulty d;
                    if (TryParseBot(mc.bot, out d)) botDifficulty = d;
                }
                if (json.Contains("\"mapSeed\"")) mapSeed = JsonUtility.FromJson<GeneratorConfig>(json).mapSeed;
                if (json.Contains("\"generator\""))
                {
                    GeneratorConfig.Block g = JsonUtility.FromJson<GeneratorConfig>(json).generator;
                    MapSetting st;
                    if (MapGenParams.TryParseSetting(g.setting, out st)) generator.setting = st;
                    else Debug.LogWarning("SailSim: unknown generator setting '" + g.setting + "' (use open, lake, river, coast or any)");
                    generator.areaSize = g.areaSize;
                    generator.islands = g.islands;
                    generator.landmarks = g.landmarks;
                    generator.shoals = g.shoals;
                    generator.navMarks = g.navMarks;
                    generator.current = g.current;
                    generator.arcade = g.arcade;
                    generator.Sanitize();
                }
                // (the generator block has an "islands" field of its own)
                if (json.Contains("\"islands\"") && !json.Contains("\"generator\""))
                {
                    Islands.settings = JsonUtility.FromJson<IslandConfig>(json).islands;
                    // an islands block without a map choice means the random layout (older configs)
                    if (!hasMap) map = MapKind.RandomIslands;
                }
                int look = json.IndexOf("\"appearance\"", StringComparison.Ordinal);
                if (look >= 0)
                {
                    // {"appearance": {...}}: read with the protocol's JSON reader (any keys AppearanceSpec knows)
                    var all = SailSim.Protocol.Json.Parse(json) as Dictionary<string, object>;
                    object block;
                    if (all != null && all.TryGetValue("appearance", out block) && block is Dictionary<string, object>)
                    {
                        try { _appearance = AppearanceSpec.Parse((Dictionary<string, object>)block, "appearance"); }
                        catch (ArgumentException e) { Debug.LogWarning("SailSim: config appearance: " + e.Message); }
                    }
                }
                Debug.Log("SailSim: loaded environment config from " + path);
                return json.Contains("\"wind\"");
            }
            catch (Exception e)
            {
                Debug.LogWarning("SailSim: could not read " + path + ": " + e.Message);
                return false;
            }
        }
    }
}
