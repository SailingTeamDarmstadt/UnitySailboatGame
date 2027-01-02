# SailSim – architecture contract

Small Unity sailboat game, human-playable now, later a simulation environment for
learned controllers (e.g. VLAs). Everything is created from code at runtime (no
hand-authored scenes, prefabs or materials), so the project can be built and
verified headlessly.

## Ground rules

- Unity 6 (6000.x), **built-in render pipeline**, C# only, no extra packages
  except `com.unity.inputsystem`.
- Use Unity 6 API names: `Rigidbody.linearVelocity`, `linearDamping`,
  `angularDamping`. Do not use `FindObjectOfType`-style lookups; use the
  singletons / references below.
- All code in `namespace SailSim`. No asmdef files (everything is in
  Assembly-CSharp).
- Materials are created at runtime: `Shader.Find("Standard")`, falling back to
  `"Legacy Shaders/Diffuse"`. Custom shaders live in `Assets/Resources/`.
- Physics must be deterministic given a seed: no `UnityEngine.Random` global
  state, no `Time.time` in physics. Use `EnvironmentManager.Instance.SimTime`.
- Nobody can compile while writing (Unity is not installed yet). Write
  conservative, obviously-correct C#; the integrator compiles afterwards.
- Only create/edit the files you own (see ownership). Do not create `.meta` files.

## Conventions

- Unity axes: Y up. Boat forward = local +Z, starboard = local +X.
- Compass: 0° = north = world +Z, 90° = east = world +X.
- Wind direction is the direction the wind comes **from** (meteorological).
  Wind from 0° blows towards -Z. Wave direction likewise is where waves come from.
- SI units (m, s, kg, m/s). Mean water level is y = 0.

## Public API (fixed – other modules compile against exactly this)

### Environment (`Assets/Scripts/Environment/`, shader in `Assets/Resources/`)

```csharp
[Serializable] public class WindSettings {
    public float directionDeg = 0f;        // from-direction
    public float speed = 6f;               // mean, m/s
    public float gustStrength = 0.2f;      // 0..1, fraction of mean speed
    public float gustPeriod = 12f;         // s
    public float directionVariationDeg = 8f;
    public int seed = 1;
}
[Serializable] public class WaveSettings {
    public float height = 0.4f;            // approx. significant wave height, m
    public float wavelength = 18f;         // dominant wavelength, m
    public bool alignWithWind = true;      // if true, directionDeg is ignored
    public float directionDeg = 0f;        // from-direction
    public float spreadDeg = 30f;
    public float steepness = 0.5f;         // 0..1 choppiness (Gerstner)
    public int waveCount = 6;              // 1..8 components
    public int seed = 1;
}
[DefaultExecutionOrder(-100)]
public class EnvironmentManager : MonoBehaviour {
    public static EnvironmentManager Instance { get; }   // set in Awake
    public WindSettings wind;                             // mutable at runtime
    public WaveSettings waves;                            // mutable at runtime
    public float SimTime { get; }      // += fixedDeltaTime in FixedUpdate
    public void ResetSim();            // SimTime = 0, regenerate from seeds
    public void MarkDirty();           // call after changing wind/waves fields
    public Vector3 GetWind(Vector3 worldPos);          // world m/s, at SimTime, y = 0
    public float   GetWaterHeight(Vector3 worldPos);   // world y of surface at (x,z)
    public Vector3 GetWaterNormal(Vector3 worldPos);
    public Vector3 GetWaterVelocity(Vector3 worldPos); // orbital velocity (may be approximate)
    public string  ToJson();                // { "wind": {...}, "waves": {...} }
    public void    ApplyJson(string json);  // overwrites settings, calls MarkDirty
}
public class WaterSurface : MonoBehaviour {
    public Transform follow;   // mesh recentres under this (snapped to grid)
    // builds its own mesh + material in Awake; visuals must match GetWaterHeight
    // (plus the boats' waves: BoatWake.Rise on the CPU, SailSimWakes.cginc in the shaders)
}
AppearanceSpec      // seed + optional overrides (Parse(dict, where) throws ArgumentException); Resolve(setting)
Appearance          // Apply(spec, map) once per world after EnsureSun, before islands and water;
                    // Current, Look (what was drawn), ProtocolJson(); null spec = the default look
Lamps, LampKit      // lights on marks, boats and landmarks (SailSimLamp.shader): a LampKit collects the lamps of one
                    // object into one mesh; Appearance.Apply switches them all by Look.navLights / houseLights
MeshKit             // vertex-coloured models of landmarks and vessels in one mesh: boxes, lofted hulls, rounded cabins, roofs,
                    // Window (glass, frame and, by its own draw, light); surface picks the detail SailSimLandmark.shader
                    // draws (tiles, boards, brick, stone, glass, gloss paint, corrugated steel)
RainCurtain         // rain mesh that follows the camera about to render (SailSimRain.shader)
```

