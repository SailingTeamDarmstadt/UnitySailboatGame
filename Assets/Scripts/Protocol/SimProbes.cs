using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim.Protocol
{
    /// <summary>Runs first in every physics tick (before EnvironmentManager advances SimTime).</summary>
    [DefaultExecutionOrder(-1000)]
    public class TickStart : MonoBehaviour
    {
        public Action Tick;
        void FixedUpdate() { if (Tick != null) Tick(); }
    }

    /// <summary>Runs last in every physics tick (after the boats, hazards and RaceManager, before the physics step).</summary>
    [DefaultExecutionOrder(10000)]
    public class TickEnd : MonoBehaviour
    {
        public Action Tick;
        void FixedUpdate() { if (Tick != null) Tick(); }
    }

    /// <summary>
    /// What a boat touched in the last physics step. "aground" is a contact of the hull or keel collider
    /// with the island terrain (IslandManager's colliders: land and the shelving seabed round each
    /// island, down to 8 m; the open sea floor is deeper than any keel). Everything else it touches is a
    /// collision, named by what it is: another boat's id, "mark" (a course mark), "buoy" (any other
    /// mark: channel buoys, danger marks, a scenario's buoys), or "barrel", "motorboat", "whale",
    /// "rock", "object".
    /// </summary>
    public class BoatProbe : MonoBehaviour
    {
        public Func<Sailboat, string> BoatId;
        public Func<FloatingMark, bool> IsCourseMark;
        public bool pendingAground;
        public readonly HashSet<string> pending = new HashSet<string>();

        void OnCollisionEnter(Collision c) { Note(c.collider); }
        void OnCollisionStay(Collision c) { Note(c.collider); }

        public void Clear()
        {
            pendingAground = false;
            pending.Clear();
        }

        void Note(Collider col)
        {
            if (col == null) return;
            if (col.GetComponentInParent<IslandManager>() != null) { pendingAground = true; return; }
            pending.Add(Classify(col));
        }

        string Classify(Collider col)
        {
            Sailboat other = col.GetComponentInParent<Sailboat>();
            if (other != null)
            {
                string id = BoatId != null ? BoatId(other) : null;
                return id ?? "boat";
            }
            FloatingMark mark = col.GetComponentInParent<FloatingMark>();
            if (mark != null) return IsCourseMark != null && IsCourseMark(mark) ? "mark" : "buoy";
            if (col.GetComponentInParent<FloatingBarrel>() != null) return "barrel";
            if (col.GetComponentInParent<NpcBoat>() != null) return "motorboat";
            if (col.GetComponentInParent<Whale>() != null) return "whale";
            if (col.name.StartsWith("Rock", StringComparison.Ordinal)) return "rock";
            return "object";
        }
    }

    /// <summary>
    /// Off-screen cameras for render: "onboard" (in the cockpit looking over the bow, heeling with the
    /// boat), "chase" (behind and above, level), "chart" (straight down, north up, 150 m across).
    /// Rendering only draws: it never moves anything the simulation reads.
    /// </summary>
    public static class ProtocolCameras
    {
        public static readonly string[] Names = { "onboard", "chase", "chart" };
        static Camera s_cam;

        public static bool Available
        {
            get { return SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null; }
        }

        public static byte[] Render(SailboatEnv env, Sailboat boat, string camera, int width, int height, bool png)
        {
            if (s_cam == null)
            {
                var go = new GameObject("Protocol camera");
                UnityEngine.Object.DontDestroyOnLoad(go);
                s_cam = go.AddComponent<Camera>();
                s_cam.enabled = false;   // renders only when asked
            }
            Camera main = Camera.main;
            if (main != null) s_cam.CopyFrom(main);
            s_cam.enabled = false;
            s_cam.rect = new Rect(0f, 0f, 1f, 1f);
            s_cam.targetTexture = null;

            Vector3 p = boat.Body.position;
            Quaternion q = boat.Body.rotation;
            Vector3 fwd = q * Vector3.forward;
            fwd.y = 0f;
            fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward;
            switch (camera)
            {
                case "onboard":
                    s_cam.orthographic = false;
                    s_cam.fieldOfView = 70f;
                    s_cam.nearClipPlane = 0.1f;
                    s_cam.transform.SetPositionAndRotation(p + q * new Vector3(0f, 1.9f, -2.3f), q * Quaternion.Euler(6f, 0f, 0f));
                    break;
                case "chase":
                    s_cam.orthographic = false;
                    s_cam.fieldOfView = 60f;
                    s_cam.nearClipPlane = 0.3f;
                    Vector3 eye = p - fwd * 14f + Vector3.up * 5f;
                    s_cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(p + Vector3.up * 1.5f - eye, Vector3.up));
                    break;
                default:   // chart
                    s_cam.orthographic = true;
                    s_cam.orthographicSize = 75f;
                    s_cam.nearClipPlane = 1f;
                    s_cam.farClipPlane = 1000f;
                    s_cam.transform.SetPositionAndRotation(new Vector3(p.x, 400f, p.z), Quaternion.Euler(90f, 0f, 0f));
                    break;
            }
            Texture2D tex = env.CaptureFrame(width, height, s_cam);
            if (tex == null) return null;
            return png ? tex.EncodeToPNG() : tex.EncodeToJPG(90);
        }
    }
}
