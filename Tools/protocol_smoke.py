#!/usr/bin/env python3
"""Smoke test of the Unity simulator protocol server (docs/sim_protocol.md in sailboat-simulator).

Every message sent is checked with sim_protocol.parse_client (except the deliberately wrong ones)
and every message received with sim_protocol.parse_sim, so the test also checks the server against
the spec's pydantic models.

Start the server first (see README.md, "Simulator protocol server"), then:

    PYTHONPATH=../sailboat-simulator/src/sim_protocol python Tools/protocol_smoke.py
    python Tools/protocol_smoke.py --only determinism --url ws://127.0.0.1:8765

Needs pydantic 2 and websockets (pip install pydantic websockets). Exit status 0 when every
check passed.
"""

import argparse
import base64
import json
import math
import sys
import time
import traceback

try:
    from websockets.sync.client import connect
except ImportError:
    sys.exit("needs the websockets package (pip install websockets)")
try:
    import sim_protocol as sp
except ImportError:
    sys.exit("needs sailboat-simulator's sim_protocol on PYTHONPATH "
             "(PYTHONPATH=../sailboat-simulator/src/sim_protocol)")

URL = "ws://127.0.0.1:8765"
RESULTS = []


class ProtocolFailure(AssertionError):
    pass


def check(cond, what):
    if not cond:
        raise ProtocolFailure(what)


def covers(got, want):
    """Whether got holds everything in want. The protocol lets a server add fields to an object, so extra
    keys are fine at any depth; lists must match in length and order, other values exactly."""
    if isinstance(want, dict):
        return isinstance(got, dict) and all(k in got and covers(got[k], v) for k, v in want.items())
    if isinstance(want, list):
        return isinstance(got, list) and len(got) == len(want) and all(map(covers, got, want))
    return got == want


class Client:
    """One session. request() sends a request and returns its reply; real-time pushes are kept."""

    def __init__(self, url, name="protocol-smoke/0.1"):
        self._conn = connect(url, max_size=64 * 1024 * 1024, open_timeout=10)
        self.ws = self._conn.__enter__()
        self.name = name
        self.next_id = 1
        self.pushed = []          # messages without re (real time: observe, event)
        self.closed = False

    def close(self):
        try:
            self._conn.__exit__(None, None, None)
        except Exception:
            pass

    def send(self, msg, validate=True):
        msg = dict(msg)
        msg.setdefault("id", self.next_id)
        self.next_id = max(self.next_id, msg["id"]) + 1
        if validate:
            sp.parse_client(msg)      # what we send must be a valid request
        self.ws.send(json.dumps(msg))
        return msg["id"]

    def recv(self, timeout=120.0):
        raw = self.ws.recv(timeout=timeout)
        data = json.loads(raw)
        model = sp.parse_sim(data)    # every reply and push must match the spec's models
        return data, model, raw

    def request(self, msg, validate=True, timeout=600.0):
        rid = self.send(msg, validate)
        deadline = time.time() + timeout
        while True:
            data, model, raw = self.recv(max(0.1, deadline - time.time()))
            if data.get("re") == rid:
                return data, model, raw
            check("re" not in data or data["re"] is None,
                  f"reply to another request: {raw[:200]}")
            self.pushed.append(data)

    def ok(self, msg, expect, **kw):
        data, model, raw = self.request(msg, **kw)
        check(data["type"] == expect, f"{msg['type']}: expected {expect}, got {raw[:400]}")
        return data

    def error(self, msg, code, validate=False):
        data, _, raw = self.request(msg, validate=validate)
        check(data["type"] == "error" and data["code"] == code,
              f"{msg.get('type')}: expected error {code}, got {raw[:300]}")
        return data

    def hello(self, mode="lockstep", **kw):
        return self.ok({"type": "hello", "protocol": sp.PROTOCOL_VERSION, "client": self.name,
                        "mode": mode, **kw}, "hello")


# ── a scripted controller for Island Sprint ──────────────────────────────────

# Target points for the Sprint course (wind from the north): the start line eastwards, round Mark 1
# to starboard (north of it, then east), Mark 2 to port (west side), Mark 3 to starboard (north,
# then east), between the Needle rocks to the finish line, crossed south-westwards.
SPRINT_ROUTE = [(10, 0), (140, 48), (166, 38), (35, -106), (36, -134), (180, -190), (205, -212),
                (150, -250), (108, -268), (48, -320), (28, -345)]


def bearing(dx, dn):
    return math.degrees(math.atan2(dx, dn)) % 360.0


def wrap180(a):
    return (a + 180.0) % 360.0 - 180.0


class RouteSailor:
    """Steers for the next target point (P on heading), trims the sail to the apparent wind."""

    def __init__(self, route, reach=13.0):
        self.route = list(route)
        self.i = 0
        self.reach = reach

    def act(self, boat, race_clock):
        e, n = boat["east"], boat["north"]
        race = boat.get("race") or {}
        if race.get("ocs"):
            target = (-15.0, 0.0)                     # back behind the start line
        else:
            while self.i < len(self.route) - 1 and math.hypot(self.route[self.i][0] - e,
                                                              self.route[self.i][1] - n) < self.reach:
                self.i += 1
            target = self.route[self.i]
        want = bearing(target[0] - e, target[1] - n)
        err = wrap180(want - boat["heading"])
        rudder = max(-35.0, min(35.0, 1.2 * err))
        awa = abs(boat["apparent_wind"]["angle"])
        sail = max(10.0, min(85.0, 0.55 * awa))
        if race_clock is not None and race_clock < -6.0 and not race.get("next"):
            sail = 90.0                               # luff on the line until shortly before the gun
        return {"rudder": round(rudder, 3), "sail": round(sail, 3)}


# ── tests ────────────────────────────────────────────────────────────────────

