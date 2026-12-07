using System;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// Lift / drag coefficients of a foil (sail, keel, rudder) over the full -180..180 deg range of angle of attack.
    /// Attached flow: CL = clMax * sin(90deg * a / stall) up to the stall angle, then a smooth blend into
    /// flat-plate behaviour (CL = plateLift * sin(2a), CD = plateDrag * sin^2(a)). CL is odd in alpha.
    /// </summary>
    [Serializable]
    public class FoilProfile
    {
        public float clMax = 1.2f;
        public float stallAngleDeg = 18f;
        public float stallBlendDeg = 12f;
        public float cd0 = 0.02f;
        public float inducedDragK = 0.1f;
        public float plateLift = 1f;
        public float plateDrag = 1.6f;

        public FoilProfile() { }

        public FoilProfile(float clMax, float stallAngleDeg, float stallBlendDeg, float cd0,
                           float inducedDragK, float plateLift, float plateDrag)
        {
            this.clMax = clMax;
            this.stallAngleDeg = stallAngleDeg;
            this.stallBlendDeg = stallBlendDeg;
            this.cd0 = cd0;
            this.inducedDragK = inducedDragK;
            this.plateLift = plateLift;
            this.plateDrag = plateDrag;
        }

        public void Evaluate(float alphaDeg, out float cl, out float cd)
        {
            if (float.IsNaN(alphaDeg)) { cl = 0f; cd = cd0; return; }
            float a = Mathf.Min(Mathf.Abs(alphaDeg), 180f);
            float sign = alphaDeg < 0f ? -1f : 1f;
            float stall = Mathf.Max(1f, stallAngleDeg);

            float plateCl = plateLift * Mathf.Sin(2f * a * Mathf.Deg2Rad); // negative for a > 90 (reversed flow)
            float clAbs;
            if (a <= stall)
            {
                clAbs = clMax * Mathf.Sin(0.5f * Mathf.PI * a / stall);
            }
            else
            {
                float t = Mathf.Clamp01((a - stall) / Mathf.Max(0.01f, stallBlendDeg));
                t = t * t * (3f - 2f * t);
                clAbs = Mathf.Lerp(clMax, plateCl, t);
            }
            cl = sign * clAbs;

            float sinA = Mathf.Sin(a * Mathf.Deg2Rad);
            float cdAttached = cd0 + inducedDragK * clAbs * clAbs;
            float cdPlate = cd0 + plateDrag * sinA * sinA;
            cd = Mathf.Max(cdAttached, cdPlate);
        }

        /// <summary>
        /// Aerodynamic / hydrodynamic force on a foil.
        /// flowVelocity: velocity of the fluid relative to the foil (world).
        /// chord: direction from leading edge to trailing edge (world).
        /// span: unit span axis (world). Only the flow component perpendicular to the span is used.
        /// alphaDeg: signed angle from chord to flow about the span axis.
        /// Lift is perpendicular to the flow, drag is along the flow.
        /// </summary>
        public static Vector3 ComputeForce(Vector3 flowVelocity, Vector3 chord, Vector3 span, float area,
                                           float density, FoilProfile profile, out float alphaDeg)
        {
            alphaDeg = 0f;
            Vector3 v = flowVelocity - span * Vector3.Dot(flowVelocity, span);
            float speed = v.magnitude;
            if (speed < 1e-3f || profile == null) return Vector3.zero;
            Vector3 vHat = v / speed;

            Vector3 c = chord - span * Vector3.Dot(chord, span);
            if (c.sqrMagnitude < 1e-8f) return Vector3.zero;
            c.Normalize();

            alphaDeg = Mathf.Atan2(Vector3.Dot(Vector3.Cross(vHat, c), span), Vector3.Dot(c, vHat)) * Mathf.Rad2Deg;

            float cl, cd;
            profile.Evaluate(alphaDeg, out cl, out cd);
            float q = 0.5f * density * speed * speed;
            Vector3 liftDir = Vector3.Cross(vHat, span);
            return q * area * (cl * liftDir + cd * vHat);
        }
    }
}
