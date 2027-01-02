# SailSim

Small Unity sailboat game: sail a 6.5 m keelboat in configurable wind and waves.
Human-playable now; structured so a learned controller (e.g. a VLA) can drive
the same boat later.

## Run

1. Unity Hub → **Add → Add project from disk** → this folder (Unity 6000.3.28f1).
2. Open `Assets/Scenes/Main.unity` and press Play.

Everything (water, islands, marks, boat, camera, HUD) is built from code by `GameBootstrap`, so
there are no prefabs or materials to maintain.

## Controls

| Key | Action |
| --- | --- |
| A / D or ← / → | Rudder port / starboard |
| W / S or ↑ / ↓ | Ease the sail out (open) / haul it in (close) |
| R | Reset all boats and restart the race countdown, in the same conditions |
| T | The same, in newly drawn random conditions (light, wind, waves) |
| Right mouse drag, scroll | Orbit / zoom camera (split screen: the view under the pointer) |
| H | Hide HUD |
| Esc | Pause; settings for wind, waves, graphics, frame rate, game mode and bot level |
| 1 / 2 / 3 | Solo / race the bot / two-player split screen |
| B | Bot level: Easy → Normal → Hard (vs-bot mode) |

In split screen, player 1 (left view, white boat) uses **WASD** and player 2 (right view,
red boat) uses the **arrow keys**; R and T restart for both.

### Gamepad

| Control | Action |
| --- | --- |
| Left stick / d-pad ← → | Rudder (the stick in proportion) |
| LT / d-pad ↑ | Ease the sail out (faster the harder you pull) |
| RT / d-pad ↓ | Haul the sail in |
| Y | Restart |
| X | Restart in new random conditions |
| View | Hide HUD |
| Menu | Pause / settings (the menu itself is used with the mouse) |

Single player takes any pad; in split screen the first pad drives player 1, the second player 2.
Keyboard and pad work at the same time.

Wired Xbox One controllers have no macOS driver, so the editor and Mac builds don't see them,
but Chrome has its own driver for them: use the browser build. In a browser a pad only appears
after its first button press.

## Browser build

Needs **Web Build Support** for the editor version (Unity Hub → Installs → Add modules).
Menu **SailSim → Build for Browser (WebGL)**, or

    Unity -batchmode -quit -projectPath . -executeMethod SailSim.EditorTools.WebBuild.Run

writes `Builds/WebGL`. Serve it over HTTP and open it in Chrome:

    python3 -m http.server 8080 -d Builds/WebGL     # http://localhost:8080

The protocol server is not in the browser build.

`.github/workflows/pages.yml` builds it on every push to `main`/`master` and publishes it on
GitHub Pages (setup steps at the top of the file). Pages is HTTPS, so gamepads work on any
device; Chrome only lets secure pages (and `localhost`) read them.

The boom is not steered directly: the sheet sets how far out it may swing.
Haul in (S / ↓) to go upwind (about 45° off the wind is the limit), ease out (W / ↑) downwind.

## Game modes

| Mode | What | Choose with |
| --- | --- | --- |
| Solo | you against the clock (best time saved per map) | key 1, `solo` |
| Vs bot | you against a charcoal/orange bot boat (race maps only) | key 2, `bot` |
| Split screen | two players on one keyboard, left/right views | key 3, `split` |