def test_handshake_and_solo(url, args):
    """Lockstep handshake, load Island Sprint, reset, sail it with the scripted controller."""
    c = Client(url)
    try:
        h = c.hello()
        check(h["tick"] == 0.02, f"tick {h['tick']}")
        check(set(h["options"]) >= {"physics", "hazards", "wave_height", "boat_collisions", "randomise_hazards"},
              f"options {h['options']}")
        print(f"  hello: {h['simulator']} {h['simulator_version']}, cameras {h['cameras']}, max_boats {h['max_boats']}")
        loaded = c.ok({"type": "load", "scenario": "sprint", "seed": 3, "boats": [{"id": "blue"}],
                       "options": {"hazards": False}}, "loaded")
        lim = loaded["boats"][0]["limits"]
        check(lim == {"rudder_max": 35, "boom_range": [5, 85], "rudder_rate": 70, "sheet_rate": 60}, f"limits {lim}")
        check(loaded["start_time"] == 10 and loaded["map"] == "sprint" and loaded["boats"][0]["profile"] == "arcade",
              f"loaded {loaded}")
        check(len(loaded["course"]["sequence"]) == 5, "course has 5 elements")
        obs = c.ok({"type": "reset"}, "observe")
        b = obs["boats"]["blue"]
        check(obs["time"] == 0 and obs["race_clock"] == -10, f"reset time {obs['time']} clock {obs['race_clock']}")
        check(abs(b["east"] + 45) < 0.01 and abs(b["north"]) < 0.01 and abs(b["heading"] - 90) < 0.01,
              f"start pose {b['east']}, {b['north']}, {b['heading']}")
        check(b["rudder"] == 0 and b["sail"] == 45, f"after reset rudder {b['rudder']} sail {b['sail']}")
        sailor = RouteSailor(SPRINT_ROUTE)
        events = []
        t0 = time.time()
        steps = 0
        while obs["time"] < args.timeout:
            a = sailor.act(obs["boats"]["blue"], obs["race_clock"])
            obs = c.ok({"type": "step", "seconds": 0.2, "boats": {"blue": a}}, "observe")
            steps += 1
            events += obs["events"]
            if obs["boats"]["blue"]["race"]["finished"]:
                break
        wall = time.time() - t0
        race = obs["boats"]["blue"]["race"]
        kinds = [(e["kind"], e.get("element")) for e in events if e["boat"] in ("blue", None)]
        print(f"  {steps} steps, sim {obs['time']:.1f} s in {wall:.1f} s wall ({obs['time'] / max(wall, 1e-6):.0f}x real time)")
        print(f"  events: {kinds}")
        print(f"  passed: {race['passed']}, aground events: {sum(1 for e in events if e['kind'] == 'aground')}")
        check(("gun", None) in kinds, "a gun event")
        check(race["finished"], f"finished within {args.timeout} s (next element {race['next']})")
        check([k for k, _ in kinds if k in ("started", "rounded", "finished")] ==
              ["started", "rounded", "rounded", "rounded", "finished"], "start, three roundings, finish in order")
        return f"finished in {race['passed'][-1]:.1f} s race time"
    finally:
        c.close()


def run_episode(c, n_steps, render_every=0):
    """Two external boats on Sprint with every hazard; returns the observations as raw JSON (re removed)."""
    sailors = {"blue": RouteSailor(SPRINT_ROUTE), "red": RouteSailor(SPRINT_ROUTE)}
    obs = c.ok({"type": "reset", "seed": 11}, "observe")
    out = [strip_re(obs)]
    for i in range(n_steps):
        acts = {k: s.act(obs["boats"][k], obs["race_clock"]) for k, s in sailors.items()}
        obs = c.ok({"type": "step", "seconds": 0.1, "boats": acts}, "observe")
        out.append(strip_re(obs))
        if render_every and i % render_every == 0:
            c.ok({"type": "render", "boat": "red", "camera": "chase", "width": 64, "height": 48}, "render")
    return out


def strip_re(obs):
    o = dict(obs)
    o.pop("re", None)
    return json.dumps(o, sort_keys=True)


def load_two(c, seed=11):
    return c.ok({"type": "load", "scenario": "sprint", "seed": seed,
                 "boats": [{"id": "blue"}, {"id": "red"}]}, "loaded")


def first_difference(a, b):
    for i, (x, y) in enumerate(zip(a, b)):
        if x != y:
            return i, x[:300], y[:300]
    return None


def test_determinism(url, args):
    """Same build, scenario, seed and requests: the same observations, bit for bit."""
    n = args.det_steps
    c = Client(url)
    try:
        c.hello()
        load_two(c)
        run_a = run_episode(c, n)
        run_b_reset = run_episode(c, n)               # reset in the same world
    finally:
        c.close()
    c = Client(url)
    try:
        h = c.hello()
        load_two(c)                                   # a fresh world
        run_c = run_episode(c, n, render_every=7 if h["cameras"] else 0)
    finally:
        c.close()
    d = first_difference(run_a, run_c)
    check(d is None, f"fresh load differs at step {d}")
    d = first_difference(run_a, run_b_reset)
    check(d is None, f"reset in the same world differs at step {d}")
    final = json.loads(run_a[-1])
    events = sum(len(json.loads(o)["events"]) for o in run_a)
    return (f"{n} steps x 2 boats, identical across a fresh load and a reset"
            f"{' (with renders in between)' if h['cameras'] else ''}; t={final['time']}, {events} events")


