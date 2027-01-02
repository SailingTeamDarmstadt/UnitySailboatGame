# Running the simulator on Linux (servers, SLURM clusters)

The game builds for Linux (x86_64) and runs there without the Unity editor and without a Unity
license. Started with `-sailsim-server`, the build serves the simulator protocol (the same server as
the editor's `ProtocolServerRunner`; see sailboat-simulator's `docs/sim_protocol.md`), so data
generation and evaluation can run next to training on a cluster.

## Getting the build

- **GitHub:** the workflow `.github/workflows/linux.yml` builds it on every push to `main` (and by
  hand: Actions → "Linux build (simulator server)" → Run workflow). Download the artifact
  `SailSim-linux` from the run and unpack it: `tar -xzf SailSim-linux.tar.gz` gives `Linux/`.
  The workflow also starts the build headless and runs `Tools/protocol_smoke.py` against it.
- **Locally:** with "Linux Build Support (Mono)" installed for the editor version (Unity Hub →
  Installs → Add modules): menu SailSim → Build for Linux, or
  `Unity -batchmode -quit -projectPath . -executeMethod SailSim.EditorTools.LinuxBuild.Run`.
  Output: `Builds/Linux/SailSim.x86_64`.

## Running it headless

Cameras (`render`) need a graphics device. A node without a display (and without a GPU that does
graphics) can draw with the CPU: `xvfb-run` gives a virtual display and Mesa renders OpenGL in
software. Slow for a game, enough for 640 x 480 images at a few per second.

```sh
xvfb-run -a -s "-screen 0 1280x1024x24" Linux/SailSim.x86_64 -batchmode -force-glcore \
    -sailsim-server 0.0.0.0:8765 -logFile server.log
```

- `-sailsim-server [HOST:]PORT`: the protocol server (default `127.0.0.1:8765`; `0.0.0.0` accepts
  connections from other machines). Several instances on one node need different ports.
- Ready when `server.log` has `SAILSIM protocol server listening on ... cameras on`.
- Without cameras (physics, sensors, no `render`): add `-nographics` and drop `xvfb-run`; that is
  much faster.
- Needs (Debian/Ubuntu names): `xvfb`, `libgl1-mesa-dri`, `libglu1-mesa`.

Rendering on an NVIDIA GPU (`-force-vulkan`, no display needed) should be much faster but depends on the
node's drivers; the test below finds out. Unity refuses Vulkan devices that are really the processor
(Mesa's lavapipe: "Forced renderer 21 is not supported"), so software drawing needs OpenGL and Xvfb.

## Testing a cluster's drawing

`Tools/cluster/drawing_test.py` tries each way of drawing on a node, says which device really drew, and
measures one and several simulators on one GPU, without and with the masks, and the disks. It needs only the node's own Python (3.9 or
newer): nothing to install, no internet. `drawing_test.sbatch` runs it as a job, set up for TU Darmstadt's
Lichtenberg cluster (one RTX 6000; other cards with `--gres`).

Put both files and the unpacked `Linux/` in one folder on the cluster's scratch space, then:

```sh
sbatch drawing_test.sbatch                      # one RTX 6000
sbatch --gres=gpu:h100:1 drawing_test.sbatch    # another card
```

`drawing-test-<job>.txt` has the report; `results-<job>.tar.gz` also the logs and a few pictures. If the nodes
have no Vulkan loader, a `libvulkan.so.1` in a folder `libs/` next to the script is used.

## On a SLURM cluster

A job that starts one simulator per task and runs a client against it:

```sh
#!/bin/bash
#SBATCH --job-name=sailsim
#SBATCH --cpus-per-task=4
#SBATCH --time=04:00:00
#SBATCH --array=0-7

PORT=$((8765 + SLURM_ARRAY_TASK_ID))
xvfb-run -a -s "-screen 0 1280x1024x24" "$HOME/sailsim/Linux/SailSim.x86_64" -batchmode -force-glcore \
    -sailsim-server 127.0.0.1:$PORT -logFile "server-$SLURM_ARRAY_TASK_ID.log" &
SIM=$!
until grep -q "protocol server listening" "server-$SLURM_ARRAY_TASK_ID.log" 2>/dev/null; do sleep 1; done

python scripts/tasks/record_demos.py --url ws://127.0.0.1:$PORT ...   # the client: data, evaluation

kill $SIM
```

Open questions for a given cluster: whether `xvfb-run` and Mesa are installed (else an Apptainer
container with them), and whether GPU nodes allow Vulkan rendering (the test above answers both).
