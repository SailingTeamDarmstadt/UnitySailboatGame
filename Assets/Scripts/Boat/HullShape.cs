using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// Analytic hull shape shared by the buoyancy sampler (Sailboat) and the visual mesh (HullMeshBuilder).
    /// Boat-local space: origin on the design waterline at midships, +Z forward, +X starboard, +Y up.
    /// t = z / HalfLength in [-1 (transom), 1 (stem)].
    /// </summary>
    public static class HullShape
    {
        public const float Length = 6.5f;
        public const float HalfLength = Length * 0.5f;
        public const float MaxHalfBeam = 1.2f;      // 2.4 m beam at the sheer
        public const float CanoeDraft = 0.36f;      // canoe body depth below waterline at midships
        public const float SectionExponent = 2.2f;  // superellipse exponent of the cross sections

        public static float T(float z)
        {
            return Mathf.Clamp(z / HalfLength, -1f, 1f);
        }

        /// <summary>Half beam at the sheer line for station t.</summary>
        public static float HalfBeam(float t)
        {
            if (t >= 0f)
                return MaxHalfBeam * Mathf.Max(0f, 1f - Mathf.Pow(t, 1.8f)); // fine, pointed bow
            return MaxHalfBeam * (1f - 0.32f * t * t);                       // wide transom
        }

        /// <summary>Height of the sheer (deck edge) at station t.</summary>
        public static float SheerY(float t)
        {
            if (t >= 0f) return 0.62f + 0.20f * t * t;
            return 0.62f + 0.06f * t * t;
        }

        /// <summary>Height of the canoe body bottom (keel line, without fin) at station t.</summary>
        public static float BottomY(float t)
        {
            if (t >= 0f) return Mathf.Lerp(-CanoeDraft, 0.12f, Mathf.Pow(t, 1.6f));
            float a = -t;
            return Mathf.Lerp(-CanoeDraft, -0.03f, a * a);
        }

        /// <summary>Normalised section half-width (0 at keel, 1 at sheer) for s = 0..1 from bottom to sheer.</summary>
        public static float SectionWidth(float s)
        {
            s = Mathf.Clamp01(s);
            float n = SectionExponent;
            return Mathf.Pow(Mathf.Max(0f, 1f - Mathf.Pow(1f - s, n)), 1f / n);
        }

        /// <summary>Half width of the hull at station t and height y, or -1 if y is outside the hull's vertical extent.</summary>
        public static float HalfWidthAt(float t, float y)
        {
            float b = BottomY(t);
            float h = SheerY(t);
            if (y < b || y > h) return -1f;
            float s = (y - b) / Mathf.Max(1e-4f, h - b);
            return HalfBeam(t) * SectionWidth(s);
        }

        public static bool Contains(Vector3 p)
        {
            if (p.z < -HalfLength || p.z > HalfLength) return false;
            float w = HalfWidthAt(T(p.z), p.y);
            return w > 0f && Mathf.Abs(p.x) <= w;
        }

        public static float MinY { get { return -CanoeDraft; } }
        public static float MaxY { get { return SheerY(1f); } }
    }

    /// <summary>Rig and appendage geometry shared by Sailboat (physics) and BoatFactory (visuals).</summary>
    public static class BoatGeometry
    {
        public const float MastZ = 1.1f;
        public const float GooseneckY = 1.5f;
        public const float MastTopY = 8.5f;
        public const float LuffLength = 6.8f;
        public const float FootLength = 3.2f;

        public const float KeelZ = 0.85f;        // centre of the fin chord
        public const float KeelTopY = -0.2f;     // fin root (inside the canoe body)
        public const float KeelTipY = -1.3f;
        public const float KeelChord = 0.75f;

        public static readonly Vector3 RudderPivot = new Vector3(0f, 0.7f, -3.32f);
        public const float RudderBottomY = -1.05f;
        public const float RudderChord = 0.34f;

        public static Vector3 Gooseneck { get { return new Vector3(0f, GooseneckY, MastZ); } }
    }
}