def test_errors(url, args):
    """The error codes: wrong mode, unknown boat, out-of-range rudder, and more."""
    seen = []
    # version mismatch closes the connection
    c = Client(url)
    try:
        c.error({"type": "hello", "protocol": "1.0", "client": "future-bot/2.0", "mode": "lockstep"}, "version_mismatch")
        seen.append("version_mismatch")
        try:
            c.ws.recv(timeout=5)
            raise ProtocolFailure("connection still open after version_mismatch")
        except ProtocolFailure:
            raise
        except Exception:
            pass
    finally:
        c.close()

    c = Client(url)
    try:
        c.error({"type": "load", "scenario": "sprint"}, "not_ready", validate=True); seen.append("not_ready (before hello)")
        c.error({"type": "fly"}, "unknown_type"); seen.append("unknown_type")
        c.hello()
        c.error({"type": "hello", "protocol": sp.PROTOCOL_VERSION, "client": "again", "mode": "lockstep"}, "bad_request"); seen.append("bad_request (second hello)")
        c.error({"type": "step", "seconds": 0.1}, "not_ready", validate=True); seen.append("not_ready (step before load)")
        c.error({"type": "load", "scenario": "nowhere"}, "unknown_scenario", validate=True); seen.append("unknown_scenario")
        c.error({"type": "load", "scenario": {"map": "landgraben", "boat": {"east": -2, "north": -52},
                                              "wind": {"direction": 180, "speed": 4}, "waypoints": [[50, -50]]}},
                "unknown_map", validate=True); seen.append("unknown_map (KML map)")
        bad_course = {"map": "sprint", "boat": [-45, 0], "wind": {"direction": 0, "speed": 8}, "waypoints": [[10, 0]],
                      "course": {"marks": {"a": [0, -25], "b": [0, 25], "m": [100, 0]},
                                 "sequence": [{"round": "m", "side": "port"}, {"finish": ["a", "b"]}]}}
        c.error({"type": "load", "scenario": bad_course}, "invalid_scenario", validate=True); seen.append("invalid_scenario")
        c.error({"type": "load", "scenario": "sprint", "options": {"turbo": True}}, "unsupported", validate=True); seen.append("unsupported (option)")
        c.error({"type": "load", "scenario": "sprint", "boats": [{"id": "p", "controller": "human"}]}, "bad_request",
                validate=True); seen.append("bad_request (human in lockstep)")
        c.ok({"type": "load", "scenario": "sprint", "boats": [{"id": "blue"}, {"id": "red", "controller": "builtin"}]}, "loaded")
        c.error({"type": "act", "boats": {"blue": {"rudder": 5}}}, "not_ready", validate=True); seen.append("not_ready (act before reset)")
        before = c.ok({"type": "reset"}, "observe")
        c.error({"type": "act", "boats": {"green": {"rudder": 5}}}, "unknown_boat", validate=True); seen.append("unknown_boat")
        c.error({"type": "act", "boats": {"blue": {"rudder": 50}}}, "bad_request"); seen.append("bad_request (rudder 50)")
        c.error({"type": "act", "boats": {"blue": {"sail": -1}}}, "bad_request"); seen.append("bad_request (sail -1)")
        c.error({"type": "act", "boats": {"red": {"rudder": 5}}}, "bad_request", validate=True); seen.append("bad_request (act on builtin)")
        c.error({"type": "step", "seconds": 0}, "bad_request"); seen.append("bad_request (seconds 0)")
        c.error({"type": "render", "boat": "nobody", "camera": "chase"}, "unknown_boat" if HAS_CAMERAS[0] else "unsupported",
                validate=True); seen.append("render: unknown_boat / unsupported when headless")
        # an error has no effect: rudder stayed 0, the clock did not move
        after = c.ok({"type": "observe"}, "observe")
        check(after["time"] == before["time"] and after["boats"]["blue"]["rudder"] == 0, "refused requests changed nothing")
        # the boat saturates at its own limit, reports the actual angle
        c.ok({"type": "act", "boats": {"blue": {"rudder": 45, "sail": 0}}}, "ok")
        o = c.ok({"type": "step", "seconds": 1.0}, "observe")
        b = o["boats"]["blue"]
        check(abs(b["rudder"] - 35) < 1e-3 and abs(b["sail"] - 5) < 1e-3, f"saturated at 35 / 5, got {b['rudder']} / {b['sail']}")
        check(abs(o["time"] - 1.0) < 1e-9, f"1 s = 50 ticks, time {o['time']}")
        o = c.ok({"type": "step", "seconds": 0.001}, "observe")
        check(abs(o["time"] - 1.02) < 1e-9, f"a step is at least one tick, time {o['time']}")
        seen.append("saturation at the boat's limits")
    finally:
        c.close()

    c = Client(url)
    try:
        c.hello("realtime")
        c.ok({"type": "load", "scenario": "sprint"}, "loaded")
        c.ok({"type": "reset"}, "observe")
        d = c.error({"type": "step", "seconds": 0.1}, "wrong_mode", validate=True)
        seen.append("wrong_mode (step in real time)")
        check("lockstep" in d["message"], d["message"])
    finally:
        c.close()
    return ", ".join(seen)


HAS_CAMERAS = [False]


def test_race(url, args):
    """One builtin boat (Unity's CourseAutopilot) against one external boat (the scripted controller)."""
    c = Client(url)
    try:
        c.hello()
        loaded = c.ok({"type": "load", "scenario": "sprint", "seed": 5,
                       "boats": [{"id": "blue"}, {"id": "red", "controller": "builtin"}],
                       "options": {"hazards": False}}, "loaded")
        check([b["controller"] for b in loaded["boats"]] == ["external", "builtin"], "controllers")
        obs = c.ok({"type": "reset"}, "observe")
        check(abs(obs["boats"]["red"]["north"] + 14) < 0.01, "red on the second start slot")
        sailor = RouteSailor(SPRINT_ROUTE)
        events = []
        while obs["time"] < args.timeout:
            a = sailor.act(obs["boats"]["blue"], obs["race_clock"])
            obs = c.ok({"type": "step", "seconds": 0.2, "boats": {"blue": a}}, "observe")
            events += obs["events"]
            if all(b["race"]["finished"] for b in obs["boats"].values()):
                break
        res = {k: b["race"] for k, b in obs["boats"].items()}
        for k, r in res.items():
            print(f"  {k}: finished={r['finished']} passed={r['passed']} touches={r['mark_touches']}")
        coll = [e for e in events if e["kind"] == "collision"]
        print(f"  collisions: {[(e['time'], e['boat'], e['other']) for e in coll][:10]}")
        check(res["red"]["finished"], "the builtin bot finished")
        check(res["blue"]["finished"], "the external boat finished")
        order = sorted(res, key=lambda k: res[k]["passed"][-1])
        return " ahead of ".join(f"{k} ({res[k]['passed'][-1]:.1f} s)" for k in order)
    finally:
        c.close()


