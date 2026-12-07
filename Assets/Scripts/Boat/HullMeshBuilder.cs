using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>Procedural meshes for the boat (hull, deck, sail). Triangles are oriented so normals face outward.</summary>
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

        /// <summary>Slightly crowned deck following the sheer line.</summary>
        public static Mesh BuildDeck(int stations = 34)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (int i = 0; i < stations; i++)
            {
                float t = -1f + 2f * i / (stations - 1);
                float z = t * HullShape.HalfLength;
                float h = HullShape.SheerY(t);
                float hb = HullShape.HalfBeam(t);
                verts.Add(new Vector3(hb, h, z));
                verts.Add(new Vector3(0f, h + DeckCrown * hb / HullShape.MaxHalfBeam, z));
                verts.Add(new Vector3(-hb, h, z));
            }
            for (int i = 0; i < stations - 1; i++)
            {
                for (int j = 0; j < 2; j++)
                {
                    int a = i * 3 + j, b = i * 3 + j + 1, c = (i + 1) * 3 + j, d = (i + 1) * 3 + j + 1;
                    AddTriOriented(verts, tris, a, c, b, Vector3.up);
                    AddTriOriented(verts, tris, b, c, d, Vector3.up);
                }
            }
            var mesh = new Mesh();
            mesh.name = "Deck";
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Triangular, cambered mainsail in boom-pivot space: tack at the origin, luff up +Y, foot along -Z.
        /// Camber bulges toward +X (flip with a negative x scale). Both sides are built (separate vertices).
        /// </summary>
        public static Mesh BuildSail(float luff, float foot, float camberDepth = 0.09f, int rows = 10, int cols = 6)
        {
            const float headChord = 0.12f;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            int perRow = cols + 1;

            for (int side = 0; side < 2; side++)
            {
                int baseIdx = verts.Count;
                for (int r = 0; r <= rows; r++)
                {
                    float hf = r / (float)rows;
                    float chord = Mathf.Lerp(foot, headChord, hf);
                    for (int c = 0; c <= cols; c++)
                    {
                        float u = c / (float)cols;
                        float x = camberDepth * chord * 4f * u * (1f - u) * (1f - 0.3f * hf);
                        verts.Add(new Vector3(x, 0.05f + hf * luff, -u * chord));
                    }
                }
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
            }

            var mesh = new Mesh();
            mesh.name = "Mainsail";
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
