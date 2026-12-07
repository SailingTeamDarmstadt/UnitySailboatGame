using System;
using UnityEngine;

namespace SailSim
{
    /// <summary>Control source driven by code (a policy) instead of the keyboard.</summary>
    public class AgentControlSource : IBoatControlSource
    {
        public BoatControls action = new BoatControls { rudder = 0f, sheet = 0.5f };
        public BoatControls GetControls() { return action; }
    }

    /// <summary>Low-dimensional boat state, everything a policy could read from instruments.</summary>
    [Serializable]
    public struct BoatObservation
    {
        public float simTime;
        public Vector3 position;
        public float headingDeg;
        public float speedMps;
        public float heelDeg;
        public float pitchDeg;
        public float boomAngleDeg;
        public float rudderAngleDeg;
        public float apparentWindSpeed;
        public float apparentWindAngleDeg;
        public Vector3 trueWind;
        public bool capsized;
        public float waterDepth;        // seabed depth below mean water level at the boat, m
        public float rudderCommand;
        public float sheetCommand;

        // Race (all zero / NaN when the map has no course)
        public bool raceActive;
        public float raceClock;         // s since the start signal, negative during the countdown
        public int nextWaypoint;        // index into the course, 0 = start line
        public int waypointCount;
        public Vector3 nextWaypointPosition;   // mark, or middle of the line / gate
        public float nextWaypointDistance;     // m
        public float nextWaypointBearingDeg;   // compass bearing from the boat
        public bool overEarly;          // OCS: must return below the start line
        public bool finished;
        public float finishTime;        // race clock at the finish, NaN before
    }

    /// <summary>
    /// Gym-style facade over the game: observe, act, reset, grab camera frames.
    /// This is the seam where an external policy (VLA, RL agent, scripted
    /// autopilot) plugs in; the transport to that policy is not part of it.
    /// </summary>
    public class SailboatEnv : MonoBehaviour
    {
        public Sailboat Boat { get; private set; }
        public EnvironmentManager Environment { get; private set; }
        public AgentControlSource Agent { get; private set; }

        IBoatControlSource human;
        Vector3 startPosition;
        float startHeadingDeg;
        RenderTexture captureTarget;
        Texture2D captureTexture;

        public bool AgentInControl
        {
            get { return Boat != null && Boat.ControlSource == Agent; }
        }

        public void Initialise(Sailboat boat, EnvironmentManager environment, IBoatControlSource humanSource,
            Vector3 startPos, float startHeading)
        {
            Boat = boat;
            Environment = environment;
            human = humanSource;
            startPosition = startPos;
            startHeadingDeg = startHeading;
            Agent = new AgentControlSource();
        }

        /// <summary>Hand the boat to the agent (true) or back to the keyboard (false).</summary>
        public void SetAgentControl(bool enabled)
        {
            Boat.ControlSource = enabled ? Agent : human;
        }

        public void SetAction(float rudder, float sheet)
        {
            Agent.action = new BoatControls
            {
                rudder = Mathf.Clamp(rudder, -1f, 1f),
                sheet = Mathf.Clamp01(sheet)
            };
        }

        /// <summary>Race progress of this boat, if the map has a course.</summary>
        public RaceEntrant Entrant
        {
            get { return RaceManager.Instance != null ? RaceManager.Instance.FindEntrant(Boat) : null; }
        }

        /// <summary>Restart the episode. Same seeds and same actions give the same rollout.</summary>
        public BoatObservation ResetEpisode(int? windSeed = null, int? waveSeed = null)
        {
            if (windSeed.HasValue) Environment.wind.seed = windSeed.Value;
            if (waveSeed.HasValue) Environment.waves.seed = waveSeed.Value;
            Environment.ResetSim();
            Boat.ResetState(startPosition, startHeadingDeg);
            Agent.action = new BoatControls { rudder = 0f, sheet = 0.5f };
            if (RaceManager.Instance != null) RaceManager.Instance.Restart();
            return GetObservation();
        }

        public BoatObservation GetObservation()
        {
            var c = Boat.CurrentControls;
            var obs = new BoatObservation
            {
                simTime = Environment != null ? Environment.SimTime : 0f,
                position = Boat.transform.position,
                headingDeg = Boat.HeadingDeg,
                speedMps = Boat.SpeedMps,
                heelDeg = Boat.HeelDeg,
                pitchDeg = Boat.PitchDeg,
                boomAngleDeg = Boat.BoomAngleDeg,
                rudderAngleDeg = Boat.RudderAngleDeg,
                apparentWindSpeed = Boat.ApparentWindSpeed,
                apparentWindAngleDeg = Boat.ApparentWindAngleDeg,
                trueWind = Boat.TrueWind,
                capsized = Boat.IsCapsized,
                waterDepth = IslandManager.Instance != null
                    ? IslandManager.Instance.GetWaterDepth(Boat.transform.position) : float.PositiveInfinity,
                rudderCommand = c.rudder,
                sheetCommand = c.sheet,
                finishTime = float.NaN
            };

            RaceManager race = RaceManager.Instance;
            RaceEntrant e = Entrant;
            if (race != null && e != null)
            {
                obs.raceActive = true;
                obs.raceClock = race.RaceClock;
                obs.nextWaypoint = e.NextWaypoint;
                obs.waypointCount = race.WaypointCount;
                obs.nextWaypointPosition = race.WaypointWorld(e.NextWaypoint);
                Vector3 d = obs.nextWaypointPosition - Boat.transform.position;
                d.y = 0f;
                obs.nextWaypointDistance = d.magnitude;
                obs.nextWaypointBearingDeg = Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 360f);
                obs.overEarly = e.Ocs;
                obs.finished = e.Finished;
                obs.finishTime = e.FinishTime;
            }
            return obs;
        }

        /// <summary>
        /// Render <paramref name="cam"/> (default: main camera) off-screen and return
        /// the RGB frame. The returned texture is reused between calls.
        /// </summary>
        public Texture2D CaptureFrame(int width = 224, int height = 224, Camera cam = null)
        {
            if (cam == null) cam = Camera.main;
            if (cam == null) return null;

            if (captureTarget == null || captureTarget.width != width || captureTarget.height != height)
            {
                if (captureTarget != null) captureTarget.Release();
                captureTarget = new RenderTexture(width, height, 24);
                captureTexture = new Texture2D(width, height, TextureFormat.RGB24, false);
            }

            var previousTarget = cam.targetTexture;
            var previousActive = RenderTexture.active;
            cam.targetTexture = captureTarget;
            cam.Render();
            RenderTexture.active = captureTarget;
            captureTexture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            captureTexture.Apply(false);
            cam.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            return captureTexture;
        }

        void OnDestroy()
        {
            if (captureTarget != null) captureTarget.Release();
        }
    }
}