def test_inline(url, args):
    """An inline scenario on a Unity map, with its own course; the builtin bot follows its via points."""
    scenario = {
        "description": "Island Sprint's start and Mark 1, then back to a finish west of the start.",
        "map": "sprint",
        "boat": {"east": -45, "north": 0},
        "wind": {"direction": 0, "speed": 8},
        "waypoints": [[145, 45], [-10, 40]],
        "course": {
            "rounding_radius": 60,
            "marks": {"pin": [0, 25], "committee": [0, -25], "top": [145, 32],
                      "fin_a": [-20, 60], "fin_b": [-20, 20]},
            "sequence": [{"start": ["pin", "committee"], "time": 5},
                         {"round": "top", "side": "port", "via": [[150, 10]]},
                         {"finish": ["fin_a", "fin_b"]}],
        },
    }
    c = Client(url)
    try:
        c.hello()
        loaded = c.ok({"type": "load", "scenario": scenario,
                       "boats": [{"id": "bot", "controller": "builtin"},
                                 {"id": "ext", "start": {"east": -45, "north": -14, "heading": 90}}],
                       "options": {"hazards": False, "wave_height": 0.2, "physics": "realistic"}}, "loaded")
        check(loaded["course"] == scenario["course"], "loaded echoes the scenario's course")
        check(loaded["scenario"] == "inline" and loaded["buoys"] == [], f"no name: 'inline', no buoys ({loaded['scenario']})")
        check(loaded.get("instruction") is None, "an inline scenario gets no simulator instruction")
        check(loaded["start_time"] == 5 and loaded["boats"][0]["profile"] == "realistic", f"loaded {loaded['start_time']}")
        obs = c.ok({"type": "reset"}, "observe")
        b = obs["boats"]["bot"]
        check(abs(b["east"] + 45) < 0.01 and abs(b["heading"] - 90) < 0.01, f"default start towards the line, {b['heading']}")
        while obs["time"] < 400 and not obs["boats"]["bot"]["race"]["finished"]:
            obs = c.ok({"type": "step", "seconds": 1.0, "boats": {"ext": {"rudder": 0, "sail": 90}}}, "observe")
        r = obs["boats"]["bot"]["race"]
        check(r["finished"], f"the bot finished the inline course (next {r['next']}, passed {r['passed']})")
        return f"bot finished the inline course at {r['passed'][-1]:.1f} s (realistic boat)"
    finally:
        c.close()


def test_realtime(url, args):
    """Real time: wall clock x realtime_factor, observe_hz pushes, event messages."""
    c = Client(url)
    try:
        c.hello("realtime", realtime_factor=5, observe_hz=5)
        c.ok({"type": "load", "scenario": "sprint", "boats": [{"id": "blue"}, {"id": "red", "controller": "builtin"}],
              "options": {"hazards": False}}, "loaded")
        c.ok({"type": "reset"}, "observe")
        t0 = time.time()
        c.ok({"type": "act", "boats": {"blue": {"rudder": 0, "sail": 60}}}, "ok")
        while time.time() - t0 < 4.0:
            try:
                data, _, _ = c.recv(timeout=0.5)
                c.pushed.append(data)
            except TimeoutError:
                pass
        wall = time.time() - t0
        o = c.ok({"type": "observe"}, "observe")
        pushes = [m for m in c.pushed if m["type"] == "observe"]
        events = [m for m in c.pushed if m["type"] == "event"]
        check(all(not m["events"] for m in pushes + [o]), "observe.events is empty in real time")
        rate = o["time"] / wall
        print(f"  {len(pushes)} pushes in {wall:.1f} s, sim {o['time']:.1f} s ({rate:.1f}x), events {[(e['kind'], e['boat']) for e in events]}")
        check(3 <= rate <= 6, f"runs at about 5x wall clock, got {rate:.1f}x")
        check(len(pushes) >= 12, f"about 5 pushes a second, got {len(pushes)} in {wall:.1f} s")
        check(any(e["kind"] == "gun" for e in events), "a gun event message")
        return f"{rate:.1f}x real time, {len(pushes)} pushes, {len(events)} event messages"
    finally:
        c.close()


def test_render(url, args):
    """Camera images, when the simulator has graphics: valid JPEG / PNG, and no change to the state."""
    c = Client(url)
    try:
        h = c.hello()
        if not h["cameras"]:
            c.ok({"type": "load", "scenario": "sprint"}, "loaded")
            c.ok({"type": "reset"}, "observe")
            c.error({"type": "render", "boat": "boat", "camera": "chase"}, "unsupported", validate=True)
            return "headless: cameras [] and render answers unsupported"
        c.ok({"type": "load", "scenario": "sprint", "boats": [{"id": "blue"}]}, "loaded")
        c.ok({"type": "reset"}, "observe")
        c.ok({"type": "step", "seconds": 12, "boats": {"blue": {"rudder": -3, "sail": 50}}}, "observe")
        before = strip_re(c.ok({"type": "observe"}, "observe"))
        sizes = []
        for cam in ("onboard", "chase", "chart"):
            for fmt in ("jpeg", "png"):
                r = c.ok({"type": "render", "boat": "blue", "camera": cam, "width": 320, "height": 240, "format": fmt}, "render")
                img = base64.b64decode(r["data"])
                magic = b"\xff\xd8" if fmt == "jpeg" else b"\x89PNG"
                check(img.startswith(magic), f"{cam} {fmt} is a {fmt} file")
                sizes.append(len(img))
                if args.save_images and fmt == "jpeg":
                    with open(f"{args.save_images}/{cam}.jpg", "wb") as f:
                        f.write(img)
        after = strip_re(c.ok({"type": "observe"}, "observe"))
        check(before == after, "rendering changed the observation")
        return f"6 images ({min(sizes)}-{max(sizes)} bytes), state unchanged"
    finally:
        c.close()