### Boat (`Assets/Scripts/Boat/`)

```csharp
public struct BoatControls {
    public float rudder;   // -1..1, positive = turn to starboard
    public float sheet;    // 0..1, 0 = sail hauled in tight, 1 = fully eased
}
public interface IBoatControlSource { BoatControls GetControls(); }

BoatModels          // what boats look like, visuals only: the sailboat's fittings, the NPC boats (a model by name), the
                    // committee boat; hull shape and rig dimensions stay in HullShape and BoatGeometry
[RequireComponent(typeof(Rigidbody))]
public class Sailboat : MonoBehaviour {
    public IBoatControlSource ControlSource { get; set; }  // null => neutral controls
    public Rigidbody Body { get; }
    public BoatControls CurrentControls { get; }
    public float SpeedMps { get; }              // signed forward speed
    public float SpeedKnots { get; }
    public float HeadingDeg { get; }            // 0..360 compass
    public float HeelDeg { get; }               // positive = heeling to starboard
    public float PitchDeg { get; }
    public float BoomAngleDeg { get; }          // positive = boom out to starboard
    public float RudderAngleDeg { get; }
    public Vector3 TrueWind { get; }            // world m/s at the boat
    public float ApparentWindSpeed { get; }
    public float ApparentWindAngleDeg { get; }  // -180..180, 0 = from dead ahead, positive = from starboard
    public bool IsCapsized { get; }
    public void ResetState(Vector3 position, float headingDeg); // zero velocities, upright
}
public static class BoatFactory {
    // Builds the complete boat GameObject (visuals from primitives / procedural
    // meshes, collider, Rigidbody, Sailboat, animated boom + rudder).
    public static Sailboat Create(Vector3 position, float headingDeg);
}
```

Boat: ~6.5 m daysailer keelboat, ~1000 kg, single mainsail (+ optional fixed jib
visual). It must be self-righting enough to be fun, able to sail upwind to
roughly 45° true wind angle, stall in irons, and reach ~5–7 kn in 6–8 m/s wind.

### Control / UI (`Assets/Scripts/Control/`)

```csharp
public class HumanControlSource : MonoBehaviour, IBoatControlSource {
    public KeyScheme keys;                // Both / Wasd / Arrows (split screen)
    public event Action ResetRequested;   // R key
    public BoatControls GetControls();
}
public static class KeyInput { bool IsHeld(GameKey); }   // works with both input backends
public class ChaseCamera : MonoBehaviour { public Transform target; }  // mouse only inside its viewport
public static class Ui { }   // smooth IMGUI drawing for Hud and PauseMenu: layout units in, whole pixels out (Begin, Text, Line, Ring, ...)
public class GraphicsOptions : MonoBehaviour {   // Low / Medium / High and the frame limit (PauseMenu, PlayerPrefs)
    public static void SetLevel(GraphicsLevel l); public static void SetLimit(int fps);  // 0 = the display's rate
}   // batch mode, recordings and the protocol server take neither, so their pictures do not depend on a player's choice
public class Hud : MonoBehaviour {        // IMGUI, drawn inside cam's viewport
    public Sailboat boat; public Camera cam; public Racer racer;
}
```

