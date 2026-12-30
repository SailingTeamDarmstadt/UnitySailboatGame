using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>
    /// A moored buoy or the anchored committee boat: rides the wave surface at a fixed (x, z),
    /// tilts with the water and is a solid kinematic obstacle. Touches by a boat are reported
    /// to the <see cref="RaceManager"/>.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class FloatingMark : MonoBehaviour
    {
        public string id;
        public MarkKind kind;
        public string label;
        public Vector2 anchor;          // world x, z
        public float tilt = 0.7f;       // 0 = always upright, 1 = follows the water normal fully
        public bool weathervane;        // turn the bow (local +Z) into the wind
        public bool standing;           // stands on the bottom (a pole): stays at mean water level, upright

        Rigidbody _rb;
        float _yaw;

        public Vector3 AnchorWorld { get { return new Vector3(anchor.x, 0f, anchor.y); } }

        void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _rb.isKinematic = true;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        void Start()
        {
            Settle(true);
        }

        void FixedUpdate()
        {
            Settle(false);
        }

        /// <summary>A new episode after SimTime went back to 0: placed (and turned to the wind) as at the start.</summary>
        public void ResetEpisode()
        {
            Settle(true);
        }

        void Settle(bool snap)
        {
            EnvironmentManager env = EnvironmentManager.Instance;
            Vector3 p = AnchorWorld;
            float h = 0f;
            Vector3 n = Vector3.up;
            if (standing)
            {
                if (snap) { transform.SetPositionAndRotation(p, Quaternion.Euler(0f, _yaw, 0f)); _rb.position = p; _rb.rotation = transform.rotation; }
                return;
            }
            if (env != null)
            {
                h = env.GetWaterHeight(p);
                n = env.GetWaterNormal(p);
                if (weathervane)
                {
                    Vector3 w = env.GetWind(p);
                    if (w.sqrMagnitude > 0.25f)
                    {
                        float from = Mathf.Atan2(-w.x, -w.z) * Mathf.Rad2Deg;
                        _yaw = snap ? from : Mathf.LerpAngle(_yaw, from, 0.01f);
                    }
                }
            }
            p.y = h;
            Quaternion rot = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, n), tilt)
                * Quaternion.Euler(0f, _yaw, 0f);
            if (snap)
            {
                transform.SetPositionAndRotation(p, rot);
                _rb.position = p;
                _rb.rotation = rot;
            }
            else
            {
                _rb.MovePosition(p);
                _rb.MoveRotation(rot);
            }
        }

        void OnCollisionEnter(Collision c)
        {
            if (RaceManager.Instance == null || c.rigidbody == null) return;
            Sailboat boat = c.rigidbody.GetComponent<Sailboat>();
            if (boat != null) RaceManager.Instance.ReportMarkTouch(boat, this);
        }
    }

    /// <summary>Builds mark GameObjects from primitives and small procedural meshes.</summary>
    public static class MarkBuilder
    {
        static readonly Dictionary<Color, Material> Materials = new Dictionary<Color, Material>();

        static readonly Color Yellow = new Color(1f, 0.82f, 0.05f);
        static readonly Color Orange = new Color(1f, 0.42f, 0.05f);
        static readonly Color Red = new Color(0.8f, 0.07f, 0.06f);
        static readonly Color Green = new Color(0.05f, 0.55f, 0.18f);
        static readonly Color Black = new Color(0.06f, 0.06f, 0.07f);
        static readonly Color White = new Color(0.94f, 0.94f, 0.95f);
        static readonly Color Grey = new Color(0.35f, 0.36f, 0.38f);
        static readonly Color Blue = new Color(0.08f, 0.2f, 0.65f);
        static readonly Color Wood = new Color(0.5f, 0.36f, 0.2f);

        public static FloatingMark Create(MarkSpec spec, Transform parent)
        {
            var root = new GameObject("Mark_" + spec.id);
            root.transform.SetParent(parent, false);
            root.transform.position = new Vector3(spec.x, 0f, spec.z);
            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            var mark = root.AddComponent<FloatingMark>();
            mark.id = spec.id;
            mark.kind = spec.kind;
            mark.label = spec.label;
            mark.anchor = new Vector2(spec.x, spec.z);

            Transform t = root.transform;
            Color lightColour;
            LightRhythm rhythm;
            bool lit = Lamps.OfMark(spec, Hash(spec.id + "/light"), out lightColour, out rhythm);
            float lampY = 0f;
            if (spec.look != null || spec.kind >= MarkKind.CardinalNorth)
            {
                BuoyLook look = BuoyLook.Of(spec);
                if (look != null)
                {
                    int lookSeed = Appearance.Current != null ? Appearance.Current.seed : 0;
                    lampY = BuoyBuilder.Build(root, look, (int)(Hash(spec.id) ^ (uint)lookSeed * 2654435761u), lit);
                    if (look.shape == BuoyShape.Pole) mark.standing = true;
                    else if (look.shape == BuoyShape.Spar || look.shape == BuoyShape.Pillar) mark.tilt = 0.5f;
                    else if (look.shape == BuoyShape.Float || look.shape == BuoyShape.MooringBall) mark.tilt = 1f;
                    // a turn of its own, so the painted numbers and flags do not all face the same way
                    float yaw = (Hash(spec.id + "/yaw") & 0xFFFF) / 65535f * 360f;
                    root.transform.GetChild(root.transform.childCount - 1).localRotation = Quaternion.Euler(0f, yaw, 0f);
                    if (lit) Light(t, spec.id, lampY, 0f, lightColour, rhythm);
                    return mark;
                }
            }
            switch (spec.kind)
            {
                case MarkKind.CourseMark:
                    Inflatable(t, Yellow, 1.9f, 2.6f, Red);
                    Capsule(root, 1.0f, 3.5f, 0.9f);
                    lampY = 4.8f;
                    break;
                case MarkKind.GateMark:
                    Inflatable(t, Orange, 1.7f, 2.4f, Yellow);
                    Capsule(root, 0.9f, 3.2f, 0.8f);
                    lampY = 4.6f;
                    break;
                case MarkKind.StartPin:
                    Prim(PrimitiveType.Cylinder, t, new Vector3(0f, 0.35f, 0f), new Vector3(1.3f, 0.65f, 1.3f), Orange);
                    SpherePrim(t, new Vector3(0f, 1.0f, 0f), new Vector3(1.3f, 0.9f, 1.3f), Orange);
                    Pole(t, 1.3f, 5.2f, Orange, new Vector2(1.1f, 0.75f));
                    Capsule(root, 0.75f, 2.6f, 0.6f);
                    lampY = 5.2f;
                    break;
                case MarkKind.CommitteeBoat:
                    CommitteeBoat(t);
                    var box = root.AddComponent<BoxCollider>();
                    box.center = new Vector3(0f, 0.6f, 0f);
                    box.size = new Vector3(3.2f, 2.4f, 10f);
                    mark.tilt = 0.35f;
                    mark.weathervane = true;
                    lampY = 7.1f;
                    break;
                case MarkKind.PortHand:
                    Prim(PrimitiveType.Cylinder, t, new Vector3(0f, 0.2f, 0f), new Vector3(1.6f, 0.5f, 1.6f), Red);
                    Prim(PrimitiveType.Cylinder, t, new Vector3(0f, 1.6f, 0f), new Vector3(0.9f, 1.0f, 0.9f), Red);
                    Prim(PrimitiveType.Cube, t, new Vector3(0f, 3.0f, 0f), new Vector3(0.5f, 0.6f, 0.5f), Red);
                    Capsule(root, 0.8f, 3.4f, 1.2f);
                    lampY = 3.3f;
                    break;
                case MarkKind.StarboardHand:
                    Prim(PrimitiveType.Cylinder, t, new Vector3(0f, 0.2f, 0f), new Vector3(1.6f, 0.5f, 1.6f), Green);
                    AddCone(t, new Vector3(0f, 0.6f, 0f), 0.6f, 2.2f, Green);
                    AddCone(t, new Vector3(0f, 2.9f, 0f), 0.3f, 0.55f, Green);
                    Capsule(root, 0.8f, 3.4f, 1.2f);
                    lampY = 3.4f;
                    break;
                case MarkKind.IsolatedDanger:
                    Prim(PrimitiveType.Cylinder, t, new Vector3(0f, 0.2f, 0f), new Vector3(1.6f, 0.5f, 1.6f), Black);
                    Prim(PrimitiveType.Cylinder, t, new Vector3(0f, 1.0f, 0f), new Vector3(0.8f, 0.4f, 0.8f), Black);
                    Prim(PrimitiveType.Cylinder, t, new Vector3(0f, 1.8f, 0f), new Vector3(0.8f, 0.4f, 0.8f), Red);
                    Prim(PrimitiveType.Cylinder, t, new Vector3(0f, 2.6f, 0f), new Vector3(0.8f, 0.4f, 0.8f), Black);
                    SpherePrim(t, new Vector3(0f, 3.45f, 0f), Vector3.one * 0.45f, Black);
                    SpherePrim(t, new Vector3(0f, 4.05f, 0f), Vector3.one * 0.45f, Black);
                    Capsule(root, 0.8f, 3.6f, 1.3f);
                    lampY = 4.27f;
                    break;
            }
            if (lit)
            {
                float z = spec.kind == MarkKind.CommitteeBoat ? 0.4f : 0f;      // its signal mast
                Prim(PrimitiveType.Cylinder, t, new Vector3(0f, lampY + 0.08f, z), new Vector3(0.14f, 0.1f, 0.14f), White);
                Light(t, spec.id, lampY + 0.1f, z, lightColour, rhythm);
            }
            return mark;
        }

        static void Light(Transform t, string id, float y, float z, Color colour, LightRhythm rhythm)
        {
            var l = new LampKit { phase = (Hash(id) & 0xFF) * 0.13f };
            l.Lamp(new Vector3(0f, y, z), colour, 0.9f, rhythm);
            l.Emit(t);
        }

        // Inflatable racing mark: tall cylinder with a rounded top, coloured band and a flag on a short pole.
        static void Inflatable(Transform t, Color body, float dia, float height, Color flag)
        {
            float bodyH = height - dia * 0.5f;
            Prim(PrimitiveType.Cylinder, t, new Vector3(0f, bodyH * 0.5f - 0.3f, 0f),
                new Vector3(dia, bodyH * 0.5f + 0.15f, dia), body);
            SpherePrim(t, new Vector3(0f, bodyH - 0.15f, 0f), new Vector3(dia, dia * 0.7f, dia), body);
            Prim(PrimitiveType.Cylinder, t, new Vector3(0f, bodyH * 0.55f, 0f),
                new Vector3(dia * 1.02f, 0.14f, dia * 1.02f), White);
            Pole(t, height - 0.2f, height + 2.2f, flag, new Vector2(0.9f, 0.6f));
        }

        static void Pole(Transform t, float fromY, float toY, Color flag, Vector2 flagSize)
        {
            float h = toY - fromY;
            Prim(PrimitiveType.Cylinder, t, new Vector3(0f, fromY + h * 0.5f, 0f), new Vector3(0.07f, h * 0.5f, 0.07f), Grey);
            Transform pivot = WindFlag.Pivot(t, new Vector3(0.04f, toY - 0.05f, 0f));
            Prim(PrimitiveType.Cube, pivot, new Vector3(flagSize.x * 0.5f, -flagSize.y * 0.5f, 0f),
                new Vector3(flagSize.x, flagSize.y, 0.03f), flag);
        }

        static void CommitteeBoat(Transform t)
        {
            // ~10 m motor launch, bow towards local +Z
            Prim(PrimitiveType.Cube, t, new Vector3(0f, 0.25f, -0.4f), new Vector3(3.0f, 1.3f, 8.4f), White);
            Prim(PrimitiveType.Cube, t, new Vector3(0f, 0.25f, 4.0f), new Vector3(2.1f, 1.3f, 2.1f), White,
                Quaternion.Euler(0f, 45f, 0f));
            Prim(PrimitiveType.Cube, t, new Vector3(0f, -0.3f, 0f), new Vector3(3.04f, 0.3f, 8.6f), Blue);
            Prim(PrimitiveType.Cube, t, new Vector3(0f, 0.93f, -0.4f), new Vector3(2.8f, 0.08f, 8.2f), Wood);
            Prim(PrimitiveType.Cube, t, new Vector3(0f, 1.9f, 0.8f), new Vector3(2.3f, 1.9f, 3.0f), White);
            Prim(PrimitiveType.Cube, t, new Vector3(0f, 2.2f, 2.32f), new Vector3(2.0f, 0.7f, 0.05f), Black);
            Prim(PrimitiveType.Cube, t, new Vector3(0f, 2.9f, 0.6f), new Vector3(2.5f, 0.1f, 3.6f), White);
            // signal mast with the orange line flag and the blue "on station" flag
            Prim(PrimitiveType.Cylinder, t, new Vector3(0f, 5.0f, 0.4f), new Vector3(0.1f, 2.1f, 0.1f), Grey);
            // the flags fly downwind from the mast (WindFlag), whichever way the boat lies
            Prim(PrimitiveType.Cube, WindFlag.Pivot(t, new Vector3(0.06f, 7.05f, 0.4f)), new Vector3(0.7f, -0.45f, 0f), new Vector3(1.4f, 0.9f, 0.03f), Orange);
            Prim(PrimitiveType.Cube, WindFlag.Pivot(t, new Vector3(0.06f, 5.75f, 0.4f)), new Vector3(0.55f, -0.375f, 0f), new Vector3(1.1f, 0.75f, 0.03f), Blue);
            Prim(PrimitiveType.Cube, t, new Vector3(0f, 6.0f, 0.4f), new Vector3(2.6f, 0.05f, 0.05f), Grey);
        }

        static void Capsule(GameObject root, float radius, float height, float centreY)
        {
            var c = root.AddComponent<CapsuleCollider>();
            c.radius = radius;
            c.height = height;
            c.center = new Vector3(0f, centreY, 0f);
        }

        static GameObject Prim(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Color col)
        {
            return Prim(type, parent, pos, scale, col, Quaternion.identity);
        }

        static GameObject Prim(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Color col, Quaternion rot)
        {
            var go = GameObject.CreatePrimitive(type);
            var c = go.GetComponent<Collider>();
            if (c != null) Object.Destroy(c);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            SetupRenderer(go.GetComponent<MeshRenderer>(), col);
            return go;
        }

        static uint Hash(string s)
        {
            unchecked
            {
                uint h = 2166136261u;
                foreach (char c in s ?? "") h = (h ^ c) * 16777619u;
                h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
                return h;
            }
        }

        static Mesh _sphere;

        /// <summary>A sphere like Unity's primitive (diameter 1), without the SphereCollider the primitive brings
        /// (stripped from player builds that never use one, which makes CreatePrimitive log errors).</summary>
        static void SpherePrim(Transform parent, Vector3 pos, Vector3 scale, Color col)
        {
            var go = new GameObject("Sphere");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = SphereMesh();
            SetupRenderer(go.AddComponent<MeshRenderer>(), col);
        }

        /// <summary>The unit sphere mesh (diameter 1) that SpherePrim uses; shared, do not modify.</summary>
        public static Mesh SphereMesh()
        {
            if (_sphere == null)
            {
                const int rings = 12, segs = 20;
                var v = new List<Vector3>();
                var tri = new List<int>();
                for (int j = 0; j <= rings; j++)
                {
                    float a = Mathf.PI * j / rings;
                    for (int i = 0; i <= segs; i++)
                    {
                        float b = 2f * Mathf.PI * i / segs;
                        v.Add(0.5f * new Vector3(Mathf.Sin(a) * Mathf.Cos(b), Mathf.Cos(a), Mathf.Sin(a) * Mathf.Sin(b)));
                    }
                }
                for (int j = 0; j < rings; j++)
                    for (int i = 0; i < segs; i++)
                    {
                        int k = j * (segs + 1) + i;
                        tri.Add(k); tri.Add(k + 1); tri.Add(k + segs + 2);
                        tri.Add(k); tri.Add(k + segs + 2); tri.Add(k + segs + 1);
                    }
                _sphere = new Mesh { name = "MarkSphere" };
                _sphere.SetVertices(v);
                var n = new List<Vector3>();
                foreach (Vector3 p in v) n.Add(p.normalized);
                _sphere.SetNormals(n);
                _sphere.SetTriangles(tri, 0);
                _sphere.RecalculateBounds();
            }
            return _sphere;
        }

        static void AddCone(Transform parent, Vector3 basePos, float radius, float height, Color col)
        {
            const int sides = 16;
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var tris = new List<int>();
            for (int s = 0; s < sides; s++)
            {
                float a0 = Mathf.PI * 2f * s / sides;
                float a1 = Mathf.PI * 2f * (s + 1) / sides;
                float am = 0.5f * (a0 + a1);
                int i = verts.Count;
                verts.Add(new Vector3(Mathf.Cos(a0) * radius, 0f, Mathf.Sin(a0) * radius));
                verts.Add(new Vector3(0f, height, 0f));
                verts.Add(new Vector3(Mathf.Cos(a1) * radius, 0f, Mathf.Sin(a1) * radius));
                norms.Add(new Vector3(Mathf.Cos(a0) * height, radius, Mathf.Sin(a0) * height).normalized);
                norms.Add(new Vector3(Mathf.Cos(am) * height, radius, Mathf.Sin(am) * height).normalized);
                norms.Add(new Vector3(Mathf.Cos(a1) * height, radius, Mathf.Sin(a1) * height).normalized);
                // clockwise seen from outside
                tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
                // base cap
                int b = verts.Count;
                verts.Add(Vector3.zero);
                verts.Add(new Vector3(Mathf.Cos(a0) * radius, 0f, Mathf.Sin(a0) * radius));
                verts.Add(new Vector3(Mathf.Cos(a1) * radius, 0f, Mathf.Sin(a1) * radius));
                norms.Add(Vector3.down); norms.Add(Vector3.down); norms.Add(Vector3.down);
                tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
            }
            var m = new Mesh();
            m.name = "MarkCone";
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();

            var go = new GameObject("Cone");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = basePos;
            go.AddComponent<MeshFilter>().sharedMesh = m;
            SetupRenderer(go.AddComponent<MeshRenderer>(), col);
        }

        static void SetupRenderer(MeshRenderer mr, Color col)
        {
            if (mr == null) return;
            mr.sharedMaterial = GetMaterial(col);
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        static Material GetMaterial(Color col)
        {
            Material m;
            if (Materials.TryGetValue(col, out m) && m != null) return m;
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Legacy Shaders/Diffuse");
            m = new Material(shader);
            m.color = col;
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.35f);
            Materials[col] = m;
            return m;
        }
    }
}