def test_aground(url, args):
    """Sailing onto an island: aground (hull or keel on the island's terrain), depth, then afloat after a reset."""
    c = Client(url)
    try:
        c.hello()
        # Northpoint (45, -50) lies 40 m downwind of this start; run straight at it
        c.ok({"type": "load", "scenario": "sprint", "boats": [{"id": "blue", "start": {"east": 45, "north": -10, "heading": 180}}],
              "options": {"hazards": False}}, "loaded")
        obs = c.ok({"type": "reset"}, "observe")
        d0 = obs["boats"]["blue"]["depth"]
        events = []
        while obs["time"] < 60 and not obs["boats"]["blue"]["aground"]:
            obs = c.ok({"type": "step", "seconds": 0.5, "boats": {"blue": {"rudder": 0, "sail": 85}}}, "observe")
            events += obs["events"]
        b = obs["boats"]["blue"]
        check(b["aground"], f"aground within 60 s (at {b['east']:.1f}, {b['north']:.1f}, depth {b['depth']:.2f})")
        check(any(e["kind"] == "aground" and e["boat"] == "blue" for e in events), "an aground event")
        check(not b["collision"], "running aground is not a collision")
        print(f"  start depth {d0:.1f} m; aground at t={obs['time']} ({b['east']:.1f}, {b['north']:.1f}), depth {b['depth']:.2f} m, speed {b['speed']:.2f}")
        obs = c.ok({"type": "reset"}, "observe")
        obs = c.ok({"type": "step", "seconds": 0.5}, "observe")
        check(not obs["boats"]["blue"]["aground"], "afloat again after a reset")
        return f"aground at depth {b['depth']:.2f} m, afloat after the reset"
    finally:
        c.close()


def test_seeds(url, args):
    """Seeds drive the weather; randomise_hazards rebuilds the hazard layout when reset brings a new seed."""
    c = Client(url)
    try:
        c.hello()
        c.ok({"type": "load", "scenario": "sprint", "seed": 1, "options": {"randomise_hazards": True}}, "loaded")
        runs = {}
        for seed in (1, 2, 1):
            obs = c.ok({"type": "reset", "seed": seed}, "observe")
            check(obs["time"] == 0, "reset answers at time 0")
            obs = c.ok({"type": "step", "seconds": 20, "boats": {"boat": {"rudder": 0, "sail": 50}}}, "observe")
            runs.setdefault(seed, []).append(strip_re(obs))
        check(runs[1][0] == runs[1][1], "seed 1 twice (with a rebuild for seed 2 in between) gives the same run")
        check(runs[1][0] != runs[2][0], "seed 2 gives other weather")
        return "same seed same run, other seed other run, hazard rebuild on a new seed"
    finally:
        c.close()


def test_archipelago_and_human(url, args):
    """Archipelago by name (realistic boat, three start slots); a human boat in real time."""
    c = Client(url)
    try:
        c.hello()
        c.error({"type": "load", "scenario": "archipelago", "boats": [{"id": f"b{i}"} for i in range(4)]},
                "bad_request", validate=True)      # three start slots: the fourth boat needs a start
        loaded = c.ok({"type": "load", "scenario": "archipelago", "boats": [{"id": f"b{i}"} for i in range(3)]}, "loaded")
        check(loaded["boats"][0]["profile"] == "realistic" and loaded["start_time"] == 60, f"archipelago {loaded['start_time']}")
        obs = c.ok({"type": "reset"}, "observe")
        pos = sorted((round(b["east"]), round(b["north"])) for b in obs["boats"].values())
        check(pos == [(-45, -110), (0, -110), (45, -110)], f"start slots {pos}")
        obs = c.ok({"type": "step", "seconds": 5}, "observe")
        check(obs["race_clock"] == -55, f"race clock {obs['race_clock']}")
    finally:
        c.close()
    c = Client(url)
    try:
        c.hello("realtime")
        loaded = c.ok({"type": "load", "scenario": "sprint",
                       "boats": [{"id": "yellow", "controller": "human"}, {"id": "blue"}]}, "loaded")
        check(loaded["boats"][0]["controller"] == "human", "human boat loaded")
        c.ok({"type": "reset"}, "observe")
        c.error({"type": "act", "boats": {"yellow": {"rudder": 5}}}, "bad_request", validate=True)
        c.ok({"type": "act", "boats": {"blue": {"rudder": 5}}}, "ok")
        o = c.ok({"type": "observe"}, "observe")
        check(set(o["boats"]) == {"yellow", "blue"}, "both boats observed")
    finally:
        c.close()
    return "archipelago slots and clock; human boat in real time (actions refused for it)"


def test_missing_protocol(url, args):
    """hello without a protocol version is refused (bad_request); with it, the session goes on."""
    c = Client(url)
    try:
        c.error({"type": "hello", "client": "sloppy-bot/0.1", "mode": "lockstep"}, "bad_request")
        c.error({"type": "load", "scenario": "sprint"}, "not_ready", validate=True)   # still no hello
        h = c.hello()
        check(h["protocol"] == sp.PROTOCOL_VERSION == "0.2", f"protocol {h['protocol']}")
        return "missing protocol: bad_request; the server speaks 0.2"
    finally:
        c.close()


# an inline scenario with buoys: the start and Mark 1 of Island Sprint, back to a finish west of the
# start; one buoy on each leg near the rhumb line, where the builtin bot has to go round it
BUOY_SCENARIO = {
    "map": "sprint",
    "boat": {"east": -45, "north": 0},
    "wind": {"direction": 0, "speed": 8},
    "waypoints": [[145, 45], [-10, 40]],
    "buoys": [{"east": 70, "north": 16, "color": "yellow"},
              {"east": 60, "north": 37, "color": [0.2, 0.4, 1.0]},
              {"east": 115, "north": 0, "color": "green"}],
    "course": {
        "marks": {"pin": [0, 25], "committee": [0, -25], "top": [145, 32], "fin_a": [-20, 60], "fin_b": [-20, 20],
                  "spare": [30, 30]},          # used by no element: not placed, not in loaded.course
        "sequence": [{"start": ["pin", "committee"], "time": 5},
                     {"round": "top", "side": "port"},
                     {"finish": ["fin_a", "fin_b"]}],
    },
}