### Islands (`Assets/Scripts/Terrain/`)

`IslandManager` evaluates one analytic heightfield for meshes, colliders and
`GetTerrainHeight / GetWaterDepth`. Islands are either random (`settings`) or
hand-placed (`authored`, an `IslandSpec[]`: centre, radius, height, `stretch`
along `axisDeg`, roughness, shelf width). `land` (a `LandSpec`, `IslandManager.Land.cs`) adds land
all round with the water carved out (lake basins, river channels, a sea beyond a coastline); the
height is the highest of the land and the islands, and the land is built as LOD tiles with trees.
The ground under houses, churches and land lighthouses is levelled (`IslandManager.pads`, from
`LandmarkBuilder.Pads`) in meshes, colliders and height queries alike; `IslandManager.Field` gives the
natural ground, without pads. Plants (`IslandManager.Trees.cs`, `TreeModels`, `FoliageAtlas`) are combined per
100 m piece; `SailSimFoliage.cginc` holds their sway and level of detail and is shared with the ground truth.

### Race (`Assets/Scripts/Race/`)

```csharp
RaceMapDefinition   // islands + MarkSpec[] + CourseWaypoint[] + start slots; RaceMaps.Archipelago()
MapGenerator        // Generate(seed, MapGenParams) -> RaceMapDefinition (deterministic), Check(map), Instruction(map);
                    // uses IslandManager.Field (the island terrain without building it) to test depths;
                    // MapGenParams.setting: open water, lake, river or coast (RaceMapDefinition.land);
                    // a square map area (areaSize) without a course: tasks come later (inline scenarios)
RaceManager         // singleton: Build(map), Register(boat, name) -> RaceEntrant, Restart(),
                    // RaceClock (s since gun, < 0 before), WaypointPoint(i), events WaypointPassed / EntrantFinished
RaceEntrant         // NextWaypoint, Started, Ocs, Finished, PassTimes[], MarkTouches
FloatingMark        // kinematic buoy / committee boat riding the waves; reports touches (standing: poles)
BuoyLook, BuoyBuilder  // a buoy's shape, paint, topmark, size, number, weathering; one procedural mesh each
                    // (MarkSpec.look, null = its MarkKind's own look); MarkBuilder builds every kind
LandmarkSpec, LandmarkBuilder  // RaceMapDefinition.landmarks: lighthouses, piers, fish farms, ...; Build,
                    // ProtocolJson (loaded.landmarks), Solid (loaded.land), TreeClearings (IslandManager.treeClear);
                    // models in LandmarkModels.cs, one vertex coloured mesh each (LandmarkMeshes.cs)
MapGenerator.NavMarks / .Landmarks  // PlaceNavMarks / PlaceLandmarks, each on a random stream of its own. Every solid
                    // thing goes in through Builder.TryStamp, which refuses it if navigable water would be cut off
                    // (Grid.FindWater: the largest connected stretch); Check runs the same test on the finished map
MapGenerator.Shoals  // PlaceShoals (after landmarks, before nav marks): shoals = islands with IslandSpec.submerge,
                    // with their marks (ids shoal-<n>-<k>); Check treats them like islands
MapFeatureSpec, MapFeatures  // RaceMapDefinition.features (MapGenerator.Features.cs, RecordFeatures: geometry
                    // only, no draws); ProtocolJson -> loaded.features
GroundTruth         // (Sim/) segmentation, instance, depth and boxes for a camera (SailSimGT*.shaders; the water
                    // one repeats SailSimWater's wave displacement: change both together); GroundTruthTag
WaterEffects        // (Environment/) per-camera planar reflection, wakes of the nearest boats, foam objects
BoatWake            // (Boat/) the waves a boat makes, summed over its track: Evaluate/Rise/Float for things that
                    // float, PushNearest bakes them into a texture (SailSimWakeBake.shader): change both together.
                    // GetWaterHeight leaves them out; whatever floats adds them with BoatWake.Float
WaterTextures       // (Environment/) tiling wind-wave slopes and foam for SailSim/Water, computed once
CourseAutopilot     // IBoatControlSource that sails the course (tests, the vs-bot opponent)
FloatingBarrel, BoostPickup, NpcBoat, rocks awash  // course hazards built by HazardBuilder from
                    // the map's barrelFields / boostPickups / npcRoutes / rockClusters;
                    // RaceManager.IgnoreHazards(boat) lets autopilots pass through them
BarrelMesh          // procedural steel drum (rims, hoops, worn paint, rust), cached per colour/variant
BoatBoost           // (Boat/) one-shot speed kick given by a BoostPickup
Whale, Whirlpool, WindPatchMarker   // (Race/SeaLife.cs) built by RaceManager from whales / whirlpools /
                    // windPatches; gusts and calms change the wind via EnvironmentManager.AddWindPatch,
                    // the whirlpool moves the water (ISurfaceCurrent, EnvironmentManager.AddCurrent),
                    // which Sailboat adds to the water velocity its hull, keel and rudder see, and sinks
                    // the surface into a funnel (EnvironmentManager.AddSurfaceDip: in GetWaterHeight /
                    // GetWaterNormal and drawn by SailSimWater.shader with the spiral foam)
WhaleModel          // procedural whale mesh (SailSimVertexLit.shader), tail bent on the CPU each frame
```

