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
            Material deckMat = MakeMaterial(new Color(0.86f, 0.84f, 0.78f), 0.15f);
            Material cockpitMat = MakeMaterial(new Color(0.55f, 0.40f, 0.25f), 0.2f);
            Material metal = MakeMaterial(new Color(0.75f, 0.77f, 0.80f), 0.75f);
            Material darkMat = MakeMaterial(new Color(0.12f, 0.12f, 0.15f), 0.3f);
            Material woodMat = MakeMaterial(new Color(0.55f, 0.35f, 0.18f), 0.4f);
            Material sailMat = MakeMaterial(livery.sail, 0.1f);
            Material rigging = MakeMaterial(new Color(0.2f, 0.2f, 0.22f), 0.5f);

            var visuals = new GameObject("Visuals").transform;
            visuals.SetParent(root.transform, false);

            // ---- hull + deck
            MeshObject("Hull", visuals, HullMeshBuilder.BuildHull(),
                new[] { bottomPaint, stripe, hullWhite, hullWhite });
            MeshObject("Deck", visuals, HullMeshBuilder.BuildDeck(), new[] { deckMat });

            float tCabin = HullShape.T(0.6f);
            float cabinDeck = HullShape.SheerY(tCabin);
            Prim(PrimitiveType.Cube, "Cabin", visuals, new Vector3(0f, cabinDeck + 0.12f, 0.6f),
                new Vector3(1.3f, 0.32f, 1.9f), Quaternion.identity, hullWhite);
            Prim(PrimitiveType.Cube, "CabinWindows", visuals, new Vector3(0f, cabinDeck + 0.17f, 0.6f),
                new Vector3(1.32f, 0.08f, 1.2f), Quaternion.identity, darkMat);
            float tCockpit = HullShape.T(-1.9f);
            float cockpitDeck = HullShape.SheerY(tCockpit);
            Prim(PrimitiveType.Cube, "CockpitSole", visuals, new Vector3(0f, cockpitDeck + 0.03f, -1.9f),
                new Vector3(1.2f, 0.03f, 2.2f), Quaternion.identity, cockpitMat);
            Prim(PrimitiveType.Cube, "CoamingPort", visuals, new Vector3(-0.63f, cockpitDeck + 0.1f, -1.85f),
                new Vector3(0.05f, 0.18f, 2.3f), Quaternion.identity, deckMat);
            Prim(PrimitiveType.Cube, "CoamingStbd", visuals, new Vector3(0.63f, cockpitDeck + 0.1f, -1.85f),
                new Vector3(0.05f, 0.18f, 2.3f), Quaternion.identity, deckMat);

            // ---- keel fin + bulb
            float keelHeight = BoatGeometry.KeelTopY - BoatGeometry.KeelTipY;
            Prim(PrimitiveType.Cube, "Keel", visuals,
                new Vector3(0f, (BoatGeometry.KeelTopY + BoatGeometry.KeelTipY) * 0.5f, BoatGeometry.KeelZ),
                new Vector3(0.12f, keelHeight, BoatGeometry.KeelChord), Quaternion.identity, darkMat);
            Prim(PrimitiveType.Capsule, "KeelBulb", visuals,
                new Vector3(0f, BoatGeometry.KeelTipY, BoatGeometry.KeelZ - 0.1f),
                new Vector3(0.3f, 0.65f, 0.3f), Quaternion.Euler(90f, 0f, 0f), darkMat);

            // ---- rudder on a pivot (Sailboat rotates it about local Y)
            var rudderPivot = new GameObject("RudderPivot").transform;
            rudderPivot.SetParent(visuals, false);
            rudderPivot.localPosition = BoatGeometry.RudderPivot;
            float rudderTop = 0.02f;
            float rudderBottom = BoatGeometry.RudderBottomY - BoatGeometry.RudderPivot.y;
            Prim(PrimitiveType.Cube, "RudderBlade", rudderPivot,
                new Vector3(0f, (rudderTop + rudderBottom) * 0.5f, -0.1f),
                new Vector3(0.05f, rudderTop - rudderBottom, BoatGeometry.RudderChord), Quaternion.identity, darkMat);
            // Tiller points forward from the rudder head (swings to port when the rudder turns the boat to starboard).
            Prim(PrimitiveType.Cube, "Tiller", rudderPivot, new Vector3(0f, 0.05f, 0.6f),
                new Vector3(0.05f, 0.05f, 1.2f), Quaternion.identity, woodMat);

            // ---- mast + rigging
            float mastZ = BoatGeometry.MastZ;
            float mastBase = HullShape.SheerY(HullShape.T(mastZ)) + 0.05f;
            float mastLen = BoatGeometry.MastTopY - mastBase;
            Prim(PrimitiveType.Cylinder, "Mast", visuals, new Vector3(0f, mastBase + mastLen * 0.5f, mastZ),
                new Vector3(0.11f, mastLen * 0.5f, 0.11f), Quaternion.identity, metal);

            Vector3 mastTop = new Vector3(0f, BoatGeometry.MastTopY - 0.1f, mastZ);
            Vector3 hounds = new Vector3(0f, BoatGeometry.MastTopY - 1.6f, mastZ);
            float tBow = 0.98f;
            Vector3 stem = new Vector3(0f, HullShape.SheerY(tBow), tBow * HullShape.HalfLength);
            Vector3 transomTop = new Vector3(0f, HullShape.SheerY(-1f), -HullShape.HalfLength + 0.05f);
            float tChain = HullShape.T(mastZ - 0.1f);
            float chainHalf = HullShape.HalfBeam(tChain) - 0.05f;
            float chainY = HullShape.SheerY(tChain);
            Line("Forestay", visuals, stem, hounds, 0.012f, rigging);
            Line("Backstay", visuals, transomTop, mastTop, 0.012f, rigging);
            Line("ShroudStbd", visuals, new Vector3(chainHalf, chainY, mastZ - 0.1f), hounds, 0.012f, rigging);
            Line("ShroudPort", visuals, new Vector3(-chainHalf, chainY, mastZ - 0.1f), hounds, 0.012f, rigging);

            // ---- lights: the three-colour lantern a sailing boat under 20 m may carry at the masthead (KVR rule 25 b)
            var lamps = new LampKit();
            Vector3 lantern = new Vector3(0f, BoatGeometry.MastTopY + 0.08f, mastZ);
            Prim(PrimitiveType.Cylinder, "Lantern", visuals, lantern, new Vector3(0.1f, 0.07f, 0.1f), Quaternion.identity, darkMat);
            lamps.Sector(lantern, Lamps.Green, 0.6f, 56.25f, 112.5f);
            lamps.Sector(lantern, Lamps.Red, 0.6f, -56.25f, 112.5f);
            lamps.Sector(lantern, Lamps.White, 0.6f, 180f, 135f);
            lamps.Emit(visuals);

            // ---- boom pivot at the gooseneck with boom + mainsail (Sailboat rotates it about local Y)
            var boomPivot = new GameObject("BoomPivot").transform;
            boomPivot.SetParent(visuals, false);
            boomPivot.localPosition = BoatGeometry.Gooseneck;
            float foot = BoatGeometry.FootLength;
            Prim(PrimitiveType.Cylinder, "Boom", boomPivot, new Vector3(0f, 0f, -foot * 0.5f),
                new Vector3(0.08f, foot * 0.5f, 0.08f), Quaternion.Euler(90f, 0f, 0f), metal);

            var sail = new GameObject("Mainsail").transform;
            sail.SetParent(boomPivot, false);
            sail.localPosition = Vector3.zero;
            var sailMf = sail.gameObject.AddComponent<MeshFilter>();
            sailMf.sharedMesh = HullMeshBuilder.BuildSail(BoatGeometry.LuffLength, foot);
            var sailMr = sail.gameObject.AddComponent<MeshRenderer>();
            sailMr.sharedMaterial = sailMat;

            // ---- simulation component
            var boat = root.AddComponent<Sailboat>();
            boat.boomPivot = boomPivot;
            boat.rudderPivot = rudderPivot;
            boat.sailVisual = sail;
            boat.ApplyMassProperties();
            boat.ResetState(position, headingDeg);

            // ---- visual wake (stern foam + bow waves)
            root.AddComponent<BoatWake>();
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

        /// <summary>Thin cylinder between two points in parent space.</summary>
        static GameObject Line(string name, Transform parent, Vector3 from, Vector3 to, float radius, Material mat)
        {
            Vector3 d = to - from;
            float len = d.magnitude;
            Quaternion rot = len > 1e-4f ? Quaternion.FromToRotation(Vector3.up, d / len) : Quaternion.identity;
            return Prim(PrimitiveType.Cylinder, name, parent, (from + to) * 0.5f,
                new Vector3(radius * 2f, len * 0.5f, radius * 2f), rot, mat);
        }
    }
}
