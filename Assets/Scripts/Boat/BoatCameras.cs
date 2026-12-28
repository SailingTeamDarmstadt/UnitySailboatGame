using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// Where the cameras mounted on (or trailing) a boat sit, in one place for every user: the protocol's
    /// render and the video recorder. Mounted cameras move with the hull, heel and pitch included.
    ///
    ///   onboard   in the cockpit at the helmsman's eye, looking over the bow (the mainsail fills much of the view)
    ///   bow       at the stem head, ahead of the forestay, looking ahead over the water (no rigging in view)
    ///   masthead  at the top of the mast, looking forward and down (the bow at the bottom, the horizon near the top)
    ///   chase     behind and above, level (follows the heading, not the heel)
    /// </summary>
    public static class BoatCameras
    {
        public struct Pose
        {
            public Vector3 position;
            public Quaternion rotation;
            public float fieldOfView;      // vertical, deg
            public float nearClip;         // m
        }

        public static readonly string[] Names = { "onboard", "bow", "masthead", "chase" };

        public static bool IsKnown(string camera) { return System.Array.IndexOf(Names, camera) >= 0; }

        /// <summary>The pose of the named camera on a boat at (position, rotation); false for an unknown name.</summary>
        public static bool Get(string camera, Vector3 p, Quaternion q, out Pose pose)
        {
            pose = new Pose();
            switch (camera)
            {
                case "onboard":
                    pose.position = p + q * new Vector3(0f, 1.9f, -2.3f);
                    pose.rotation = q * Quaternion.Euler(6f, 0f, 0f);
                    pose.fieldOfView = 70f;
                    pose.nearClip = 0.1f;
                    return true;
                case "bow":
                {
                    // at the stem head, ahead of the forestay's fitting (0.98 x half length), so the stay is behind it
                    float z = HullShape.HalfLength - 0.02f;
                    float y = HullShape.SheerY(HullShape.T(z)) + 0.4f;
                    pose.position = p + q * new Vector3(0f, y, z);
                    pose.rotation = q * Quaternion.Euler(8f, 0f, 0f);
                    pose.fieldOfView = 70f;
                    pose.nearClip = 0.05f;
                    return true;
                }
                case "masthead":
                    pose.position = p + q * new Vector3(0f, BoatGeometry.MastTopY + 0.25f, BoatGeometry.MastZ + 0.15f);
                    pose.rotation = q * Quaternion.Euler(35f, 0f, 0f);   // the bow at the bottom, the horizon near the top
                    pose.fieldOfView = 90f;
                    pose.nearClip = 0.05f;
                    return true;
                case "chase":
                {
                    Vector3 fwd = q * Vector3.forward;
                    fwd.y = 0f;
                    fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward;
                    Vector3 eye = p - fwd * 14f + Vector3.up * 5f;
                    pose.position = eye;
                    pose.rotation = Quaternion.LookRotation(p + Vector3.up * 1.5f - eye, Vector3.up);
                    pose.fieldOfView = 60f;
                    pose.nearClip = 0.3f;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Puts a perspective camera at the named pose.</summary>
        public static bool Apply(Camera cam, string camera, Vector3 p, Quaternion q)
        {
            Pose pose;
            if (!Get(camera, p, q, out pose)) return false;
            cam.orthographic = false;
            cam.fieldOfView = pose.fieldOfView;
            cam.nearClipPlane = pose.nearClip;
            cam.transform.SetPositionAndRotation(pose.position, pose.rotation);
            return true;
        }
    }
}
