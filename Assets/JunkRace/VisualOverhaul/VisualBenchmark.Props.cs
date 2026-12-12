using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JunkRace
{
    public sealed partial class VisualBenchmark
    {
        void BuildVegetation()
        {
            var rng = new System.Random(862);
            var trees = Node("Хвойные группы и валуны", transform);
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            var colors = new List<Color>();
            for (int z = 20; z < 920; z += 10)
            for (int x = -356; x < 372; x += 10)
            {
                float px = x + (float)rng.NextDouble() * 9f, pz = z + (float)rng.NextDouble() * 9f;
                float road = Mathf.Abs(px - RoadX(pz));
                float h = SurfaceHeight(px, pz);
                float noise = Mathf.PerlinNoise(px * 0.012f + 51f, pz * 0.011f + 71f);
                if (road < RoadHalfWidth(pz) + 5f || (LakeField(px, pz) < 1.10f && h < LakeLevel + 1.5f) ||
                    noise < 0.38f || rng.NextDouble() > noise * 0.93f) continue;
                float height = Mathf.Lerp(3.6f, 11f, (float)rng.NextDouble());
                var at = new Vector3(px, h - 0.35f, pz);
                if (pz < 96f && Mathf.Abs(px) < 74f && pine != null)
                    FitModel(pine, trees, at, new Vector3(height * 0.46f, height, height * 0.46f),
                        Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), groundPivot: true);
                else AddFir(vertices, indices, colors, at, height, (float)rng.NextDouble() * Mathf.PI * 2, rng);
            }
            if (pine != null)
            {
                PlacePine(-16.3f, 20f, 8.5f);
                PlacePine(-24f, 30f, 10.8f);
                PlacePine(-28f, 42f, 7f);
                PlacePine(59f, 119f, 11.5f);
                PlacePine(51f, 142f, 8.8f);
            }
            if (boulder != null)
            {
                PlaceRock(-11.4f, 8.6f, 2.6f);
                PlaceRock(-16f, 17f, 2.7f);
                PlaceRock(12.4f, 13.5f, 1.6f);
                PlaceRock(RoadX(22f) + 9.4f, 22f, 2.5f);
                PlaceRock(-21f, 33f, 4.2f);
                for (int i = 0; i < 46; i++)
                {
                    float z = (float)rng.NextDouble() * 380f + 11f;
                    float offset = (float)rng.NextDouble() * 75f + 10f;
                    PlaceRock(RoadX(z) + (i % 2 == 0 ? offset : -offset), z, Mathf.Lerp(0.55f, 3.1f, (float)rng.NextDouble()));
                }
            }
            MeshNode("Дальние хвойные леса", BuildMesh(vertices, indices, colors), landscape).shadowCastingMode = ShadowCastingMode.Off;
            BuildGrassAndGravel(rng);

            void PlacePine(float x, float z, float height) =>
                FitModel(pine, trees, new Vector3(x, SurfaceHeight(x, z), z),
                    new Vector3(height * 0.47f, height, height * 0.47f),
                    Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), groundPivot: true);

            void PlaceRock(float x, float z, float size)
            {
                float y = SurfaceHeight(x, z);
                if (LakeField(x, z) < 1.1f && y < LakeLevel + 0.3f) return;
                FitModel(boulder, trees, new Vector3(x, y - size * 0.20f, z),
                    new Vector3(size * 1.3f, size * 0.72f, size), Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f),
                    groundPivot: true, overrideMaterial: stone);
                if (z < 65f)
                {
                    var collision = Node("Коллизия валуна", trees).gameObject;
                    collision.transform.position = new Vector3(x, y + size * 0.24f, z);
                    var collider = collision.AddComponent<SphereCollider>();
                    collider.radius = size * 0.39f;
                }
            }

        }

        internal static void AddFir(List<Vector3> vertices, List<int> indices, List<Color> colors,
            Vector3 foot, float height, float angle, System.Random rng, bool trunk = false)
        {
            if (trunk)
            {
                var bark = new Color(0.22f, 0.12f, 0.065f);
                for (int i = 0; i < 5; i++)
                {
                    float a = angle + i * Mathf.PI * 0.4f;
                    float b = a + Mathf.PI * 0.4f;
                    var u = foot + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * (height * 0.037f);
                    var v = foot + new Vector3(Mathf.Cos(b), 0, Mathf.Sin(b)) * (height * 0.037f);
                    var rise = Vector3.up * (height * 0.31f);
                    AddFace(vertices, indices, colors, u, u + rise, v, bark);
                    AddFace(vertices, indices, colors, v, u + rise, v + rise, bark);
                }
            }
            var leaves = Color.Lerp(new Color(0.19f, 0.26f, 0.16f), new Color(0.34f, 0.39f, 0.22f),
                (float)rng.NextDouble());
            for (int tier = 0; tier < 3; tier++)
            {
                float baseY = height * (0.19f + tier * 0.22f);
                float radius = height * (0.22f - tier * 0.042f);
                Vector3 tip = foot + Vector3.up * (tier == 2 ? height : baseY + height * 0.50f);
                for (int i = 0; i < 5; i++)
                {
                    float a = angle + i * Mathf.PI * 0.4f;
                    float b = a + Mathf.PI * 0.4f;
                    Vector3 u = foot + new Vector3(Mathf.Cos(a) * radius, baseY, Mathf.Sin(a) * radius);
                    Vector3 v = foot + new Vector3(Mathf.Cos(b) * radius, baseY, Mathf.Sin(b) * radius);
                    AddFace(vertices, indices, colors, u, tip, v, leaves * (0.89f + 0.04f * i));
                }
            }
        }

        void BuildGrassAndGravel(System.Random rng)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            var colors = new List<Color>();
            for (int i = 0; i < 9700; i++)
            {
                float z = Mathf.Lerp(-9f, 208f, Mathf.Pow((float)rng.NextDouble(), 1.52f));
                float width = RoadHalfWidth(z);
                float side = rng.Next(2) == 0 ? -1f : 1f;
                float distance = width + 0.9f + 73f * Mathf.Pow((float)rng.NextDouble(), 2.6f);
                float x = RoadX(z) + distance * side;
                float y = SurfaceHeight(x, z);
                if (LakeField(x, z) < 1.1f && y < LakeLevel + 0.7f) continue;
                var at = new Vector3(x, y - 0.035f, z);
                var color = Color.Lerp(new Color(0.64f, 0.46f, 0.13f), new Color(0.94f, 0.61f, 0.17f),
                    (float)rng.NextDouble());
                float height = Mathf.Lerp(0.12f, 0.52f, (float)rng.NextDouble());
                float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
                for (int blade = 0; blade < 3; blade++)
                {
                    float a = angle + blade * Mathf.PI * 0.33f;
                    Vector3 cross = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Vector3 lean = Vector3.Cross(Vector3.up, cross) * (0.08f + blade * 0.025f);
                    Vector3 left = at - cross * 0.044f, right = at + cross * 0.044f;
                    Vector3 tip = at + lean + Vector3.up * (height * (0.79f + blade * 0.13f));
                    AddFace(verts, tris, colors, left, tip, right, color);
                }
            }
            MeshNode("Золотистая трава", BuildMesh(verts, tris, colors), landscape).shadowCastingMode = ShadowCastingMode.Off;

            verts.Clear();
            tris.Clear();
            colors.Clear();
            for (int i = 0; i < 580; i++)
            {
                float z = Mathf.Lerp(-12f, 165f, (float)rng.NextDouble());
                float side = rng.Next(2) == 0 ? -1f : 1f;
                float x = RoadX(z) + side * RoadHalfWidth(z) * Mathf.Lerp(0.20f, 1.23f, Mathf.Sqrt((float)rng.NextDouble()));
                float y = SurfaceHeight(x, z) - 0.01f;
                float size = Mathf.Lerp(0.035f, 0.22f, (float)rng.NextDouble());
                float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                var center = new Vector3(x, y, z);
                Vector3 peak = center + Vector3.up * (size * 0.35f);
                var color = Color.Lerp(new Color(0.39f, 0.34f, 0.30f), new Color(0.59f, 0.52f, 0.44f), (float)rng.NextDouble());
                for (int j = 0; j < 4; j++)
                {
                    float p = a + Mathf.PI * j * 0.5f;
                    Vector3 u = center + new Vector3(Mathf.Cos(p) * size, 0f, Mathf.Sin(p) * size);
                    Vector3 v = center + new Vector3(-Mathf.Sin(p) * size, 0f, Mathf.Cos(p) * size);
                    AddFace(verts, tris, colors, u, peak, v, color);
                }
            }
            MeshNode("Щебень и мелкие камни на дороге", BuildMesh(verts, tris, colors), landscape).shadowCastingMode = ShadowCastingMode.Off;
        }

        void BuildClouds()
        {
            var rng = new System.Random(339);
            var verts = new List<Vector3>();
            var tris = new List<int>();
            var colors = new List<Color>();
            for (int group = 0; group < 6; group++)
            {
                float cx = (group - 2.5f) * 415f;
                float cy = 325f + (group % 3) * 59f;
                float cz = 1710f + (group % 2) * 350f;
                for (int piece = 0; piece < 7; piece++)
                {
                    float x = cx + (piece - 3) * 45f;
                    float h = 20f + (float)rng.NextDouble() * 56f;
                    var center = new Vector3(x, cy + h * 0.2f, cz + (float)rng.NextDouble() * 30f);
                    var scale = new Vector3(78f + (float)rng.NextDouble() * 47f, h, 46f);
                    AddCloudLobe(center, scale, verts, tris, colors);
                }
            }
            var cloud = Own(new Material(landscapeShader) { name = "Benchmark · clouds" });
            cloud.SetFloat("_Unlit", 1f);
            cloud.SetFloat("_Atmosphere", 0f);
            MeshNode("Объёмные облака", BuildMesh(verts, tris, colors), cloud).shadowCastingMode = ShadowCastingMode.Off;
        }

        static void AddCloudLobe(Vector3 center, Vector3 scale, List<Vector3> verts, List<int> tris, List<Color> colors)
        {
            Vector3 Point(int row, int i)
            {
                float p = -Mathf.PI * 0.5f + Mathf.PI * row / 5f;
                float a = 2f * Mathf.PI * i / 12f;
                return center + Vector3.Scale(scale, new Vector3(Mathf.Cos(p) * Mathf.Cos(a),
                    Mathf.Max(-0.33f, Mathf.Sin(p)), Mathf.Cos(p) * Mathf.Sin(a)));
            }
            for (int row = 0; row < 5; row++)
            for (int i = 0; i < 12; i++)
            {
                var a = Point(row, i);
                var b = Point(row + 1, i);
                var c = Point(row, i + 1);
                var d = Point(row + 1, i + 1);
                var color = Color.Lerp(new Color(0.74f, 0.69f, 0.70f), new Color(1.05f, 0.84f, 0.66f), row / 4f);
                AddFace(verts, tris, colors, a, b, c, color);
                AddFace(verts, tris, colors, c, b, d, color);
            }
        }

        static void AddFace(List<Vector3> verts, List<int> tris, List<Color> colors,
            Vector3 a, Vector3 b, Vector3 c, Color color)
        {
            int i = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
            colors.Add(color); colors.Add(color); colors.Add(color);
        }
    }
}
