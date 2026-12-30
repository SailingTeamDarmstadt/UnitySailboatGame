using UnityEngine;

namespace SailSim
{
    /// <summary>Builds the complete sailboat at runtime from procedural meshes and primitives (no assets).</summary>
    public static class BoatFactory
    {
        public static Sailboat Create(Vector3 position, float headingDeg)
        {
            return Create(position, headingDeg, null);
        }

        /// <summary>Same boat in a given paint scheme (null = <see cref="BoatLivery.Classic"/>).</summary>
        public static Sailboat Create(Vector3 position, float headingDeg, BoatLivery livery)
        {
            if (livery == null) livery = BoatLivery.Classic();
            var root = new GameObject("Sailboat");
            root.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, headingDeg, 0f));

            var rb = root.AddComponent<Rigidbody>();
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.Discrete;

            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.2f, -0.05f);
            col.size = new Vector3(2.3f, 1.1f, 6.4f);

            // Keel fin, so the boat grounds in the shallows before the hull reaches the beach.
            var keelCol = root.AddComponent<BoxCollider>();
            float keelColHeight = BoatGeometry.KeelTopY - BoatGeometry.KeelTipY;
            keelCol.center = new Vector3(0f, BoatGeometry.KeelTipY + keelColHeight * 0.5f, BoatGeometry.KeelZ);
            keelCol.size = new Vector3(0.12f, keelColHeight, BoatGeometry.KeelChord);

            // ---- materials
            Material hullWhite = MakeMaterial(livery.hull, 0.6f);
            Material bottomPaint = MakeMaterial(new Color(0.55f, 0.08f, 0.08f), 0.2f);
            Material stripe = MakeMaterial(livery.stripe, 0.5f);
            Material darkMat = MakeMaterial(new Color(0.12f, 0.12f, 0.15f), 0.3f);
            Material sailMat = MakeMaterial(livery.sail, 0.1f);
            Material sailTrim = MakeMaterial(new Color(0.84f * livery.sail.r, 0.84f * livery.sail.g, 0.84f * livery.sail.b), 0.1f);

            var visuals = new GameObject("Visuals").transform;
            visuals.SetParent(root.transform, false);

            // ---- hull; deck, cockpit, coachroof, fin, mast and standing rigging in one mesh
            MeshObject("Hull", visuals, HullMeshBuilder.BuildHull(),
                new[] { bottomPaint, stripe, hullWhite, hullWhite });
            BoatModels.SailboatFittings(visuals, livery);

            // ---- rudder on a pivot (Sailboat rotates it about local Y)
            var rudderPivot = new GameObject("RudderPivot").transform;
            rudderPivot.SetParent(visuals, false);
            rudderPivot.localPosition = BoatGeometry.RudderPivot;
            BoatModels.Rudder(rudderPivot);

            // ---- lights: the three-colour lantern a sailing boat under 20 m may carry at the masthead (KVR rule 25 b)
            var lamps = new LampKit();
            Vector3 lantern = new Vector3(0f, BoatGeometry.MastTopY + 0.08f, BoatGeometry.MastZ);
            Prim(PrimitiveType.Cylinder, "Lantern", visuals, lantern, new Vector3(0.1f, 0.07f, 0.1f), Quaternion.identity, darkMat);
            lamps.Sector(lantern, Lamps.Green, 0.6f, 56.25f, 112.5f);
            lamps.Sector(lantern, Lamps.Red, 0.6f, -56.25f, 112.5f);
            lamps.Sector(lantern, Lamps.White, 0.6f, 180f, 135f);
            lamps.Emit(visuals);

            // ---- boom pivot at the gooseneck with boom + mainsail (Sailboat rotates it about local Y)
            var boomPivot = new GameObject("BoomPivot").transform;
            boomPivot.SetParent(visuals, false);
            boomPivot.localPosition = BoatGeometry.Gooseneck;
            BoatModels.Boom(boomPivot, visuals);

            var sail = new GameObject("Mainsail").transform;
            sail.SetParent(boomPivot, false);
            sail.localPosition = Vector3.zero;
            var sailMf = sail.gameObject.AddComponent<MeshFilter>();
            sailMf.sharedMesh = HullMeshBuilder.BuildSail(BoatGeometry.LuffLength, BoatGeometry.FootLength);
            var sailMr = sail.gameObject.AddComponent<MeshRenderer>();
            sailMr.sharedMaterials = new[] { sailMat, sailTrim };

            // ---- simulation component
            var boat = root.AddComponent<Sailboat>();
            boat.boomPivot = boomPivot;
            boat.rudderPivot = rudderPivot;
            boat.sailVisual = sail;
            BoatModels.MastheadVane(visuals, boat);
            boat.ApplyMassProperties();
            boat.ResetState(position, headingDeg);

            // ---- the waves it makes
            var wake = root.AddComponent<BoatWake>();
            wake.length = 6f;
            wake.displacement = boat.mass / 1000f;
            boat.SetWake(wake);
            return boat;
        }

        // ------------------------------------------------------------------ helpers

        static Material MakeMaterial(Color color, float gloss)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Legacy Shaders/Diffuse");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            Material m = shader != null ? new Material(shader) : new Material(Shader.Find("Hidden/InternalErrorShader"));
            m.color = color;
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
            return m;
        }

        static GameObject MeshObject(string name, Transform parent, Mesh mesh, Material[] mats)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = mats;
            return go;
        }

        static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 localPos,
                               Vector3 localScale, Quaternion localRot, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var c = go.GetComponent<Collider>();
            if (c != null) Object.DestroyImmediate(c); // visuals only; physics shape is the root BoxCollider
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }
    }
}
