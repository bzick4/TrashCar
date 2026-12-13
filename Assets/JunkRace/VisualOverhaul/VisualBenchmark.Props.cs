using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JunkRace
{
    public sealed partial class VisualBenchmark
    {
        void BuildVegetation(AlpineRelief relief)
        {
            var rng = new System.Random(862);
            // The benchmark sun is fixed. Bake the distant tree shadows once instead
            // of keeping the entire forest in the realtime shadow cascades.
            const int size = 1024;
            var shade = new byte[size * size];
            Vector3 light = RenderSettings.sun.transform.forward;
            Vector2 direction = new Vector2(light.x, light.z) / Mathf.Max(0.1f, -light.y);
            var trees = Node("Хвойные группы и валуны", transform);
            var nearPoints = new List<Vector3>();
            var nearIndices = new List<int>();
            var nearColors = new List<Color>();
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
                ShadeTree(px, pz, height);
                if (pz < 96f && Mathf.Abs(px) < 74f && pine != null)
                    AddNearFir(at, height, (float)rng.NextDouble() * Mathf.PI * 2);
                else
                {
                    int first = vertices.Count;
                    AddFir(vertices, indices, colors, at, height, (float)rng.NextDouble() * Mathf.PI * 2, rng, trunk: pz < 270f);
                    // Sky reaches the crown more easily than the lower branches.
                    Vector2 shadeAtRoot = relief.Shade(at);
                    float exposure = 1 - .26f * shadeAtRoot.x - .35f * shadeAtRoot.y;
                    for (int v = first; v < vertices.Count; v++)
                    {
                        float level = Mathf.Clamp01((vertices[v].y - at.y) / height);
                        colors[v] *= exposure * Mathf.Lerp(.48f, 1.32f, level);
                    }
                }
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
            if (nearPoints.Count > 0)
                MeshNode("Ближняя хвоя", BuildMesh(nearPoints, nearIndices, nearColors), landscape);
            MeshNode("Дальние хвойные леса", BuildMesh(vertices, indices, colors), Alpine(Surface.Firs)).shadowCastingMode = ShadowCastingMode.Off;
            var canopy = Own(new Texture2D(size, size, TextureFormat.R8, true, true)
            {
                name = "Medium · pine shadows", wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            });
            canopy.SetPixelData(shade, 0);
            canopy.Apply(true, true);
            soil.SetTexture("_Canopy", canopy);
            BuildGrassAndGravel(rng, relief);

            // One texel per metre. The taper follows the tree silhouette, with
            // extra occlusion at the base to anchor even the tiniest distant pines.
            void ShadeTree(float x, float z, float height)
            {
                var root = new Vector2(x + size * .5f, z + 64f);
                var axis = direction * height;
                float lengthSquared = Mathf.Max(.01f, axis.sqrMagnitude);
                float width = height * .25f + .8f;
                int x0 = Mathf.Max(0, Mathf.FloorToInt(root.x + Mathf.Min(axis.x, 0) - width));
                int x1 = Mathf.Min(size - 1, Mathf.CeilToInt(root.x + Mathf.Max(axis.x, 0) + width));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(root.y + Mathf.Min(axis.y, 0) - width));
                int y1 = Mathf.Min(size - 1, Mathf.CeilToInt(root.y + Mathf.Max(axis.y, 0) + width));
                for (int j = y0; j <= y1; j++)
                for (int i = x0; i <= x1; i++)
                {
                    Vector2 delta = new Vector2(i + .5f, j + .5f) - root;
                    float t = Mathf.Clamp01(Vector2.Dot(delta, axis) / lengthSquared);
                    float radius = width * (1f - .74f * t);
                    float density = 1f - (delta - axis * t).sqrMagnitude / (radius * radius);
                    int index = j * size + i;
                    if (density > 0) shade[index] = (byte)Mathf.Max(shade[index], density * 255f);
                }
            }

            void PlacePine(float x, float z, float height)
            {
                ShadeTree(x, z, height);
                AddNearFir(new Vector3(x, SurfaceHeight(x, z), z), height, (float)rng.NextDouble() * Mathf.PI * 2);
            }

            // Use the original height, yaw and root. Shape variation comes from
            // the yaw itself so the world random sequence remains unchanged.
            void AddNearFir(Vector3 foot, float height, float yaw)
            {
                Vector3 Point(float a, float r, float y) => foot +
                    new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r) * height;
                var bark = new Color(.115f, .052f, .023f);
                for (int j = 0; j < 7; j++)
                {
                    float a = yaw + j * Mathf.PI * 2 / 7, b = a + Mathf.PI * 2 / 7;
                    Vector3 u = Point(a,.039f,-.035f), v = Point(b,.039f,-.035f);
                    Vector3 top = Point(a,.021f,.54f), end = Point(b,.021f,.54f);
                    AddFace(nearPoints,nearIndices,nearColors,u,top,v,bark);
                    AddFace(nearPoints,nearIndices,nearColors,v,top,end,bark);
                }
                var needle = Color.Lerp(new Color(.071f,.097f,.035f),new Color(.164f,.193f,.051f),
                    .5f + .5f * Mathf.Sin(yaw * 3));
                for (int tier = 0; tier < 4; tier++)
                {
                    float r = .232f - tier * .046f;
                    float y = .21f + tier * .181f;
                    float tip = tier == 3 ? 1 : y + .41f - tier * .023f;
                    Vector3 peak = Point(yaw + tier, .014f, tip);
                    Vector3 Rim(int j)
                    {
                        float a = yaw + tier * .89f + j * Mathf.PI / 5;
                        float reach = j % 2 == 0 ? 1.02f : .76f;
                        return Point(a, r * (reach + .075f * Mathf.Sin(a * 3)),
                            y + .023f * Mathf.Sin(a * 2) + (j % 2) * .037f);
                    }
                    for (int j = 0; j < 10; j++)
                    {
                        Vector3 u = Rim(j), v = Rim((j+1)%10);
                        Color leaves = needle * (.84f + tier * .113f);
                        AddFace(nearPoints, nearIndices, nearColors, u, peak, v, leaves);
                        nearColors[^2] = leaves * 1.26f;
                        AddFace(nearPoints, nearIndices, nearColors, u, v, Point(0,0,y+.027f), needle * .43f);
                    }
                }
            }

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

        void BuildGrassAndGravel(System.Random rng, AlpineRelief relief)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            var colors = new List<Color>();
            var uv = new List<Vector2>();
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
                // Cross two cutouts at the existing tuft root. No extra scene
                // objects or random samples, so gravel and trees stay in place.
                Vector2 occlusion = relief.Shade(at);
                float dryness = GroundColor(x, z, y).r;
                float brightness = Mathf.Lerp(.88f, 1.29f, color.r) * (1 - occlusion.x * .26f - occlusion.y * .38f);
                var tint = new Color(brightness, Mathf.SmoothStep(.45f, 1f, dryness * 1.7f), 0, (i % 3) / 3f);
                for (int plane = 0; plane < 2; plane++)
                {
                    float a = angle + plane * Mathf.PI * .5f;
                    Vector3 halfWidth = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (height * .83f);
                    Vector3 up = Vector3.up * (height * 1.13f);
                    int start = verts.Count;
                    verts.Add(at - halfWidth); verts.Add(at - halfWidth + up);
                    verts.Add(at + halfWidth + up); verts.Add(at + halfWidth);
                    uv.Add(Vector2.zero); uv.Add(Vector2.up); uv.Add(Vector2.one); uv.Add(Vector2.right);
                    for (int j = 0; j < 4; j++) colors.Add(tint);
                    tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
                    tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);
                }
            }
            var grassShader = Resources.Load<Shader>("Environment/MeadowGrass");
            var grassAtlas = Resources.Load<Texture2D>("Environment/GrassTuft");
            var grass = Own(new Material(grassShader) { name = "Medium · dry meadow", mainTexture = grassAtlas });
            grass.SetVector("_GrassFadeRange", new Vector4(58f, 98f, 0, 0));
            var tufts = BuildMesh(verts, tris, colors);
            tufts.SetUVs(0, uv);
            MeshNode("Золотистая трава", tufts, grass).shadowCastingMode = ShadowCastingMode.Off;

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
            int first = verts.Count;
            Vector3 toSun = -RenderSettings.sun.transform.forward;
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
                AddFace(verts, tris, colors, a, b, c, Color.white);
                AddFace(verts, tris, colors, c, b, d, Color.white);
            }
            for (int i = first; i < verts.Count; i++) colors[i] = Tint(verts[i]);

            // Interpolate across shared corners. Keep a cool, flat underside.
            Color Tint(Vector3 point)
            {
                Vector3 offset = point - center;
                Vector3 normal = new Vector3(offset.x / scale.x, offset.y / scale.y, offset.z / scale.z);
                float side = Vector3.Dot(normal, toSun);
                float light = Mathf.SmoothStep(0, 1, .26f + .58f * side + .47f * normal.y);
                return Color.Lerp(new Color(.56f, .565f, .78f), new Color(1.74f, 1.11f, .765f), light);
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
