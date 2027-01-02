#!/usr/bin/env python3
"""Can this machine draw the simulator's pictures on its GPU, and how fast? (docs/LINUX.md)

Starts the Linux build with each way of drawing, checks which device really draws, then measures one simulator
and several at once on the same GPU, doing what a recording does: sail half a second, take two 1920x1080
pictures. Only Python 3.9's standard library is needed, and no internet. Writes to --out:

    report.txt    everything worth reading; send this back
    results.json  the same figures
    *.jpg         a few pictures, to look at
    *.log         the simulators' logs

    python3 drawing_test.py --sim Linux/SailSim.x86_64 --out results
"""

import argparse
import base64
import ctypes
import glob
import json
import os
import platform
import re
import shutil
import signal
import socket
import struct
import subprocess
import sys
import threading
import time
from pathlib import Path

CAMERAS = ("bow", "masthead")
LABELS = ["rgb", "boxes", "segmentation", "instance"]       # what a recording saves of every picture
SOFTWARE = ("llvmpipe", "lavapipe", "softpipe", "swrast", "software rasterizer")
LOAD = {"hazards": False, "generator": {"seed": 71000, "landmarks": 0.0, "shoals": 0.0, "nav_marks": 0.0},
        "appearance": {"seed": 71000}}


class WebSocket:
    """The little of RFC 6455 a client on the same machine needs."""

    def __init__(self, port):
        self.sock = socket.create_connection(("127.0.0.1", port), timeout=300)
        self.sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        self.buf = b""
        key = base64.b64encode(os.urandom(16)).decode()
        self.sock.sendall(("GET / HTTP/1.1\r\nHost: 127.0.0.1:%d\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                           "Sec-WebSocket-Key: %s\r\nSec-WebSocket-Version: 13\r\n\r\n" % (port, key)).encode())
        while b"\r\n\r\n" not in self.buf:
            self._more()
        head, self.buf = self.buf.split(b"\r\n\r\n", 1)
        if b" 101 " not in head.split(b"\r\n")[0]:
            raise ConnectionError("the simulator refused the connection: " + head.decode(errors="replace")[:200])

    def _more(self):
        part = self.sock.recv(1 << 20)
        if not part:
            raise ConnectionError("the simulator closed the connection")
        self.buf += part

    def _take(self, n):
        while len(self.buf) < n:
            self._more()
        out, self.buf = self.buf[:n], self.buf[n:]
        return out

    def _send(self, opcode, data):
        n = len(data)
        head = bytes([0x80 | opcode]) + (bytes([0x80 | n]) if n < 126 else
                                         bytes([0xFE]) + struct.pack(">H", n) if n < 65536 else
                                         bytes([0xFF]) + struct.pack(">Q", n))
        self.sock.sendall(head + b"\0\0\0\0" + data)              # a mask of zeros leaves the data as it is

    def ask(self, msg):
        self._send(1, json.dumps(msg).encode())
        data = b""
        while True:
            first, second = self._take(2)
            n = second & 0x7F
            if n == 126:
                n = struct.unpack(">H", self._take(2))[0]
            elif n == 127:
                n = struct.unpack(">Q", self._take(8))[0]
            part = self._take(n)
            op = first & 0x0F
            if op == 9:
                self._send(10, part)
            elif op == 8:
                raise ConnectionError("the simulator closed the connection")
            elif op in (0, 1, 2):
                data += part
                if first & 0x80:
                    return json.loads(data)


class Sim:
    """One simulator process and its client."""

    def __init__(self, exe, method, port, log):
        self.port, self.log, self.ws, self.next = port, Path(log), None, 0
        self.log.unlink(missing_ok=True)
        cmd = [str(exe), "-batchmode", *method["args"], "-sailsim-server", "127.0.0.1:%d" % port,
               "-logFile", str(self.log)]
        env = {k: v for k, v in os.environ.items() if k != "DISPLAY"}
        env.update(method.get("env", {}))
        if method.get("display"):
            env["DISPLAY"] = method["display"]
        self.out = open(str(self.log) + ".out", "wb")
        self.proc = subprocess.Popen(cmd, env=env, stdout=self.out, stderr=subprocess.STDOUT,
                                     start_new_session=True)

    def text(self):
        return self.log.read_text(errors="replace") if self.log.exists() else ""

    def wait(self, seconds):
        """None when it serves, else what went wrong."""
        end = time.time() + seconds
        while time.time() < end:
            text = self.text()
            if "SAILSIM protocol server listening" in text:
                if "cameras on" not in text:
                    return "it runs, but has no graphics device to draw with"
                try:
                    self.ws = WebSocket(self.port)
                    self.ask("hello", protocol="0.2", client="drawing-test/0.1", mode="lockstep")
                    return None
                except (OSError, RuntimeError) as err:
                    return "no conversation: %s" % err
            if self.proc.poll() is not None:
                return "it ended at once (exit code %s)" % self.proc.returncode
            time.sleep(0.25)
        return "not ready after %d s" % seconds

    def ask(self, type, **fields):
        self.next += 1
        reply = self.ws.ask({"type": type, "id": self.next, **fields})
        if reply.get("type") == "error":
            raise RuntimeError("%s: %s" % (type, reply.get("message", reply)))
        return reply

    def load(self):
        t = time.time()
        self.ask("load", scenario="generated", seed=71000, boats=[{"id": "agent"}], options=LOAD)
        self.ask("reset")
        return time.time() - t

    def moment(self, size, spent=None, labels=False):
        """Half a second of sailing (the autopilot's 12 small steps), then a picture from each camera, with
        its object list and masks if `labels`."""
        more = {"layers": LABELS} if labels else {}
        a = time.time()
        for _ in range(12):
            self.ask("step", seconds=0.04, boats={"agent": {"rudder": 2.0, "sail": 45.0}})
        b = time.time()
        pics = [base64.b64decode(self.ask("render", boat="agent", camera=c, width=size[0], height=size[1],
                                          format="jpeg", **more)["data"]) for c in CAMERAS]
        if spent is not None:
            spent["sail"] += b - a
            spent["draw"] += time.time() - b
        return pics

    def device(self):
        """The graphics device, as Unity's log names it."""
        text = self.text()
        m = re.search(r"^\s*Renderer:\s*(.+)", text, re.M) or re.search(r"Vulkan renderer=\[([^\]]+)\]", text)
        if m:
            return m.group(1).strip()
        found = re.findall(r"Physical Device .*?\"([^\"]+)\"", text)
        return " or ".join(dict.fromkeys(found)) or "unknown"

    def hints(self):
        """The lines of its output that say why it failed."""
        out = Path(str(self.log) + ".out")
        text = self.text() + (out.read_text(errors="replace") if out.exists() else "")
        lines = [x.strip()[:200] for x in text.splitlines()
                 if re.search(r"not supported|Physical Device|shared librar|fatal signal|Assertion|"
                              r"Failed to|failed to|Vulkan detection|No protocol specified", x)]
        return list(dict.fromkeys(lines))[:6]

    def stop(self):
        try:
            os.killpg(self.proc.pid, signal.SIGTERM)
            self.proc.wait(10)
        except ProcessLookupError:
            pass
        except subprocess.TimeoutExpired:
            os.killpg(self.proc.pid, signal.SIGKILL)
            self.proc.wait()
        self.out.close()


class GpuWatch:
    """The GPU's load and memory while something runs (nvidia-smi, once a second)."""

    def __enter__(self):
        self.rows, self.proc = [], None
        if shutil.which("nvidia-smi"):
            self.proc = subprocess.Popen(["nvidia-smi", "--query-gpu=utilization.gpu,memory.used",
                                          "--format=csv,noheader,nounits", "-l", "1"],
                                         stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True)
            threading.Thread(target=self._read, daemon=True).start()
        return self

    def _read(self):
        for line in self.proc.stdout:
            try:
                self.rows.append([float(v) for v in line.split(",")])
            except ValueError:
                pass

    def __exit__(self, *_):
        if self.proc:
            self.proc.terminate()
            self.proc.wait()

    def summary(self):
        if not self.rows:
            return {}
        return {"gpu_percent": round(sum(r[0] for r in self.rows) / len(self.rows)),
                "gpu_memory_mb": round(max(r[1] for r in self.rows))}


class Report:
    def __init__(self, path):
        self.file = open(path, "w")

    def __call__(self, text=""):
        print(text, flush=True)
        self.file.write(text + "\n")
        self.file.flush()


def run(*cmd):
    try:
        r = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, timeout=30)
        return r.stdout.strip()
    except (OSError, subprocess.TimeoutExpired) as err:
        return "(%s)" % err


def has_library(name):
    try:
        ctypes.CDLL(name)
        return True
    except OSError:
        return False


def vulkan_files(out, bundled):
    """What Vulkan needs beside the driver: its loader, and a small file naming the driver. Supplies either when
    the machine has none; returns the environment to run with and what was done."""
    env, notes = {}, []
    if has_library("libvulkan.so.1"):
        notes.append("Vulkan loader: the machine's own")
    elif (bundled / "libvulkan.so.1").exists():
        env["LD_LIBRARY_PATH"] = os.pathsep.join(
            [str(bundled.resolve())] + [p for p in (os.environ.get("LD_LIBRARY_PATH"),) if p])
        notes.append("Vulkan loader: missing here, using the one in %s" % bundled)
    else:
        notes.append("Vulkan loader: MISSING (libvulkan.so.1); Vulkan cannot work")
    files = [f for d in ("/etc/vulkan/icd.d", "/usr/share/vulkan/icd.d", "/usr/local/share/vulkan/icd.d")
             for f in glob.glob(d + "/*.json")]
    notes.append("Vulkan drivers registered: %s" % (", ".join(files) or "none"))
    if not any("nvidia" in f.lower() for f in files):
        lib = next((n for n in ("libGLX_nvidia.so.0", "libEGL_nvidia.so.0") if has_library(n)), None)
        if lib:
            icd = out / "nvidia_icd.json"
            icd.write_text(json.dumps({"file_format_version": "1.0.0",
                                       "ICD": {"library_path": lib, "api_version": "1.3.0"}}))
            env["VK_ICD_FILENAMES"] = env["VK_DRIVER_FILES"] = str(icd.resolve())
            notes.append("NVIDIA's Vulkan driver is there but not registered: registered %s for this test" % lib)
        else:
            notes.append("NVIDIA's Vulkan driver: not found (libGLX_nvidia.so.0)")
    return env, notes


def virtual_screen():
    """(display, process) of an Xvfb, or (None, None)."""
    if not shutil.which("Xvfb"):
        return None, None
    for n in range(90 + os.getpid() % 400, 1000):
        if os.path.exists("/tmp/.X%d-lock" % n):
            continue
        p = subprocess.Popen(["Xvfb", ":%d" % n, "-screen", "0", "1280x1024x24", "-nolisten", "tcp"],
                             stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        time.sleep(2)
        if p.poll() is None:
            return ":%d" % n, p
    return None, None


def free_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def measure(exe, method, count, seconds, size, out, start_wait, labels=False):
    """`count` simulators at once for `seconds`: figures, or {"error": ...}."""
    tag = "%s-%d%s" % (method["name"], count, "-labels" if labels else "")
    sims = []
    try:
        for i in range(count):
            sims.append(Sim(exe, method, free_port(), out / ("%s-%d.log" % (tag, i + 1))))
            time.sleep(0.5)
        for s in sims:
            err = s.wait(start_wait)
            if err:
                return {"error": err, "device": s.device(), "log": s.log.name, "hints": s.hints()}
        loads, done, errors = [], [], []
        spent = {"sail": 0.0, "draw": 0.0}
        ready = threading.Barrier(count + 1)

        def work(k, s):
            mine = {"sail": 0.0, "draw": 0.0}
            try:
                loads.append(s.load())
                pics = s.moment(size, None, labels)                                # the first pictures warm things up
                if k == 0:
                    for c, p in zip(CAMERAS, pics):
                        (out / ("%s-%s.jpg" % (tag, c))).write_bytes(p)
                ready.wait(600)
                end, n, volume = time.time() + seconds, 0, 0
                while time.time() < end or n == 0:
                    pics = s.moment(size, mine, labels)
                    n, volume = n + 1, volume + sum(map(len, pics))
                done.append((n, volume, time.time() - (end - seconds)))
                for key in spent:
                    spent[key] += mine[key]
            except Exception as err:                                 # one failing must not hang the others
                errors.append("%s: %s" % (type(err).__name__, err))
                ready.abort()

        threads = [threading.Thread(target=work, args=(k, s)) for k, s in enumerate(sims)]
        for t in threads:
            t.start()
        try:
            ready.wait(600)
        except threading.BrokenBarrierError:
            pass
        with GpuWatch() as watch:
            for t in threads:
                t.join()
        if errors:
            return {"error": errors[0], "device": sims[0].device(), "log": sims[0].log.name,
                    "hints": sims[0].hints()}
        n = sum(d[0] for d in done)
        return {"device": sims[0].device(), "simulators": count,
                "moments_per_s": round(sum(d[0] / d[2] for d in done), 2),
                "pictures_per_s": round(sum(len(CAMERAS) * d[0] / d[2] for d in done), 1),
                "draw_ms_per_picture": round(1000 * spent["draw"] / n / len(CAMERAS), 1),
                "sail_ms_per_moment": round(1000 * spent["sail"] / n, 1),
                "load_s": round(sum(loads) / len(loads), 1),
                "kb_per_picture": round(sum(d[1] for d in done) / n / len(CAMERAS) / 1000), **watch.summary()}
    finally:
        for s in sims:
            s.stop()


def disk_speed(folder, files=300, kb=250):
    """MB/s writing picture-sized files into `folder`, or None where that is not possible."""
    try:
        d = Path(folder) / ("sailsim-disk-test-%d" % os.getpid())
        d.mkdir(parents=True)
    except OSError:
        return None
    try:
        data, t = os.urandom(kb * 1000), time.time()
        for i in range(files):
            with open(d / ("%d.bin" % i), "wb") as f:
                f.write(data)
                f.flush()
                os.fsync(f.fileno())
        return files * kb / 1000 / (time.time() - t)
    except OSError:
        return None
    finally:
        shutil.rmtree(d, ignore_errors=True)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--sim", type=Path, required=True, help="Linux/SailSim.x86_64")
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--libs", type=Path, default=Path(__file__).resolve().parent / "libs",
                    help="a folder with libvulkan.so.1, used only where the machine has none")
    ap.add_argument("--counts", default="1,2,4,8", help="simulators at once (default %(default)s)")
    ap.add_argument("--seconds", type=float, default=30, help="per measurement (default %(default)s)")
    ap.add_argument("--start-wait", type=float, default=120, help="s a simulator may take to start")
    ap.add_argument("--size", default="1920x1080")
    args = ap.parse_args()
    size = tuple(int(v) for v in args.size.split("x"))
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=True)
    exe = args.sim.resolve()
    say = Report(out / "report.txt")
    began = time.time()
    if not exe.exists():
        say("No simulator at %s" % exe)
        return 1
    exe.chmod(0o755)

    say("SAILSIM DRAWING TEST")
    try:
        cores = len(os.sched_getaffinity(0))
    except AttributeError:
        cores = os.cpu_count()
    say("Computer: %s, %s, %s processor cores for this job, Python %s" % (
        platform.node(), platform.platform(), cores, platform.python_version()))
    say("Graphics cards: " + (run("nvidia-smi", "--query-gpu=name,memory.total,driver_version,compute_mode",
                                  "--format=csv,noheader") if shutil.which("nvidia-smi") else "no nvidia-smi"))
    env, notes = vulkan_files(out, args.libs)
    for n in notes:
        say(n)
    say("Other tools: " + ", ".join("%s %s" % (t, "yes" if shutil.which(t) else "no")
                                    for t in ("Xvfb", "vulkaninfo", "apptainer", "singularity", "ffmpeg")))
    missing = [line.strip() for line in run("ldd", str(exe.parent / "UnityPlayer.so")).splitlines()
               if "not found" in line]
    say("Libraries the simulator misses: " + (", ".join(missing) or "none"))

    display, screen = virtual_screen()
    methods = [{"name": "vulkan", "what": "GPU (Vulkan), no screen", "args": ["-force-vulkan"], "env": env}]
    if display:
        methods += [
            {"name": "vulkan-xvfb", "what": "GPU (Vulkan), virtual screen", "args": ["-force-vulkan"],
             "env": env, "display": display},
            {"name": "opengl-xvfb", "what": "OpenGL, virtual screen (usually the processor draws)",
             "args": ["-force-glcore"], "display": display}]
    else:
        methods.append({"name": "vulkan-dummy", "what": "GPU (Vulkan), pretended screen",
                        "args": ["-force-vulkan"], "env": {**env, "SDL_VIDEODRIVER": "dummy"}})
    results, labelled = [], []
    best = None
    try:
        say("\nWAYS OF DRAWING, one simulator, two %s pictures per half second sailed" % args.size)
        for m in methods:
            r = measure(exe, m, 1, args.seconds, size, out, args.start_wait)
            r.update(method=m["name"], software=any(w in r["device"].lower() for w in SOFTWARE))
            results.append(r)
            if "error" in r:
                say("  %-52s FAILED: %s (see %s)" % (m["what"], r["error"], r["log"]))
                for line in r["hints"]:
                    say("      " + line)
                continue
            say("  %-52s %6.1f moments/s, %.0f ms per picture, map loaded in %.1f s" % (
                m["what"], r["moments_per_s"], r["draw_ms_per_picture"], r["load_s"]))
            say("  %-52s drawn by: %s%s" % ("", r["device"], " (the PROCESSOR, not a GPU)" if r["software"] else ""))
            # a GPU beats the processor, then the faster one
            if best is None or (not r["software"], r["moments_per_s"]) > (not best[1]["software"],
                                                                         best[1]["moments_per_s"]):
                best = (m, r)
        if best:
            say("\nSEVERAL SIMULATORS AT ONCE, %s" % best[0]["what"])
            for count in (int(c) for c in args.counts.split(",")):
                if count == 1:
                    r = best[1]
                elif count > cores:
                    say("  %2d: left out, this job has only %d cores" % (count, cores))
                    continue
                else:
                    r = measure(exe, best[0], count, args.seconds, size, out, args.start_wait)
                    r.update(method=best[0]["name"], simulators=count)
                    results.append(r)
                if "error" in r:
                    say("  %2d: FAILED: %s (see %s)" % (count, r["error"], r["log"]))
                    break
                say("  %2d: %6.1f moments/s = %6.1f pictures/s%s" % (
                    count, r["moments_per_s"], r["pictures_per_s"],
                    ", GPU %d%% busy, %d MB used" % (r["gpu_percent"], r["gpu_memory_mb"])
                    if "gpu_percent" in r else ""))
            fine = [r for r in results if "error" not in r and r["method"] == best[0]["name"]]
            most = max(fine, key=lambda r: r["moments_per_s"])["simulators"]
            say("\nWITH THE OBJECT LIST AND BOTH MASKS of every picture, as a recording saves them")
            for count in sorted({1, most}):
                r = measure(exe, best[0], count, args.seconds, size, out, args.start_wait, labels=True)
                r.update(method=best[0]["name"], simulators=count, labels=True)
                labelled.append(r)
                if "error" in r:
                    say("  %2d: FAILED: %s (see %s)" % (count, r["error"], r["log"]))
                    break
                say("  %2d: %6.1f moments/s, %.0f ms per picture" % (count, r["moments_per_s"],
                                                                     r["draw_ms_per_picture"]))
            say("  (Builds after 2 January 2027 make the masks about three times faster.)")
    finally:
        if screen:
            screen.terminate()
            screen.wait()

    say("\nWRITING PICTURES TO DISK (one file after another)")
    disks = {}
    for name, folder in (("job folder", out), ("$HPC_SCRATCH", os.environ.get("HPC_SCRATCH")), ("/tmp", "/tmp")):
        speed = disk_speed(folder) if folder else None
        disks[name] = speed
        say("  %-14s %s" % (name, "%.0f MB/s" % speed if speed else "not available"))

    good = [r for r in results if "error" not in r]
    say("\nIN SHORT")
    if good:
        top = max(good, key=lambda r: (not r.get("software", best[1]["software"]), r["moments_per_s"]))
        say("  Best, pictures alone: %s, %d at once: %.1f moments/s, about %.0f GB of pictures per hour."
            % (top["method"], top["simulators"], top["moments_per_s"],
               top["pictures_per_s"] * top["kb_per_picture"] * 3600 / 1e6))
        say("  Drawn by %s." % top["device"])
        full = [r for r in labelled if "error" not in r]
        if full:
            say("  With object lists and masks: %.1f moments/s." % max(r["moments_per_s"] for r in full))
        say("  For comparison: an Apple M5 Pro reaches 14.8 moments/s in this test with one simulator.")
    else:
        say("  No way of drawing worked. The logs in %s say why." % out)
    say("  The test took %.0f s." % (time.time() - began))
    (out / "results.json").write_text(json.dumps({"results": results, "with_labels": labelled, "disk_mb_per_s": disks}, indent=1))
    return 0 if good else 1


if __name__ == "__main__":
    sys.exit(main())