Waypoint rules: lines and gates count when crossed in the leg direction; a
rounding counts when the boat crosses the ray from the mark to the outside of the
turn, counter-clockwise for port and clockwise for starboard. All timing uses
`SimTime`.

### Game modes (in `GameBootstrap`)

`GameMode` Solo / VsBot / SplitScreen. `GameBootstrap.Racers` lists every boat (`Racer`: boat,
livery, entrant, keyboard source or autopilot, camera, HUD); player 1 is also `Boat` /
`PlayerEntrant` / `Env`. Split screen uses two cameras (left/right viewport rects) and two
water grids on layers 29 / 30, each hidden from the other camera.

### Simulator protocol server (`Assets/Scripts/Protocol/`)

The WebSocket server of `sailboat-simulator`'s simulator protocol, only with `-sailsim-server`
(README, "Simulator protocol server"). `ProtocolServer` (DontDestroyOnLoad) owns a minimal RFC 6455
`WebSocketServer` (network I/O on its own threads, messages to the main thread through a queue)
and one `ProtocolSession` per connection. A `load` sets `GameBootstrap.Session` (a `SessionSetup`:
map, weather, boats with their controllers) and reloads the scene; `GameBootstrap` then builds
that world instead of a game mode. Lockstep freezes `Time.timeScale` between requests and runs
whole ticks with `Time.captureDeltaTime`; `TickStart` / `TickEnd` (execution order -1000 / 10000)
count and bracket each tick. A protocol `reset` (SimTime back to 0) calls `ResetEpisode()` on
marks, barrels, motorboats and whales so their SimTime-keyed state starts over. `Whale.BoatThrown`
reports whale hits.

When the next session has the same islands, the built ground is carried over the reload (`IslandManager.Keep`,
`TakeKept`): building it is nearly all the time a load takes. A river's current goes with it.
It is inactive during the reload, so that its colliders join the new world's physics scene as a fresh build's do.

In lockstep every load gets a physics scene of its own (`GameBootstrap.ReloadScene(true)`), stepped by
`PhysicsStep` after all other FixedUpdates. Unity's default physics scene outlives a scene reload, and contacts
between boats then came out differently depending on which worlds had been loaded before.

### Integration (owned by the integrator – do not write these)

`Assets/Scripts/GameBootstrap.cs`, `Assets/Scripts/Sim/*`, `Assets/Editor/*`,
`Packages/`, `ProjectSettings/`, `README.md`.
