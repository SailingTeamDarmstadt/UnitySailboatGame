using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// Dashed curved arrow floating on the water around a course mark, showing which way to go round
    /// it: it sweeps round the outside of the turn, from abeam the mark on the incoming leg to abeam
    /// on the outgoing leg, in the sailing direction (counter-clockwise seen from above for a mark left
    /// to port, clockwise for starboard). Yellow, like the course marks. Vertices follow the waves.
    /// </summary>
    public class RoundingMarker : MonoBehaviour
    {
        public float radius = 11f;        // m from the mark to the middle of the arrow
        public float width = 1.4f;        // m, dash width
        public float lift = 0.12f;        // m above the water surface
        public float leadInDeg = 25f;     // arc starts this far before abeam on the incoming leg
        public float dashDeg = 14f;
        public float gapDeg = 7f;
        public float headLength = 3.2f;   // m
        public float headWidth = 3.4f;    // m

        static Material s_material;

        Mesh _mesh;
        readonly List<Vector2> _xz = new List<Vector2>();     // vertex positions on the water plane
        Vector3[] _verts;

        public static Color ArrowColor { get { return new Color(1f, 0.85f, 0.1f, 0.9f); } }

        /// <param name="mark">mark position (x, z)</param>
        /// <param name="inDir">unit direction of the incoming leg</param>
        /// <param name="outDir">unit direction of the outgoing leg</param>
        /// <param name="port">true: leave to port (counter-clockwise seen from above)</param>
        public static RoundingMarker Create(Vector2 mark, Vector2 inDir, Vector2 outDir, bool port, Transform parent)
        {
            var go = new GameObject("Rounding arrow");
            go.transform.SetParent(parent, false);
            go.transform.position = Vector3.zero;
            go.transform.rotation = Quaternion.identity;
            var m = go.AddComponent<RoundingMarker>();
            m.Build(mark, inDir, outDir, port);
            return m;
        }

        void Build(Vector2 mark, Vector2 inDir, Vector2 outDir, bool port)
        {
            // the boat is on this side of the mark while passing it: starboard of the mark's line for a port rounding
            Vector2 sideIn = port ? RaceManager.RightOf(inDir) : -RaceManager.RightOf(inDir);
            Vector2 sideOut = port ? RaceManager.RightOf(outDir) : -RaceManager.RightOf(outDir);
            float a0 = Mathf.Atan2(sideIn.y, sideIn.x) * Mathf.Rad2Deg;     // counter-clockwise from +x, seen from above
            float a1 = Mathf.Atan2(sideOut.y, sideOut.x) * Mathf.Rad2Deg;
            float dir = port ? 1f : -1f;
            float sweep = Mathf.Repeat((a1 - a0) * dir, 360f);
            if (sweep < 60f) sweep = 60f;            // (nearly) straight past the mark: still show a short arc
            float start = a0 - dir * leadInDeg;
            float total = sweep + leadInDeg;

            Color col = ArrowColor;
            var colors = new List<Color>();
            var tris = new List<int>();

            // dashes, leaving room for the head at the end
            float headDeg = headLength / radius * Mathf.Rad2Deg;
            float dashEnd = total - headDeg;
            for (float s = 0f; s < dashEnd; s += dashDeg + gapDeg)
            {
                float e = Mathf.Min(s + dashDeg, dashEnd);
                const int steps = 4;
                int baseIndex = _xz.Count;
                for (int k = 0; k <= steps; k++)
                {
                    float ang = (start + dir * Mathf.Lerp(s, e, k / (float)steps)) * Mathf.Deg2Rad;
                    Vector2 radial = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                    _xz.Add(mark + radial * (radius - width * 0.5f));
                    _xz.Add(mark + radial * (radius + width * 0.5f));
                    colors.Add(col);
                    colors.Add(col);
                }
                for (int k = 0; k < steps; k++)
                {
                    int i0 = baseIndex + 2 * k;
                    tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2);
                    tris.Add(i0 + 1); tris.Add(i0 + 3); tris.Add(i0 + 2);
                }
            }

            // arrow head, its base where the dashes end, pointing along the arc
            float endAng = (start + dir * dashEnd) * Mathf.Deg2Rad;
            Vector2 r = new Vector2(Mathf.Cos(endAng), Mathf.Sin(endAng));
            Vector2 tangent = dir * new Vector2(-r.y, r.x);
            Vector2 c = mark + r * radius;
            int h = _xz.Count;
            _xz.Add(c - r * (headWidth * 0.5f));
            _xz.Add(c + r * (headWidth * 0.5f));
            _xz.Add(c + tangent * headLength);
            colors.Add(col); colors.Add(col); colors.Add(col);
            tris.Add(h); tris.Add(h + 1); tris.Add(h + 2);

            _verts = new Vector3[_xz.Count];
            UpdateHeights();
            _mesh = new Mesh { name = "RoundingArrow" };
            _mesh.vertices = _verts;
            _mesh.colors = colors.ToArray();
            _mesh.triangles = tris.ToArray();
            _mesh.bounds = new Bounds(new Vector3(mark.x, 0f, mark.y), new Vector3(2f * (radius + headLength), 20f, 2f * (radius + headLength)));

            gameObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
            var mr = gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial = SharedMaterial();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        static Material SharedMaterial()
        {
            if (s_material != null) return s_material;
            Shader sh = Shader.Find("SailSim/Marker");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            s_material = new Material(sh) { name = "SailSimMarker" };
            return s_material;
        }

        void LateUpdate()
        {
            if (_mesh == null) return;
            UpdateHeights();
            _mesh.vertices = _verts;
        }

        void UpdateHeights()
        {
            EnvironmentManager env = EnvironmentManager.Instance;
            for (int i = 0; i < _xz.Count; i++)
            {
                Vector2 p = _xz[i];
                float y = env != null ? env.GetWaterHeight(new Vector3(p.x, 0f, p.y)) : 0f;
                _verts[i] = new Vector3(p.x, y + lift, p.y);
            }
        }

        void OnDestroy()
        {
            if (_mesh != null) Destroy(_mesh);
        }
    }
}
