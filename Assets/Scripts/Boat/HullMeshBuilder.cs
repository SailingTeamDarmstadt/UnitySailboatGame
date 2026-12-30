using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>Procedural meshes for the boat (hull, sail). Triangles are oriented so normals face outward.</summary>
    public static class HullMeshBuilder
    {
        public const int SubmeshBottom = 0;
        public const int SubmeshStripe = 1;
        public const int SubmeshTopsides = 2;
        public const int SubmeshTransom = 3;

        const float BottomPaintTop = 0.05f;
        const float StripeTop = 0.13f;
        const float DeckCrown = 0.06f;

        /// <summary>Hull skin with 4 submeshes: bottom paint, boot stripe, topsides, transom.</summary>
        public static Mesh BuildHull(int stations = 34, int below = 6, int above = 6)
        {
            int K = below + 1 + above;          // segments per side
            int ring = 2 * K + 1;               // vertices per station (starboard sheer -> keel -> port sheer)
            var verts = new List<Vector3>();
            var tris = new List<int>[4];
            for (int i = 0; i < 4; i++) tris[i] = new List<int>();
            float[] sVals = new float[K + 1];

            for (int i = 0; i < stations; i++)
            {
                float t = -1f + 2f * i / (stations - 1);
                float z = t * HullShape.HalfLength;
                float b = HullShape.BottomY(t);
                float h = HullShape.SheerY(t);
                float hb = HullShape.HalfBeam(t);
                float span = Mathf.Max(1e-4f, h - b);
                float s1 = Mathf.Clamp01((BottomPaintTop - b) / span);
                float s2 = Mathf.Clamp01((StripeTop - b) / span);
                if (s2 < s1) s2 = s1;

                for (int k = 0; k <= below; k++) sVals[k] = s1 * Mathf.Pow(k / (float)below, 1.5f);
                sVals[below + 1] = s2;
                for (int j = 1; j <= above; j++) sVals[below + 1 + j] = s2 + (1f - s2) * (j / (float)above);

                for (int k = K; k >= 0; k--) verts.Add(SectionPoint(t, z, b, h, hb, sVals[k], 1f));
                for (int k = 1; k <= K; k++) verts.Add(SectionPoint(t, z, b, h, hb, sVals[k], -1f));
            }

            for (int i = 0; i < stations - 1; i++)
            {
                for (int j = 0; j < ring - 1; j++)
                {
                    int a = i * ring + j;
                    int bIdx = i * ring + j + 1;
                    int c = (i + 1) * ring + j;
                    int d = (i + 1) * ring + j + 1;
                    int seg = j < K ? K - 1 - j : j - K;
                    int sub = seg < below ? SubmeshBottom : (seg == below ? SubmeshStripe : SubmeshTopsides);
                    AddTriOutwardHull(verts, tris[sub], a, c, bIdx);
                    AddTriOutwardHull(verts, tris[sub], bIdx, c, d);
                }
            }

            // Transom cap (separate vertices for a flat normal), including the deck crown point.
            {
                int baseIdx = verts.Count;
                float t = -1f;
                float z = -HullShape.HalfLength;
                float b = HullShape.BottomY(t);
                float h = HullShape.SheerY(t);
                float hb = HullShape.HalfBeam(t);
                for (int j = 0; j < ring; j++) verts.Add(verts[j]);
                verts.Add(new Vector3(0f, h + DeckCrown * hb / HullShape.MaxHalfBeam, z));
                int center = verts.Count;
                verts.Add(new Vector3(0f, (b + h) * 0.5f, z));
                int count = ring + 1;
                Vector3 outward = Vector3.back;
                for (int j = 0; j < count; j++)
                {
                    int p0 = baseIdx + j;
                    int p1 = baseIdx + (j + 1) % count;
                    AddTriOriented(verts, tris[SubmeshTransom], center, p0, p1, outward);
                }
            }

            var mesh = new Mesh();
            mesh.name = "Hull";
            mesh.SetVertices(verts);
            mesh.subMeshCount = 4;
            for (int i = 0; i < 4; i++) mesh.SetTriangles(tris[i], i);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Vector3 SectionPoint(float t, float z, float b, float h, float hb, float s, float side)
        {
            float y = Mathf.Lerp(b, h, s);
            float x = side * hb * HullShape.SectionWidth(s);
            return new Vector3(x, y, z);
        }

        static void AddTriOutwardHull(List<Vector3> v, List<int> tris, int a, int b, int c)
        {
            Vector3 centroid = (v[a] + v[b] + v[c]) / 3f;
            Vector3 outward = new Vector3(centroid.x, centroid.y - 0.25f, 0f);
            AddTriOriented(v, tris, a, b, c, outward);
        }

        /// <summary>Adds a triangle whose front face (Unity: cross(b-a, c-a)) points along 'outward'.</summary>
        static void AddTriOriented(List<Vector3> v, List<int> tris, int a, int b, int c, Vector3 outward)
        {
            Vector3 n = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
            if (Vector3.Dot(n, outward) < 0f)
            {
                int tmp = b; b = c; c = tmp;
            }
            tris.Add(a); tris.Add(b); tris.Add(c);
        }

        /// <summary>
        /// Cambered mainsail in boom-pivot space: tack at the origin, luff up +Y, foot along -Z, the leech rounded out
        /// by its battens. Camber bulges toward +X (flip with a negative x scale). Both sides are built (separate
        /// vertices). Submeshes: 0 cloth, 1 battens, seams and the bolt rope along the edges.
        /// </summary>
        public static Mesh BuildSail(float luff, float foot, float camberDepth = 0.09f, int rows = 16, int cols = 8)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            var trim = new List<int>();
            int perRow = cols + 1;

            for (int side = 0; side < 2; side++)
            {
                int baseIdx = verts.Count;
                for (int r = 0; r <= rows; r++)
                    for (int c = 0; c <= cols; c++)
                        verts.Add(SailPoint(luff, foot, camberDepth, c / (float)cols, r / (float)rows));
                Vector3 outward = side == 0 ? Vector3.right : Vector3.left;
                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        int a = baseIdx + r * perRow + c;
                        int b = a + 1;
                        int cc = a + perRow;
                        int d = cc + 1;
                        AddTriOriented(verts, tris, a, cc, b, outward);
                        AddTriOriented(verts, tris, b, cc, d, outward);
                    }
                }
                for (int i = 1; i <= 4; i++)        // full battens, square to the leech more than to the luff
                    SailStrip(verts, trim, luff, foot, camberDepth, outward, new Vector2(0.02f, 0.2f * i + 0.03f), new Vector2(1f, 0.2f * i - 0.01f), 0.055f);
                for (int i = 0; i < 5; i++)         // seams between them
                    SailStrip(verts, trim, luff, foot, camberDepth, outward, new Vector2(0.02f, 0.2f * i + 0.125f), new Vector2(1f, 0.2f * i + 0.09f), 0.014f);
                SailStrip(verts, trim, luff, foot, camberDepth, outward, new Vector2(1f, 0f), new Vector2(1f, 1f), 0.03f);
                SailStrip(verts, trim, luff, foot, camberDepth, outward, new Vector2(0f, 0.004f), new Vector2(1f, 0.004f), 0.05f);
            }

            var mesh = new Mesh();
            mesh.name = "Mainsail";
            mesh.SetVertices(verts);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(tris, 0);
            mesh.SetTriangles(trim, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>The sail's surface: u 0 luff - 1 leech, h 0 foot - 1 head.</summary>
        static Vector3 SailPoint(float luff, float foot, float camberDepth, float u, float h)
        {
            const float headChord = 0.12f, roach = 0.24f;
            float chord = Mathf.Lerp(foot, headChord, h) + roach * Mathf.Sin(Mathf.PI * Mathf.Pow(h, 0.85f));
            return new Vector3(camberDepth * chord * 4f * u * (1f - u) * (1f - 0.3f * h), 0.05f + h * luff, -u * chord);
        }

        /// <summary>A strip w wide on one side of the sail from a to b (u, h), lying just off the cloth.</summary>
        static void SailStrip(List<Vector3> verts, List<int> tris, float luff, float foot, float camberDepth, Vector3 outward, Vector2 a, Vector2 b, float w)
        {
            const int N = 8;
            int k = verts.Count;
            Vector3 d = SailPoint(luff, foot, 0f, b.x, b.y) - SailPoint(luff, foot, 0f, a.x, a.y);
            Vector3 across = Vector3.Cross(d, Vector3.right).normalized * (0.5f * w);
            for (int i = 0; i <= N; i++)
            {
                Vector2 q = Vector2.Lerp(a, b, i / (float)N);
                Vector3 p = SailPoint(luff, foot, camberDepth, q.x, q.y) + 0.006f * outward;
                verts.Add(p - across);
                verts.Add(p + across);
                if (i == 0) continue;
                int v = k + 2 * i;
                AddTriOriented(verts, tris, v - 2, v, v - 1, outward);
                AddTriOriented(verts, tris, v - 1, v, v + 1, outward);
            }
        }
    }
}