def spec_example_pair(type_out, predicate):
    """The spec's example request matching predicate and the reply after it (None if the spec is not found)."""
    from pathlib import Path
    import re
    spec = Path(sp.__file__).resolve().parents[3] / "docs" / "sim_protocol.md"
    if not spec.exists():
        return None
    blocks = [json.loads(b[len("json\n"):]) for b in re.split(r"^```", spec.read_text(), flags=re.M) if b.startswith("json\n")]
    for i, b in enumerate(blocks[:-1]):
        if predicate(b) and blocks[i + 1]["type"] == type_out:
            return b, blocks[i + 1]
    return None


def test_buoys(url, args):
    """load with a name; buoys in loaded (Archipelago, an inline scenario, the spec's example); a collision with a buoy."""
    c = Client(url)
    try:
        c.hello()
        # Archipelago: its channel buoys and the danger mark
        loaded = c.ok({"type": "load", "scenario": "archipelago", "name": "ignored"}, "loaded")
        check(loaded["scenario"] == "archipelago", "a name is ignored for a scenario by name")
        colours = sorted(b["color"] for b in loaded["buoys"])
        check(colours == ["black", "green", "green", "green", "red", "red", "red"], f"archipelago buoys {colours}")
        check(all(b["radius"] == 0.8 for b in loaded["buoys"]), "lateral and danger buoys reach 0.8 m")
        check({(b["east"], b["north"]) for b in loaded["buoys"]} >= {(-152, 190), (300, -90)}, "R1 and the danger mark")
        check(set(loaded["course"]["marks"]) == {"pin", "committee", "m1", "m2", "gate-w", "gate-e"}, "course marks only")
        land = loaded.get("land")
        check(land is not None and len(land["mask"]) == land["rows"]
              and all(len(r) == land["cols"] and set(r) <= {"0", "1"} for r in land["mask"]), "land: rows x cols of 0/1")
        def is_land(e, n):
            return land["mask"][int((n - land["north"]) // land["cell"])][int((e - land["east"]) // land["cell"])] == "1"
        # Westholm's centre is land, the start line's middle is water
        check(is_land(-295, 300) and not is_land(0, 0), "land: Westholm is land, the start is water")

        # an inline scenario with a name and buoys
        loaded = c.ok({"type": "load", "name": "sprint_buoys", "scenario": BUOY_SCENARIO,
                       "boats": [{"id": "blue", "start": {"east": 100, "north": 0, "heading": 90}}],
                       "options": {"hazards": False}}, "loaded")
        check(loaded["scenario"] == "sprint_buoys", f"name echoed: {loaded['scenario']}")
        want = [{**b, "radius": 0.8} for b in BUOY_SCENARIO["buoys"]]
        check(covers(loaded["buoys"], want), f"buoys {loaded['buoys']}")
        check("spare" not in loaded["course"]["marks"] and len(loaded["course"]["marks"]) == 5, "unused mark dropped")

        # steer straight at the green buoy 15 m ahead
        obs = c.ok({"type": "reset"}, "observe")
        events = []
        aim = BUOY_SCENARIO["buoys"][2]
        while obs["time"] < 30 and not any(e["kind"] == "collision" for e in events):
            b = obs["boats"]["blue"]
            err = wrap180(bearing(aim["east"] - b["east"], aim["north"] - b["north"]) - b["heading"])
            act = {"rudder": max(-35.0, min(35.0, 1.5 * err)), "sail": 50}
            obs = c.ok({"type": "step", "seconds": 0.2, "boats": {"blue": act}}, "observe")
            events += obs["events"]
        hits = [e for e in events if e["kind"] == "collision"]
        check(hits and hits[0]["other"] == "buoy", f"a collision with the buoy, got {hits}")
        check(not any(e["kind"] == "mark_touched" for e in events), "a buoy is no mark touch")
        check(obs["boats"]["blue"]["race"]["mark_touches"] == 0, "mark_touches counts course marks only")
        b = obs["boats"]["blue"]
        print(f"  hit the buoy at t={hits[0]['time']} near ({b['east']:.1f}, {b['north']:.1f})")

        # the spec's inline example: Unity's reply is the spec's loaded
        pair = spec_example_pair("loaded", lambda m: m.get("type") == "load" and "name" in m)
        if pair:
            req, reply = pair
            got = c.ok(req, "loaded")
            got.pop("re"); reply = dict(reply); reply.pop("re")
            # the spec leaves the land grid out of this example (or abbreviates its mask): compare its header if given
            got_land, spec_land = got.pop("land", None), reply.pop("land", None)
            check(got_land is not None, "spec example: loaded has a land grid")
            if spec_land is not None:
                header = lambda g: {k: v for k, v in g.items() if k != "mask"}  # noqa: E731
                check(header(got_land) == header(spec_land), f"spec example land grid: {header(got_land)}")
            # the spec shows a few of the hazards: those must be among Unity's
            got_hazards, spec_hazards = got.pop("hazards", None), reply.pop("hazards", None)
            check(got_hazards is not None, "spec example: loaded lists hazards")
            for h in spec_hazards or []:
                check(h in got_hazards, f"spec example hazard {h} is in loaded.hazards")
            differing = {k: got.get(k) for k, v in reply.items() if k not in got or not covers(got[k], v)}
            check(not differing, f"spec example, differing fields: {json.dumps(differing)[:300]}")
        return ("archipelago: 7 buoys, land grid; inline: name echoed, 3 buoys, unused mark dropped; buoy hit = collision 'buoy'"
                + ("; matches the spec's example" if pair else ""))
    finally:
        c.close()


def test_hazards(url, args):
    """loaded.hazards: Island Sprint's rock spires and barrels; none with hazards off; layouts follow randomise_hazards."""
    c = Client(url)
    try:
        c.hello()
        on = c.ok({"type": "load", "scenario": "sprint", "seed": 0}, "loaded")["hazards"]
        kinds = [h["kind"] for h in on]
        check(kinds.count("rock") == 7 and kinds.count("barrel") == 27, f"sprint: 7 rocks, 27 barrels, got {kinds}")
        check(all(h["radius"] > 0 for h in on), "every hazard has a radius")
        rocks = [h for h in on if h["kind"] == "rock"]
        check(all(math.hypot(h["east"] - 75, h["north"] + 138) <= 9.01 for h in rocks),
              "the spires lie in their cluster (75, -138), radius 9")
        barrels = [h for h in on if h["kind"] == "barrel"]
        check(all(math.hypot(h["east"] - 88, h["north"] - 19) < 45 for h in barrels), "the barrels lie in their field (88, 19)")
        off = c.ok({"type": "load", "scenario": "sprint", "options": {"hazards": False}}, "loaded")["hazards"]
        check(off == [], f"hazards off: none listed, got {len(off)}")
        arch = c.ok({"type": "load", "scenario": "archipelago"}, "loaded")["hazards"]
        check(arch == [], f"archipelago has no rocks or barrels, got {len(arch)}")
        r1 = c.ok({"type": "load", "scenario": "sprint", "seed": 1, "options": {"randomise_hazards": True}}, "loaded")["hazards"]
        r2 = c.ok({"type": "load", "scenario": "sprint", "seed": 2, "options": {"randomise_hazards": True}}, "loaded")["hazards"]
        check(r1 != r2 and r1 != on, "randomise_hazards: the listed layout follows the load's seed")
        # a scenario's policy keys (sensors, chart, instruction) are accepted and ignored
        inline = dict(SPRINT_INLINE_FOR_KEYS, sensors="vla", chart={"land": True}, instruction="Round the mark.")
        loaded = c.ok({"type": "load", "scenario": inline, "options": {"hazards": False}}, "loaded")
        check("sensors" not in loaded and loaded["hazards"] == [], "policy keys ignored")
        return f"sprint: {len(rocks)} rocks, {len(barrels)} barrels; [] with hazards off and on archipelago; seed-dependent with randomise_hazards; policy keys accepted"
    finally:
        c.close()


SPRINT_INLINE_FOR_KEYS = {
    "map": "sprint", "boat": {"east": -45, "north": 0}, "wind": {"direction": 0, "speed": 8},
    "waypoints": [[145, 45]],
    "course": {"marks": {"pin": [0, 25], "committee": [0, -25], "top": [145, 32], "fa": [-20, 60], "fb": [-20, 20]},
               "sequence": [{"start": ["pin", "committee"], "time": 5}, {"round": "top", "side": "port"},
                            {"finish": ["fa", "fb"]}]},
}


def test_bot_buoys(url, args):
    """The builtin bot sails an inline course with buoys near its route, round them."""
    c = Client(url)
    try:
        c.hello()
        c.ok({"type": "load", "name": "bot_buoys", "scenario": BUOY_SCENARIO,
              "boats": [{"id": "bot", "controller": "builtin"}], "options": {"hazards": False}}, "loaded")
        obs = c.ok({"type": "reset"}, "observe")
        events, closest = [], 1e9
        while obs["time"] < 400 and not obs["boats"]["bot"]["race"]["finished"]:
            obs = c.ok({"type": "step", "seconds": 0.5}, "observe")
            events += obs["events"]
            b = obs["boats"]["bot"]
            closest = min([closest] + [math.hypot(b["east"] - u["east"], b["north"] - u["north"]) for u in BUOY_SCENARIO["buoys"][:2]])
        r = obs["boats"]["bot"]["race"]
        hits = [e["other"] for e in events if e["kind"] == "collision"]
        check(r["finished"], f"the bot finished (next {r['next']})")
        check(r["next"] == len(BUOY_SCENARIO["course"]["sequence"]), f"next after the finish = length of the sequence, got {r['next']}")
        check("buoy" not in hits, f"the bot kept clear of the buoys, collisions {hits}")
        return f"finished at {r['passed'][-1]:.1f} s, closest to a route buoy {closest:.1f} m, no buoy touched"
    finally:
        c.close()


def clear_course(land, start):
    """A start line, a mark and a finish line in the open water of a land grid near start: (sequence, marks, boat, heading), or None."""
    def wet(e, n):
        j, i = int((e - land["east"]) // land["cell"]), int((n - land["north"]) // land["cell"])
        return 0 <= i < land["rows"] and 0 <= j < land["cols"] and land["mask"][i][j] == "0"
    for r in range(0, 400, 40):
        for k in range(24):
            a = math.radians(k * 15)
            c = (start[0] + r * math.sin(a), start[1] + r * math.cos(a))
            for h in range(0, 360, 30):
                u = (math.sin(math.radians(h)), math.cos(math.radians(h)))
                v = (u[1], -u[0])
                at = lambda x, y: (c[0] + u[0] * x + v[0] * y, c[1] + u[1] * x + v[1] * y)
                if all(wet(*at(x, y)) for x in range(-60, 201, 10) for y in range(-50, 51, 10)):
                    marks = {"s1": at(0, 30), "s2": at(0, -30), "m1": at(160, 0), "f1": at(60, 45), "f2": at(60, 5)}
                    return {n: {"east": round(p[0], 1), "north": round(p[1], 1)} for n, p in marks.items()}, at(-40, 0), h
    return None


def test_generated(url, args):
    """Scenario 'generated': a map without a course that follows the load's seed or options.generator.seed; a task put in it."""
    c = Client(url)
    try:
        c.hello()
        c.error({"type": "load", "scenario": "sprint", "options": {"generator": {}}}, "bad_request", validate=True)
        for old in ("turbo", "template", "hazards", "variety"):
            c.error({"type": "load", "scenario": "generated", "options": {"generator": {old: 1}}}, "unsupported", validate=True)
        c.error({"type": "load", "scenario": "generated", "options": {"generator": {"islands": 2}}}, "bad_request", validate=True)
        c.error({"type": "load", "scenario": "generated", "options": {"generator": {"area_size": 100}}}, "bad_request", validate=True)
        def load(seed, gen, scenario="generated", **more):
            return c.ok(dict({"type": "load", "scenario": scenario, "seed": seed, "options": dict({"generator": gen}, **more.pop("options", {}))}, **more), "loaded")
        same = lambda x, y: all(x[k] == y[k] for k in ("land", "buoys", "landmarks", "features", "area"))
        gen = {"setting": "coast", "islands": 0.6}
        a, b = load(4, gen), load(4, gen)
        check(a["course"] is None and "instruction" not in a and a["hazards"] == [], "a generated map has no course and no hazards")
        check(same(a, b), "same seed, same map")
        check(not same(load(5, gen), a), "another seed, another map")
        check(same(load(99, dict(gen, seed=4)), a), "options.generator.seed fixes the map whatever the load's seed")
        area, land = a["area"], a["land"]
        check((area["east"], area["north"], area["size"]) == (-500, -500, 1000), f"map area {area}")
        check((land["east"], land["north"], land["cols"], land["rows"]) == (-500, -500, 250, 250), "the land grid is the map area")
        check(all(abs(m["east"]) <= 500 and abs(m["north"]) <= 500 for m in a["buoys"]), "all buoys in the map area")
        big = load(4, dict(gen, area_size=1600))
        check(big["area"]["size"] == 1600 and big["land"]["cols"] == 400, "options.generator.area_size")
        # eight boats start in open water, in the wind asked for
        load(4, gen, boats=[{"id": f"b{i}"} for i in range(8)], options={"wind_speed": 6.5, "wind_direction": 120})
        obs = c.ok({"type": "reset"}, "observe")
        check(abs(obs["wind"]["direction"] - 120) < 25 and 4 < obs["wind"]["speed"] < 9, f"wind as asked, got {obs['wind']}")
        for me in obs["boats"].values():
            row = land["mask"][int((me["north"] - land["north"]) // 4)]
            check(row[int((me["east"] - land["east"]) // 4)] == "0", "a boat starts in open water")
        c.ok({"type": "step", "seconds": 5.0}, "observe")
        # a task in it: the same map, the scenario's buoys and course besides its own, and the bot sails it
        me = obs["boats"]["b0"]
        found = clear_course(land, (me["east"], me["north"]))
        check(found is not None, "room for a course")
        marks, boat, heading = found
        turn = {"round": "m1", "side": "port"}
        inline = {"map": "generated", "boat": {"east": round(boat[0], 1), "north": round(boat[1], 1)},
                  "wind": {"direction": (heading + 90) % 360, "speed": 7},
                  "waypoints": [[marks["m1"]["east"], marks["m1"]["north"]]],
                  "course": {"marks": marks, "sequence": [{"start": ["s1", "s2"], "time": 5}, turn, {"finish": ["f1", "f2"]}]}}
        task = load(77, dict(gen, seed=4), scenario=inline, boats=[{"id": "bot", "controller": "builtin"}])
        check(task["land"] == land and task["buoys"] == a["buoys"], "a task's map is the generated map")
        check(len(task["course"]["sequence"]) == 3, "the task's course")
        obs = c.ok({"type": "reset"}, "observe")
        while obs["time"] < args.timeout and not obs["boats"]["bot"]["race"]["finished"]:
            obs = c.ok({"type": "step", "seconds": 1.0}, "observe")
        r = obs["boats"]["bot"]["race"]
        check(r["finished"], f"the bot finished the task's course (next {r['next']}, passed {r['passed']})")
        c.error({"type": "load", "scenario": dict(inline, map="sprint"), "options": {"generator": {"seed": 9}}},
                "bad_request", validate=True)
        return f"map 4 the same by name and under a task; the bot finished the task's course at {r['passed'][-1]:.1f} s"
    finally:
        c.close()


TESTS = {
    "solo": test_handshake_and_solo,
    "determinism": test_determinism,
    "errors": test_errors,
    "race": test_race,
    "inline": test_inline,
    "realtime": test_realtime,
    "render": test_render,
    "aground": test_aground,
    "seeds": test_seeds,
    "archipelago": test_archipelago_and_human,
    "protocol": test_missing_protocol,
    "buoys": test_buoys,
    "bot_buoys": test_bot_buoys,
    "hazards": test_hazards,
    "generated": test_generated,
}


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--url", default=URL)
    ap.add_argument("--only", nargs="*", choices=list(TESTS), help="run only these tests")
    ap.add_argument("--timeout", type=float, default=400.0, help="sim seconds before a race counts as not finished")
    ap.add_argument("--det-steps", type=int, default=300, help="steps of 0.1 s per determinism run")
    ap.add_argument("--save-images", metavar="DIR", help="write the rendered JPEGs here")
    args = ap.parse_args()

    # does the server have cameras? (decides some expected errors)
    c = Client(args.url)
    HAS_CAMERAS[0] = bool(c.hello()["cameras"])
    c.close()

    failed = 0
    for name in args.only or list(TESTS):
        t0 = time.time()
        print(f"[{name}] {TESTS[name].__doc__.splitlines()[0]}")
        try:
            msg = TESTS[name](args.url, args)
            print(f"PASS {name} ({time.time() - t0:.1f} s): {msg}")
        except Exception as e:     # noqa: BLE001 - report every failure and go on
            failed += 1
            print(f"FAIL {name} ({time.time() - t0:.1f} s): {e}")
            if not isinstance(e, ProtocolFailure):
                traceback.print_exc()
    print(f"{len(args.only or TESTS) - failed} passed, {failed} failed")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