Set the start mode with `GameBootstrap.mode`, `"mode": "bot"` in the config file or
`-sailsim-mode bot` on the command line; the bot level with `botDifficulty`, `"bot": "hard"`
or `-sailsim-bot hard`. Switching mode in game reloads the scene (wind sliders reset to the map's).

The bot is the `CourseAutopilot`. It sails under the same conditions as you: barrels, rocks and
motorboats are solid for it, whales throw it and whirlpools carry it. Its levels change the boat,
not the lines it sails: Easy has 80 % sail and rounds marks wide, Hard has 70 % hull drag. On
Island Sprint it finishes in about **3:10–4:00 / 3:00–4:05 / 2:50–3:20** (Easy / Normal / Hard),
depending on how the whales and motorboats happen to line up with it.

How it gets round:

- **Route**: a grid over the course marks islands and shallows (deeper with bigger waves),
  whirlpools, rocks, the barrel field and marks as blocked; A* (`CourseRouter`), costed for
  the wind (beating takes about twice as long), finds the way round them, and the bot steers for
  the farthest point of it in sight. Where a map has autopilot via-points (`CourseWaypoint.autopilotVia`;
  on Island Sprint round the north end of the barrel field and, on leg 4, between the whirlpool and
  the Needle) it follows them while the wind is within 45° of the map's design wind; otherwise the
  router chooses.
- **The next few seconds**: ten times a second it tries headings up to 80° off its course and
  sails each one 7 s ahead against where the motorboats will be (their loops are fixed), where
  bubbling whales will come up, the rocks, barrels, marks, whirlpools and shallows, and takes the
  cheapest; a power-up near its path draws it a little.
- **Boat handling**: it eases to bear away and sheets in part way to gybe (a fully eased boom
  slamming across broaches the boat), eases when heeled over in strong wind, reverses the rudder
  when going astern, tacks early when shallows lie ahead, and if it runs aground sails for the
  deepest water nearby.

At the start it sails straight for the line from its slot and times it, easing the sail out to
lose speed when it would get there before the gun (it crosses 2-4 s after it). It rounds a mark
on an arc about 8 m out (Easy 14 m, Hard 7 m), turning as it goes round rather than overshooting
and turning afterwards. It also steers clear of boats close ahead or alongside (less so right at a
mark), and comes back to start or finish again if it crossed a line outside its ends.

In other weather (Esc menu, config file) it keeps going but is slower: about 4:00–4:40 with the
wind from the west, south or north-east, 5:10 with an easterly (the start and leg 1 become a
beat), 5:00–7:45 in 14 m/s with 1.5 m waves (where the old autopilot ran aground; how long
depends on whether a whale throws it into the whirlpool) and 7:10–7:40 in a 4 m/s breeze (too
slow to get out of a whale's way; the old autopilot, sailing through hazards, took 4:47). At
20 m/s with 2.5 m waves it cannot get round (neither could the old autopilot), and a whale can
throw it onto a shoal it cannot sail off in light air.

With two boats, both start side by side, mirrored about the line from the middle of the start
line to where they pass the first mark, so both sail the same distance. On the Sprint start the
northern boat still sails a slightly freer angle to Mark 1 (worth about 2 s in an autopilot test);
against the bot, the bot takes that slot, in split screen it is player 1's.

Against the bot, boats collide; in split screen they sail through each other. The Esc menu has a
"Boats collide" toggle for the current mode (applies at once); the defaults are `botCollisions` /
`splitCollisions` in the inspector or the config file. Every boat starts on its own slot, 14 m apart. The HUD shows your place, the standings, the other boats on the minimap and
name tags over them. In split screen one larger minimap (both players' boats, trails and next
marks) and both players' keys sit in a shared box at the bottom centre.

Some keyboards cannot register many keys at once, so a key held by one player may block a key
of the other. That is a hardware limit (key rollover); an external keyboard usually helps.

Headless check (every boat sailed by the autopilot; split mode also writes frames to `Logs/Versus/`):

```sh
Unity -batchmode -projectPath . -executeMethod SailSim.EditorTools.VersusTest.Run \
  -sailsim-mode bot -sailsim-bot hard -logFile versus.log
grep '^VERSUS' versus.log
```

The bot alone (your boat parked out of the way), with its leg times, every hazard it touches and
a chart of its track with the hazards in `Logs/Bot/`. `-bottest-delay 9` restarts the race 9 s in,
which shifts the whale and motorboat schedules against the bot; `-sailsim-config` tries other
weather:

```sh
Unity -batchmode -projectPath . -executeMethod SailSim.EditorTools.BotTest.Run \
  -sailsim-mode bot -sailsim-bot normal -bottest-delay 9 -logFile bot.log
grep '^BOTTEST' bot.log
```

## Graphics settings

In the Esc menu, remembered between runs. They change the picture only, never the simulation.

- **Frames per second:** at most 30, 60 (default), 120 or as many as the display shows. While another program is in
  front the game draws 10 (not in the browser).
- **Level:** Low, Medium (default in the browser) or High (default elsewhere).

| | High | Medium | Low |
|---|---|---|---|
| water shader | full | fewer layers of detail | fewer layers of detail |
| reflections of shore and boats | half resolution | quarter resolution | none |
| shadows | to 150 m, 4 cascades | to 70 m, 2 cascades | none |
| trees in full detail | to about 200 m | to about 120 m | to about 70 m |
| objects with foam round them | 32 | 16 | 8 |
| ms a frame, chase camera, 1920×1080 | 5.6 | 4.5 | 3.7 |
| ms a frame, chase camera, 3024×1964 (measured before the bow waves, which add about 0.5) | 9.1 | 7.2 | 5.5 |

Measured on an Apple M5 Pro, each part switched off in turn: at 1920×1080 the water is about 4 of the 5.6 ms, shadows
0.6 (1.2 among trees), the boats' waves 1.0 of that, reflections 0.3 to 0.5, anti-aliasing next to nothing.

Batch mode, recordings and the protocol server ignore the saved choices: they render as the project's quality settings
say (the same picture as High) and without a limit. `-sailsim-graphics low|medium|high` and `-sailsim-fps N` (0 = the
display's rate) work there too. See `GraphicsOptions`.

## Wind and waves

- **In game:** press Esc (pauses the game) and use the sliders.
- **Random conditions** (on by default, Esc menu): the game starts in light and weather of its own draw,
  wind (6-10 m/s, within 15° of the direction the map is laid for), gusts and waves (0.2-0.9 m, higher in
  more wind). The HUD shows them. R restarts in the same conditions, T draws new ones, and so does changing map or
  mode. Best times are neither shown nor saved, and switching it off brings the map's own
  conditions back. It starts off in batch mode (checks, recordings) and when the config file sets wind, waves or
  appearance. `-sailsim-random-conditions [seed]` turns it on there too (with a seed the draws repeat),
  `-sailsim-random-conditions off` turns it off. Protocol sessions ignore it. See `RaceConditions`.
- **Inspector:** `Environment` object → `EnvironmentManager` → `wind` / `waves`.
- **File:** `SailSimConfig.json` next to `Assets/` (or `-sailsim-config <path>`
  on the command line), same shape as `EnvironmentManager.ToJson()`:

```json
{
  "wind":  { "directionDeg": 0, "speed": 6, "gustStrength": 0.2, "gustPeriod": 12,
             "directionVariationDeg": 8, "seed": 1 },
  "waves": { "height": 0.4, "wavelength": 18, "alignWithWind": true, "directionDeg": 0,
             "spreadDeg": 30, "steepness": 0.5, "waveCount": 6, "seed": 1 }
}
```

Directions are compass "from" directions (0 = north = +Z, 90 = east = +X).

## Race minigame: Harbour Run (default map)

A 3 minute point-to-point course (`RaceMaps.Harbour`, about 730 m) from the open sea into a harbour
town, with the 8 m/s northerly wind the map sets and a clear evening light of its own. Every leg is a
reach or a run, with a gybe at each mark. It is the map the browser build and the GitHub page start with.

1. **Start** heading west: a short beam reach through lost cargo under the stern of a container ship at
   anchor to **Mark 1** off the fish farm, leave it to **port**. The power-up close to the ship lies in
   her wind shadow.
2. SE through the Gannet Stacks to **Mark 2**, leave to **starboard**. The stacks are a maze: rocks from the
   north and the south overlap, so the way bends SE, ENE and SE again, and nothing marks the gaps.
   Going round the south of them is possible but longer.
3. Broad reach SW along the Kittiwake Cliffs, the steep side of Kirkholm, to **Mark 3**, leave to **port**.
   The Anvil, a reef just under water, lies on the other side (south cardinal: pass south of it), then a
   tall sea stack; a power-up floats close under the cliffs.
   A whale surfaces right before the mark, and a second reef, The Cobbler, lies outside the turn (east
   cardinal: pass east of it), so do not round wide.
4. Short broad reach SE through the barrels and under the bridge to Kirkholm, past a whirlpool, to the
   **finish line** off the town.

Kirkholm is a tilted island (`IslandSpec.scarp`): cliffs to the right of its `axisDeg`, and from the
crest the land falls gently to a beach on the left.

Whales, motorboats, gusts and calms work as on Island Sprint (below). The autopilot takes about
3:35 / 3:05 / 2:55 (Easy / Normal / Hard). The coast is a `LandSpec`, the islands use the generator's
looks, and the landmarks (ship, bridge, lighthouses, marina, houses, fish farm, wind farm) find their
shores and ground heights on the terrain, so they follow when the coast is moved. The light is
`RaceMapDefinition.appearance`; the config's `"appearance"` or `-sailsim-appearance-seed` wins over it.

The Esc menu switches between Harbour Run, Island Sprint and Archipelago.

## Race minigame: Island Sprint

A 2–3 minute point-to-point course (`RaceMaps.Sprint`, ~650 m), laid for the
8 m/s northerly wind the map sets. No beating: every leg is a reach or a run and
each mark needs a gybe.

1. **Start**: 10 s countdown, then cross the north–south line (start boat / orange
   pin) heading east. Over the line at the gun = OCS: go back behind it.
2. Beam reach east to **Mark 1**, leave it to **starboard**.
3. Broad reach SW through the Narrows (Northpoint / Kettle) to **Mark 2**, leave to **port**.
4. Reach ESE to **Mark 3**, leave to **starboard**.
5. Broad reach SW through the Needle (two rocks) to the **finish line**.

**Action on the course** (map data: `barrelFields`, `boostPickups`, `npcRoutes`, `rockClusters`,
`whales`, `whirlpools`, `windPatches` in `RaceMapDefinition`):

- **Barrel field** across leg 1: ~30 floating red and blue drums in staggered rows that drift and
  bob. They are solid: hitting one costs speed and knocks it away a few metres (R puts them back).
  Weave through or go round the ends.
- **Power-ups**: five spinning cyan gems over a glowing ring, each 15-20 m off the direct line.
  Touch one for a single kick of +3.5 m/s along the bow (capped at 17.5 kn, "BOOST!" in the HUD);
  it is then gone for everyone until the restart.
- **Rocks**: a cluster of rocks awash (weathered boulders 1-4 m out of the water) on the line just after Mark 2. Solid.
- **Motor traffic** on fixed loops, none of it gives way: a motorboat across leg 1 after the
  start, a jet ski at the Narrows entrance, a patrol boat at the Narrows exit, a fishing boat
  across legs 2 and 3 and a slow ferry turning just after the Needle.

- **Whales** (seven: one each on legs 1-3, four on the last leg) swim circles under water and come
  up every 9-11 s. Every other time, a whale aims at the nearest boat within 35 m: a growing oval
  of bubbles, long along the whale's path, marks where that boat will be about 1.5 s after the
  bubbles end if it holds its course - turn away or get hit. You are hit only if the whale's body
  comes up under your hull: you lose most of your speed, are thrown sideways away from it and
  slewed round ("WHALE!"), and are then left alone by all whales for 20 s. While a whale is up it
  is solid: sail into it and you stop.
- **Whirlpool** on leg 4 (48 m across, with the leg-4 power-up near its centre): water flowing
  inwards along the drawn spiral, strongest in the lighter band round each line (about a third
  of that between lines) and faster towards the centre (~3 m/s at the rim, ~7 m/s inside). It is
  real moving water: you keep your speed through the water but get carried along the lines, and
  can ride a line or cut across between them. Strength: `maxCurrent` in the map's `WhirlpoolSpec`.
  The sea surface sinks into a funnel (about 3 m deep at the centre); boats ride down into it.
- **Gusts and calms**: darker, ruffled water (cat's paws) has ~35 % more wind; pale, glassy water
  about half (in the lee of Northpoint and the Needle, and south of the line on leg 3).

All of it is on the minimap and works the same for every boat, the bot included.

The whale is a procedural mesh (`WhaleModel`): its tail beats as it swims, and when it comes
up its body follows one arched path over the surfacing spot, so it blows, rolls its humped back
over and slips down head first with the flukes coming up last. To use a real model instead (not animated), put an FBX at
`Assets/Resources/Models/Whale.fbx` (e.g. the CC0 [Whale by Quaternius](https://poly.pizza/m/JGFwp6xWgk));
it is turned to face along its longest axis and scaled to 12 m.

The map uses the **arcade boat** (`BoatTuning.Arcade`: more sail, less wave drag,
lower centre of mass, bigger rudder): about 9–11 kn reaching and 7–8 kn running,
against 4–4.5 kn for the realistic boat. The built-in autopilot finishes in about
2:58; your best hand-sailed time per map is saved and shown in the HUD (with random conditions off). R restarts.

The HUD shows the countdown, the race clock, the next mark (with a pointer in the
3D view) and the course on the minimap. A yellow dashed arrow on the water round every mark shows which
way to go round it; it disappears once you have rounded that mark (in split screen each player
sees their own arrows). Touching a mark is counted.

`RaceManager` tracks any number of boats (`Register(boat, name)`, `Standings()`, `Place(e)`);
the map has three start slots. `CourseAutopilot` is an `IBoatControlSource` that sails the
course and can drive opponent boats. Agents get the race state in
`BoatObservation` (`nextWaypoint`, `nextWaypointBearingDeg`, `raceClock`, ...).

Other maps: `harbour` (the default, above), `archipelago` (a ~28 min triangle course with a long beat, realistic
boat) and `random` (the free-sailing random islands). Choose with
`GameBootstrap.map`, `"map": "..."` in the config file, or `-sailsim-map <name>` on
the command line. A `wind` block in the config file overrides the map's wind.

Headless check of the course (autopilot sails it; chart and frames go to `Logs/Race/`):

```sh
/Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -projectPath . -executeMethod SailSim.EditorTools.RaceTest.Run -logFile race.log
grep '^RACE' race.log
```

Boat speed per wind angle (islands removed), optionally with other tuning values:

```sh
Unity -batchmode -projectPath . -executeMethod SailSim.EditorTools.SpeedTest.Run \
  -tune "arcade" -logFile speed.log          # or -tune "sail=32,wave=0.001,com=-1.3,wind=8"
grep '^SPEED' speed.log
```

## Generated maps

`MapGenerator.Generate(seed, params)` (`Assets/Scripts/Race/MapGenerator.cs`) builds a random map:
the same seed and parameters always give the same map. It is meant for collecting data and for
training and evaluating controllers in many different places.

- **The map first, the task later.** A generated map has no course and no hazards. Whoever uses it sets
  the task in it: over the protocol, an inline scenario on `"map": "generated"` brings its own course,
  start, wind and buoys. In the game such a map is for free sailing (no race, no bot).
- **Map area** (`areaSize`, default 1000 m, 500-2000): a square centred on the origin. Islands, shoals,
  landmarks and buoys are placed in it, their number per km², so a larger area holds more things rather
  than larger ones. Water and land go on beyond it as scenery (a mainland, far islands, more
  bridges, wind turbines and ships at anchor). `loaded.area` and `loaded.land` give the area and its land mask.
- **Order.** The water of the setting, islands, their looks, a check of the navigable water, a start,
  landmarks, shoals, navigation buoys, a second check, and the names of the features.
- **Settings** (`MapGenParams.setting`). `open` (the default) is open water with islands, sometimes with
  a mainland along one side. The others put land round the water (`RaceMapDefinition.land`, a `LandSpec`):
  - `lake`: land all round. One oval, a long and gently bent finger lake that runs on out of the area,
    or overlapping lobes, with up to four arms and bays reaching into the land.
  - `river`: a river 80-340 m wide through the area, straight, winding or meandering (a sine-generated
    curve with a slow wobble), its width varying along it. `islands` sets what is in it: islands in
    mid-stream (the river widens round them), islands in side arms, sandbars on the inside of bends, and
    groyne fields (rows of short rock jetties from one or both banks on straight stretches). The water is
    6-16 m deep. The river flows, one way or the other: up to 0.75 m/s in mid-stream (times `current`),
    faster where it narrows, slacker in the shallows by the banks and in the lee of islands and groynes,
    about half as fast in side arms. It moves the boats as the whirlpools do
    (`EnvironmentManager.GetSurfaceCurrent`); `IslandManager.GetRiverCurrent` reads it.
  - `coast`: land on one side, the open sea on the other, the land about 15-50 % of the area. The
    coastline swings in bays and points, may have a large bay or a headland, and has inlets (fjords on a
    rocky coast); islands offshore.
  - `any`: one of the four, from the seed.

  The land has a look of its own (green, mixed, rocky with cliffs and mountains behind, or low and
  sandy with dunes and heath), banks or beaches and cliffs in stretches along the shore (their
  height and edge varying along it), hills rising close behind, sometimes mountains further off,
  and trees. Sea coasts are cliffed more often and higher than lake shores. Lake and coast shores
  that are rocky (some mixed or green ones too) have rocks and sea stacks just off them.
- **Parameters** (`MapGenParams`): `setting`, `areaSize`, `islands`, `landmarks`, `shoals` and `navMarks`
  (0-1 each, default 0.5), `current` (0-2, times the river's drawn current) and `arcade` (the boat).
  The default wind (direction, 5-9 m/s) is drawn from the seed; a scenario or the options can set another.
- **Islands** come as pieces of scenery of every size and shape: single islands from 5 m rocks to
  170 m (round to 6 times as long as wide, smooth to ragged), scatters of rocks, winding chains (joined
  into long, bent islands or with straits between), crescents round a bay, big islands with peninsulas,
  and channels (two long, ragged islands with a 25-80 m passage between). Most stand in clusters with open
  water between, the rest on their own; the number of clusters, how tight they are and the share outside
  them are drawn per map. Two pieces keep at least 30 m apart, shallows included. Coasts can be
  bent by noise (`IslandSpec.warp`: hooks, inlets, irregular bays) and be rougher (`roughness` up
  to 3). Overlapping parts of a piece are one island: the terrain is the highest of them.
- **Looks.** Every piece of scenery gets a look (`IslandKind`,
  `IslandSpec.kind`): `Stack` (sea stacks and skerries: small, steep, jagged rock spires and low
  awash rocks, no beach, no trees; the scatters of rocks become clusters of them), `Sandy` (low and
  flat, wide pale beaches, a dune ridge, sparse scrub), `Rocky` (cliffs at the waterline, knobbly
  bare rock, patchy vegetation, coves), `Green` (forested hills, narrow beaches) and `Mixed` (rocky
  headlands and cliffs with beaches in the bays). The kind suits the piece (a scatter of rocks is
  stacks, a peninsula is more often mixed or green) and the pieces of one island share it and its
  palette (`IslandSpec.lookSeed`): lighter or darker, warmer or cooler rock, sand and greens, all
  natural colours. With land round the water 7 in 10 take the land's own look. The landforms only ever
  shrink inside the room an island was given (narrower shelves, coves cut inwards). Every landform
  is in the one height function, so the visual mesh, the collider, `GetWaterDepth`, the land mask
  and the map check agree (a stack in the camera image is land in the mask and stops the boat).
  Steep looks get finer meshes (a stack's cells are 0.35-1 m). Hand-made maps keep the classic look
  (a green hill with a beach rim) unless an `IslandSpec` asks for a kind.
  Vegetated ground of the newer looks and of the land is shaded in meadow, scrub and dry patches (field
  scale, about 90, 25 and 6 m) with tussocks near the camera (`SailSimTerrain.shader`). Bushes grow thick
  along the top of the shore and in patches and hedge lines further in (land: up to 14000 within 400 m of
  the water, `maxLandBushes`; islands of the newer looks: up to 260 each), reeds along low lake and river
  banks (`maxLandReeds`, visual only), and the land's trees go to the tiles nearest the water first (up to
  8000, `maxLandTrees`). Classic islands look as they always did.
- **Buoys** (`navMarks`). Real world buoyage in the map area, from a random stream of its own (the
  rest of the map is that of `navMarks` 0): lateral marks along both river banks
  (numbered upstream, red even and green odd) and across narrows, in IALA region A as in Germany (red to port going upstream),
  cardinal marks on the open side of rocks, isolated danger marks on lone rocks, safe water and
  yellow special marks, mooring fields in sheltered water, strings of fishing floats, and channel poles
  along the shallows. Course marks are not among them: they come with the task. A buoy's look is a `BuoyLook` (`MarkSpec.look`): shape (`can`, `cone`,
  `sphere`, `pillar`, `spar`, `tetrahedron`, `cylinder`, `inflatable`, `mooring_ball`, `float`,
  `pole`), paint in bands or vertical stripes, an IALA topmark, size, a flag, up to 3 painted digits
  or letters, and weathering seeded by the mark and the appearance seed. Flags (on buoys, racing marks and the
  committee boat) fly downwind in the local wind, flutter, and droop in a calm (`WindFlag`). Names always give the true
  paint colours. Buoys keep clear of the start and the landmarks, and one that would cut water off is
  left out.
- **Features** (`RaceMapDefinition.features`, `MapFeatures`, `MapGenerator.Features.cs`): the natural
  places the generator made, recorded from its geometry (no random draws, so the maps are unchanged)
  for instructions: lake, arm, bay, cove, inlet (a "fjord" on rocky land), headland, peninsula, coast,
  river, river_bend, side_arm, narrows, channel, groyne_field, island, islet, rock, rocks, island_chain,
  island_group, sandbar, shoal. Each has a unique `description` ("the wide bay in the south-west", "the
  second bend going downstream", "the eastern island of the chain of islands"), a short `name`,
  a position, an outline and fields of its kind (a bay's mouth and opening direction, a headland's tip,
  a river's centre line, flow and width, a bend's turn and inside bank, a side arm's entrances, the
  width of narrows and what they lie between, ...). Places are named by where they lie in the map area; features far outside it are left out, and
  hand-made maps have none. Sent in `loaded.features`.
- **Shoals** (`shoals`, `MapGenerator.Shoals.cs`): shallows under the water in the map area, from a
  stream of their own, each always with the marks that warn of it (IALA, the map's region): banks of
  sand and reefs of rock in open water (an isolated danger mark on a small one, one to four cardinals
  on the sides facing open water on a larger one; a reef has a few rocks awash), spits running out
  from a shore (a cardinal off the tip), and banks along a river (lateral marks along their channel
  side, buoyage upstream). A shoal is an island lowered as a whole (`IslandSpec.submerge`), its top
  0.2 to 1.1 m under water: the keel (1.3 m) grounds on it, the router and `loaded.land` see it, and
  it shows as lighter water only in clear water seen from above; murky or overcast, or from the deck,
  the marks are what tells it. Feature kind `shoal` (named shoal, reef, spit or sandbank): `type`
  (`bank`, `reef`, `spit`, `river_bank`), `least_depth`, `length`, `width`, `axis` (a spit's
  `points_to` and `tip`), `rocks_awash`, `marked_by` (mark ids, as in `loaded.buoys` and ground truth),
  and an outline where it is shallower than 2 m. `CourseInstruction` mentions one near a leg
  ("shallows marked by the black and red pillar ...").
- **Landmarks** (`landmarks`). Built things, from a stream of their own as well, suited to the
  setting (`LandmarkSpec`, `RaceMapDefinition.landmarks`, built by `LandmarkBuilder` as one
  procedural mesh each): lighthouses in six styles on headlands, islets and rocks, beacons on rocks,
  piers, small marinas with moored boats, breakwaters with a light (red or green by the harbour side, as in Germany), fish farms (ring pens with a feed
  barge, square pens on lakes, yellow special marks at the corners), boats on moorings (they swing
  to the wind), houses, villages, churches, boathouses, beach huts, bridges over rivers (every deck
  at least 13 m above the water, so boats with their 8.5 m mast pass under, between the piers), offshore wind
  turbines and ships at anchor in deep water, these three both in the map area and beyond it. Solid parts in the
  water have colliders, are land in `loaded.land` and count in the water check like
  the islands; buildings on land are scenery and keep the trees away.
  In a marina the pontoons, the fingers and each boat are solid by themselves, so a boat can sail into a free
  berth. The bot, the water check and `loaded.land` still count the rows of berths as blocked (`LandmarkPart.keepClear`).
- **Checked.** Every map is tested on a 4 m grid over the island terrain (the same height function
  the game uses), the landmarks and the buoys. The largest connected stretch of navigable water (at least
  4.5 m deep, 8 m from anything solid) must cover enough of the area (45 % on open water, 30 % by a coast,
  25 % on a lake, 4 % on a river, which must also be open from end to end), and the start must lie in it. A
  map that fails is drawn again. A shoal, landmark or buoy that would cut water off is left out.
  `MapGenerator.Check(map)` runs the same test on any generated map. For a map with a course it tests the
  course instead: marks and start in deep water, room to round every mark, every leg sailable without a
  long detour (A*). The three hand-made maps pass it.
- **Instruction.** `CourseInstruction` describes any map's course in words, for a policy that has
  a compass, GPS and a chart. It gives compass bearings and distances from one course element to the
  next, the rounding side, what the marks look like, a nearby island for each mark, upwind legs (tack),
  and the hazards along each leg:
  "After the start signal, cross the start line between the white committee boat and the orange pin
  buoy, heading north. Then sail about 350 m north to the yellow buoy (with an island about 150 m to
  its north-west) and leave it to starboard. This leg is upwind, so you will have to tack. ..."
  `Text(map, 0)` is the canonical wording, `Text(map, k)` a paraphrase, and `Steps(map)` one sentence
  per course element. The protocol sends all three in `loaded.instruction` for the built-in
  maps, and `VideoRecorder` writes them next to its videos (`<map>-instruction.txt`).

To play one, use `-sailsim-map generated -sailsim-map-seed 7` (and `-sailsim-map-setting river` for
a setting other than open water) or the config file:

```json
"map": "generated", "mapSeed": 7,
"generator": { "setting": "open", "areaSize": 1000, "islands": 0.5, "landmarks": 0.5, "shoals": 0.5,
               "navMarks": 0.5, "current": 1, "arcade": true },
"appearance": { "seed": 3 }
```

## Appearance

Light, sky, weather and water colour, apart from the map: `AppearanceSpec`
(`Assets/Scripts/Environment/Appearance.cs`), drawn from a seed of its own, so one map can be shown
under many looks. Without one the game looks as it
always did, except on Harbour Run, which brings its own (`RaceMapDefinition.appearance`). Set it with `-sailsim-appearance-seed N`, the config's `"appearance"` block or the
protocol's `options.appearance`. Every key but `seed` is drawn from the seed when missing and wins
over the draw when given:

| key | range | |
|---|---|---|
| `seed` | int >= 0 | the draw |
| `time_of_day` | 5-20 h | the sun from a simple sun model (latitude and season from the seed) |
| `sun_elevation`, `sun_azimuth` | 1-75 deg, 0-360 deg | the sun outright (azimuth: compass, 0 north) |
| `cloud_cover` | 0-1 | clear to overcast |
| `visibility` | 150-2500 m | fog end (replaces the map's own fog) |
| `haze` | 0-1 | |
| `rain` | 0-1 | rain streaks near the camera; above 0.35 the light is overcast |
| `water_color` | name or [r, g, b] | `blue`, `teal`, `green`, `brown`, `dark` |
| `turbidity` | 0-1 | 0 = sand seen 4 m down, 1 = murky |
| `exposure` | 0.6-1.4 | |

The draw: clear 30 %, fair 22 %, broken cloud 14 %, overcast 12 %, hazy 9 %, fog 6 %, rain 7 %;
half the days within 3 h of sunrise or sunset (low sun ahead and behind, glare, backlight); water
by the map's setting (rivers brown, green or dark and murky, lakes green, dark, teal or brown,
coasts teal, blue or green and clear, the open sea blue, teal or dark), greyer on grey days. Sun
colour and strength, shadows, ambient light, a sky with clouds (`SailSimSky.shader`), reflections
and the fog of the water, terrain and every other material follow it. Buoy and landmark paint is
never changed, only lit. Rain is a mesh moved with sim time, so frames stay deterministic.

**Lights** (`Lamps.cs`, `LandmarkModels.Lamps.cs`, `SailSimLamp.shader`). When it is dark (a low sun, or a
higher one behind thick cloud, rain or fog) street lamps, windows and navigation lights are on; in
visibility under 1000 m by day only the navigation lights (KVR rule 20). They follow German practice:

| what | lights |
|---|---|
| sailing boats | three-colour lantern at the masthead (KVR 25): green and red over 112.5° each, white astern |
| motor boats | masthead, side and stern lights (KVR 23); the pilot boat white over red (KVR 29); the jet ski side lights and one white light astern |
| at anchor | white all round (KVR 30): committee boats, moored boats from 7 m; ships two, the after one lower, and lit decks |
| buoys | characters of SeeSchStrO Anlage I: laterals red or green (Fl, Fl(2), Oc(2), Iso, Q), cardinals white (Q or VQ: north without a pause, east 3, south 6 and a long flash, west 9), isolated danger white Fl(2), safe water white Iso, special and course marks yellow Fl. Spars, poles, mooring balls, fishing floats and a scenario's own `buoys` are unlit |
| lighthouses, beacons, breakwaters | white with a character of its own; as the paint says; fixed red or green by the side of the entrance |
| wind turbines | red "Feuer W, rot" on the nacelle, all in step, fixed red on the tower above 150 m; yellow at the platform |
| bridges | street lamps, and a lit yellow diamond (a board by day) over the opening to pass through |
| ashore and farms | door, pier and marina lamps, a floodlit church tower with a lit clock; the fish farm's barge (its corner buoys flash yellow) |
| windows | of houses, churches, lighthouses, boathouses, barges, ships and cabins: every window is lit or dark by its own draw from the landmark's seed, a house with few or many of them; a ship's bridge stays dark |

The rhythms run on sim time. Lamps are glows, not light sources: they do not light up what is round
them, but they show in the water and carry further through fog than the things they hang on. Ground
truth leaves them out.

**Water** (`SailSimWater.shader`, `WaterEffects.cs`). Every camera (protocol renders, split screen,
`VideoRecorder` included) gets a low resolution mirrored view drawn into the water just before it:
shores, islands, landmarks, buoys and boats are reflected, warped by the waves and the wind ripples,
strongest on calm water and not rendered above 1.2 m waves (`-sailsim-reflections off|low|medium|high`,
as the graphics level says without it; 0.3 to 0.5 ms a frame).
Foam: the shore band widens with the waves and
surf lines run in once they pass about 0.25 m; rings of wash at the waterline of buoys, rocks, piles
and pens (up to 32 within 350 m). The ripples follow the wind field the boats feel (patches, gust
fronts drifting downwind); glassy below about 2 m/s, whitecaps from about 6.5 m/s, streaks above 11.
Small waves come from a tiling texture of a wind sea (`WaterTextures.cs`); what a far pixel can no longer
show of them counts as roughness, which widens the sun's path and darkens the water towards the horizon.

**Boat waves** (`BoatWake.cs`, `SailSimWakeBake.shader`, `SailSimWakes.cginc`). A wake is computed, not drawn. A
hull pushes water aside at the bow and lets it close again at the stern, so it makes two sets of waves: each end
sends out rings of deep-water waves along the whole track, long ones faster than short ones, and their sum is the
wake, with the diverging and the transverse waves inside the 19.5 degree wedge, longer waves at higher
speed, bent wakes in turns, and waves that run on after the boat has stopped. The water surface itself moves
with them (the eight boats nearest the camera; ground truth too), and foams where they are steep enough to
break. They are part of the simulation: the wakes of other boats lift and tilt buoys, moored boats, motorboats
and sailboats, on the simulation clock and so deterministic. A boat does not feel its own.
`BoatWake.affectsFloating = false` keeps them out of the physics.
Close to the stem, where real waves are too steep for that theory, a crest runs along both sides of the hull and
breaks into foam; its height and place follow a published fit to measured ship bow waves (`BoatWake.SetEnds`).

**Buildings on slopes** (`IslandManager.Pads.cs`). The ground under a building is levelled, partly cut into the
hill and partly filled. What height is left goes into the building: churches stand on a walled terrace with
steps, houses on steep plots get a stone cellar storey with a garage facing downhill and the front door uphill.

**Plants** (`TreeModels.cs`, `FoliageAtlas.cs`, `SailSimFoliage.shader`). Spruce, Scots pine, beech or oak, birch,
bushes and reeds are seeded prototype meshes with leaf cards from an atlas drawn in code. They sway with the
wind on sim time, and from about 200 m are one camera-facing card each. The ground receives the shadows of
trees, buildings and masts.

**Land** (`LandSpec`, `Assets/Scripts/Terrain/LandSpec.cs`): land everywhere, with the water carved
out of it by lake basins (island-like outlines), channels (a polyline with a half width per point:
rivers, finger lakes) and seas (the water short of a coastline given as offsets along it). The water
is their union, blended where two meet; islands stand in it, and an island touching the shore joins
it (headlands, groynes). The land is one more term of the island height function, so meshes,
colliders, `GetWaterDepth`, the land mask and `MapGenerator.Check` agree. It is built as 200 m tiles
round the course (2.2 km each way), with cells of 2.5 m near the water to 20 m far off (skirts hide
the steps between them), and colliders near the water only. A map without land (every open-water
map, and every hand-made one) is built exactly as before.

The map is laid for its own wind direction, which it sets unless the config file sets the
wind. **N** in game loads the next seed. Over the protocol, use scenario `generated` (see below).

Batch check: generates 50 seeds per setting (`-mapgen-setting lake` for one of them), checks that each is
deterministic and passes `MapGenerator.Check`, logs attempts, timing and contents, and draws charts of the
first few to `Logs/MapGen/` (also in the menu: **SailSim → Generate Test Maps**). It also checks the
hand-made maps and prints a hash of their terrain, which a change to the generator should leave as it was:

```sh
Unity -batchmode -quit -projectPath . -executeMethod SailSim.EditorTools.MapGenTest.Run \
  -mapgen-count 200 -mapgen-setting open -mapgen-area 1000 -mapgen-islands 1 -logFile mapgen.log
grep '^MAPGEN' mapgen.log
```

Videos: `VideoRecorder` lets the course autopilot sail a map and records a raw MP4: only the camera
image, with no HUD, rounding arrows or other overlays. Each frame advances the simulation by a fixed
time, so the video runs at exactly `-video-speed` times real time (default 4×). It needs graphics (no
`-nographics`) and ffmpeg (`brew install ffmpeg`):

```sh
Unity -batchmode -projectPath . -executeMethod SailSim.EditorTools.VideoRecorder.Run \
  -sailsim-map generated -sailsim-map-seed 3 -video-camera chase,bow,masthead -logFile video.log
# -video-camera: chase, onboard, bow, masthead (comma list) or all; -video-speed 4, -video-fps 30, -video-size 1280x720,
# -video-limit 600 (race-clock seconds), -video-keep-frames (keep the JPG frames)
```

It writes `Logs/Video/<map>-<camera>.mp4`: one video per camera, all of the same run. `chase` is the
game's camera. The others are mounted on the boat (`BoatCameras`) and heel and pitch with it.
`onboard` is at the helmsman's eye (the mainsail fills much of the view), `bow` at the stem head,
ahead of the forestay, and `masthead` at the top of the mast, looking forward and down (the bow
at the bottom of the image). The protocol's `render` offers all four, and `chart`.

**Ground truth** (`GroundTruth.cs`, `SailSimGT*.shader`), for any of these cameras, from the same pose
and frame as the image, unaffected by fog and rain. The protocol's `render` takes an optional `layers`
list (`rgb`, the default and the old reply, `segmentation`, `instance`, `depth`, `boxes`; `hello`
lists them as `render_layers`):

- `segmentation`: 8 bit PNG of class ids: 0 sky, 1 water, 2 land (trees, bushes and reeds too),
  3 own_boat, 4 other_boat, 5 mark, 6 landmark, 7 hazard, 8 other, 9 overlay; `classes` names them.
- `instance`: 16 bit PNG, 0 = none, one value per mark, landmark, boat and hazard.
- `depth`: 16 bit PNG, distance from the camera along the view ray in steps of `unit` (0.1 m), 0 = sky.
- `objects` (with `instance` or `boxes`): per object `instance, class, id` (the protocol's mark,
  landmark and boat ids), `kind, description, visible, pixels, bbox [x0, y0, x1, y1]` (inclusive
  pixels from the top left), `truncated, distance, anchor [u, v]` (projected even when hidden),
  `in_view, size_px` (projected size: under a pixel means too small rather than hidden) and `clarity`
  (how much the fog lets through, 1 clear, 0 lost in it). Marks, landmarks and boats are always listed.

About 17 ms more than `rgb` alone at 640 x 360 (mostly PNG encoding); `boxes` alone about 3 ms more.
`-video-gt` makes `VideoRecorder` write the layers of every frame next to the video
(`Logs/Video/<map>-<camera>-gt/NNNNNN_seg.png`, `_inst.png`, `_depth.png`, `NNNNNN.json` with the
camera pose and the objects, and `classes.json`).

`MapGenerator.Version` goes up whenever the same seed and parameters start giving a different map
(4: the map without a course, in a map area; 3: shoals; 2: buoys, landmarks, features).
Record it with the seed and parameters of every training episode.

## Islands (random map)

With `"map": "random"`, `IslandManager` (the `Islands` object) generates seeded islands with beaches and
shelving shallows around the start point. The boat's hull and keel collide with
them, so it runs aground at about 1.3 m depth. Change `settings` in the
inspector and call `Rebuild()`, or add an optional block to the config file
(an `islands` block without a `map` key also selects the random map):

```json
"islands": { "enabled": true, "seed": 1, "count": 7, "areaRadius": 700,
             "minRadius": 40, "maxRadius": 140, "maxHeight": 35,
             "clearRadius": 130, "seabedDepth": 25 }
```

`IslandManager.Instance.GetTerrainHeight / GetWaterDepth` give the ground height
and depth anywhere; `BoatObservation.waterDepth` reports it at the boat.

## Driving the boat from code

`GameBootstrap.Instance.Env` is a `SailboatEnv`:

```csharp
env.SetAgentControl(true);             // take over from the keyboard
var obs = env.ResetEpisode(windSeed: 3);
env.SetAction(rudder: 0.2f, sheet: 0.4f);
obs = env.GetObservation();            // heading, speed, heel, apparent wind, ...
Texture2D frame = env.CaptureFrame(224, 224);
```

For a policy in another process (Python, ROS) use the simulator protocol server below.

## Simulator protocol server

The game can serve the simulator protocol of `sailboat-simulator`
(`docs/sim_protocol.md`, v0.2): a client connects over a WebSocket, loads a scenario and sails
one or more boats, in lockstep (time advances only inside `step`, deterministic) or in real time.
It is off unless the command line asks for it, so the game is unchanged without the flag.

```sh
# headless (no graphics, no cameras), from the editor:
/Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents/MacOS/Unity -batchmode -nographics \
  -projectPath . -executeMethod SailSim.Protocol.EditorTools.ProtocolServerRunner.Run \
  -sailsim-server 8765 -logFile server.log
grep SAILSIM server.log        # "SAILSIM protocol server listening on ws://127.0.0.1:8765 ..."

# with cameras (render): the same without -nographics; a built player: Player -sailsim-server
```

On Linux servers and SLURM clusters, the Linux build serves it without the editor or a Unity
license, headless with cameras (software rendering): see [docs/LINUX.md](docs/LINUX.md). The
workflow `.github/workflows/linux.yml` builds it and smoke-tests it on every push.

| Flag | Meaning |
| --- | --- |
| `-sailsim-server` | serve on `ws://127.0.0.1:8765` |
| `-sailsim-server 9000` | another port |
| `-sailsim-server 0.0.0.0:9000` | listen on every interface (another machine can connect; there is no authentication) |

One client at a time: while a session lasts, another connection gets `error` `unsupported` and is
closed. A client must name the protocol version in `hello` (0.2).

In the editor: **SailSim → Play with protocol server** (only for that play session). The batch
runner keeps the editor serving until it is killed. Batchmode cannot open a project the editor
has open; run it on a copy of the project then.

What it serves:

- **Scenarios** by name: `harbour` (Harbour Run, arcade boat, default look), `sprint` (Island Sprint, arcade boat) and `archipelago` (realistic boat),
  their courses and start slots, and `generated`: a map from `MapGenerator` (see "Generated
  maps"). By default it uses the `load`'s seed, so a new `load` with another seed gives another map,
  and a `reset` changes only the weather. `options.generator` sets `seed` (a fixed map for any
  weather seed), `setting` (`open`, `lake`, `river`, `coast` or `any`), `area_size` (m), `islands`,
  `landmarks`, `shoals`, `nav_marks` and `current` (the river's current, 0-2 times the drawn one). Such a map has no
  course: `loaded.course` is null, boats start in open water, and `loaded.area` (`{east, north, size}`: the
  south-west corner and the side) is the square `loaded.land` covers.
  `options.appearance` sets the look (see "Appearance"); `loaded.appearance` then says what was drawn
  (`seed`, `weather`, `time_of_day`, `sun_elevation`, `sun_azimuth`, `cloud_cover`, `visibility`,
  `haze`, `rain`, `water_color`, `water_rgb`, `turbidity`, `exposure`). `loaded.buoys` entries add
  `id` (the mark's), `kind` (`port_hand`, `starboard_hand`, `cardinal_north` ... `cardinal_west`, `isolated_danger`,
  `safe_water`, `special`, `mooring`, `fishing_float`, `channel_pole`, `racing_mark`, the course kinds;
  `buoy` for a scenario's), `shape`, `colors` (top to bottom), `stripes`, `topmark`, `number`, `flag`,
  `height`, `region` (lateral marks) and `description` ("red can number 4"); `color` is the first
  paint colour (`[r, g, b]` when it is none of the spec's names). `loaded.instruction.marks` describes each course mark the same way. `loaded.landmarks`
  lists `{id, kind, description, east, north, heading, radius, height, footprint}` (footprint: the
  polygons of its solid parts in the water). Inline scenario buoys take optional `shape`, `topmark`,
  `number`, `colors` (1-4 of red, green, yellow, orange, pink, white, black, blue, grey, brown) and
  `stripes`. Each
  boat's state also carries `current` (`{east, north}`, m/s: the surface current at the boat, of a river or a
  whirlpool; a field the spec's clients ignore until they know it). The wind
  is the map's own unless `options.wind_speed` or `wind_direction` says otherwise. `loaded` returns its course, buoys, hazards and land mask as for
  the other maps. Inline scenarios (the scenario YAML as JSON, named by `load.name`,
  else `"inline"`) on one of those maps (`"map": "generated"`: the generated map for
  `options.generator`; `sim_protocol.tasks` puts its
  task buoys there), with their own course, start, wind and buoys; the course maps to a `RaceMapDefinition` as in
  `scenarios/README.md` (`rounding_radius` → `RaceManager.roundingRadius`, the start line's
  starboard end is drawn as the committee boat, which is visual only). `loaded.course.marks` holds
  the marks the sequence uses; a mark no element uses is not placed. The catalog's KML maps answer
  `unknown_map` until shared maps (roadmap step 7).
- **Buoys**: `loaded.buoys` lists every mark that is not a course mark, with its colour and
  collision radius: Archipelago's channel buoys and danger mark (0.8 m), and an inline scenario's
  `buoys`, which are spawned as floating marks (green: a cone, any other colour: a can in that
  colour). They are solid, the built-in bot steers round them, and touching one is a `collision`
  with `other: "buoy"`, not a mark touch.
- **Hazards**: `loaded.hazards` lists the static hazards of the world as built: rocks
  (`"rock"`, radius 1.25 × the spire's radius, its widest at the waterline) and barrels
  (`"barrel"`, at their anchors, radius: the collider plus the drift circle). Island Sprint has 7
  rocks and 27 barrels; Archipelago none. Whales, motorboats and whirlpools move and are not
  listed. Empty with `hazards: false`; with `randomise_hazards` it is the layout of the `load`'s
  seed.
- **Policy keys**: an inline scenario's `sensors`, `chart` and `instruction` (what a policy may
  know, `sim_protocol.sensors`) are accepted and ignored: the session always reports everything.
- **Options**: `physics` (`arcade` | `realistic`), `hazards` (false removes barrels, power-ups,
  rock spires, motorboats, whales and whirlpools; gusts and calms stay), `wave_height`, `wind_speed` (m/s) and
  `wind_direction` (degrees, from; both for named scenarios only), `boat_collisions`, `randomise_hazards`, `generator` (scenario `generated` only). A session
  ignores `SailSimConfig.json`.
- **Seeds**: `wind.seed = seed`, `waves.seed = seed + 1` at every `reset`; hazard layouts keep the
  map's seeds unless `randomise_hazards` (then a `reset` with a new seed rebuilds the world).
- **Poses**: `reset` takes optional `boats: {id: {east, north, heading}}` and puts those boats
  there instead of on their starts (`Sailboat.ResetState`: at rest, neutral controls). Sampling
  many states of one world this way costs milliseconds each; a `load` rebuilds the scene.
- **Boats**: up to 8; controller `external` (protocol actions), `builtin` (the `CourseAutopilot`
  at Normal level; it follows the course's via points while the wind is within 45° of the
  scenario's wind) or `human` (keyboard, real time only; two at most, WASD and arrows in split
  screen). Rudder commands saturate at 35°, the boom limit at 5–85° (reported in `loaded`).
- **`aground`**: the hull or keel collider touches the island terrain (land, or the seabed shelving
  up to an island). The open sea floor (20–25 m) is far below any keel. Touching anything else is
  a `collision`, named in the event's `other`: a boat id, `mark` (a course mark), `buoy`, `barrel`,
  `motorboat`, `whale` (also when a whale throws the boat), `rock` or `object`.
- **Cameras** (not with `-nographics`): `onboard` (cockpit, over the bow, heels with the boat),
  `bow` (stem head), `masthead` (top of the mast, looking forward and down), `chase` (14 m behind, 5 m up) and `chart` (straight down, north up, 150 m north–south).

**Physics profiles.** `arcade` is `BoatTuning.Arcade` (Island Sprint's boat). `realistic` is only a
named placeholder for now: it is `BoatTuning.Realistic`, the game's default keelboat tuning,
**not yet calibrated** against the real boat or MuJoCo. Calibrating it (speed polar, turn rate,
heel) is a separate step (roadmap step 4).

**How lockstep works.** Between requests the world is frozen (`Time.timeScale = 0`). A `step`
runs whole physics ticks (0.02 s): each frame advances game time by exactly k ticks
(`Time.captureDeltaTime`, k ≤ 50 and never more than the ticks still to go), so Unity runs its
normal FixedUpdate loop (EnvironmentManager, boats, hazards, RaceManager, physics, in their
usual order) exactly the requested number of times. Rigidbody interpolation is off in lockstep, because
interpolated transforms depend on frame timing. A `reset` puts every boat, hazard and the clock
back without rebuilding the scene, and gives the same episode as a fresh `load`. Real time
runs at `realtime_factor` × wall clock from the `reset` reply on.

**Smoke test** (needs `pydantic` and `websockets`; validates every message against the spec's
models):

```sh
PYTHONPATH=../sailboat-simulator/src/sim_protocol python Tools/protocol_smoke.py
PYTHONPATH=../sailboat-simulator/src/sim_protocol python Tools/protocol_smoke.py --only determinism --det-steps 1500
```

Code: `Assets/Scripts/Protocol/` (WebSocket server, session, scenarios, probes, cameras).

## Headless check

```sh
/Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -projectPath . -executeMethod SailSim.EditorTools.SmokeTest.Run -logFile smoke.log
grep '^SMOKE' smoke.log
```

A scripted autopilot sails a reach, both tacks, a run and into irons; telemetry
goes to the log and camera frames to `Logs/Smoke/`.

See `docs/ARCHITECTURE.md` for module boundaries and conventions.
