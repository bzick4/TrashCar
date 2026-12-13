using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JunkRace
{
    public sealed partial class VisualBenchmark
    {
        MeshCollider groundCollider;
        Material soil;
        internal static readonly Color Meadow = new(0.39f, 0.41f, 0.17f);
        internal static readonly Color Ochre = new(0.72f, 0.43f, 0.11f);
        internal static readonly Color Earth = new(0.57f, 0.33f, 0.20f);

        internal static float RoadX(float z)
        {
            if (z < 0f) return 0f;
            return 26f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(10f, 71f, z)) -
                27f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(75f, 170f, z)) +
                52f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(185f, 285f, z)) -
                39f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(303f, 450f, z)) +
                35f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(465f, 700f, z));
        }

        internal static float RoadHalfWidth(float z) => Mathf.Lerp(5.9f, 3.7f, Mathf.InverseLerp(0f, 260f, z));

        internal static float GroundHeight(float x, float z)
        {
            float noise = Mathf.PerlinNoise(41f + x * 0.007f, 30f + z * 0.007f);
            float roadY = 46f - 34f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2f, 155f, z)) +
                11f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(360f, 850f, z));
            float relative = x - RoadX(z);
            float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(RoadHalfWidth(z), RoadHalfWidth(z) + (relative < 0f ? 10f : 21f), Mathf.Abs(relative)));
            float bank = relative < 0f ? -35f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(6f, 46f, -relative)) *
                (1f - 0.75f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(210f, 575f, z)))
                : 36f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(22f, 170f, relative));
            float hills = roadY + bank + (noise - 0.38f) * 19f +
                24f * Bell(x, z, 161f, 340f, 95f, 150f) +
                29f * Bell(x, z, -230f, 460f, 180f, 150f);
            float lake = LakeField(x, z);
            float shore = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.88f, 1.52f, lake));
            float shaped = Mathf.Lerp(LakeLevel - 5f + lake * 3f, hills, shore);
            float leftShoulder = relative < 0f
                ? 10f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(RoadHalfWidth(z) - 0.6f, RoadHalfWidth(z) + 7f, -relative))
                    * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(55f, 125f, z)))
                    * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(24f, 58f, -relative)))
                : 0f;
            float foregroundKnoll = 16f * Bell(x, z, -19f, 17f, 7.8f, 14f) *
                Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(RoadHalfWidth(z), RoadHalfWidth(z) + 4f, -relative));
            return Mathf.Lerp(roadY, shaped, blend) - leftShoulder + foregroundKnoll;
        }

        internal static float LakeField(float x, float z)
        {
            float u = (x + 126f + 9f * Mathf.Sin(z * 0.021f)) / 106f;
            float v = (z - 193f + 8f * Mathf.Sin(x * 0.024f)) / 83f;
            return Mathf.Sqrt(u * u + v * v);
        }

        static float Bell(float x, float z, float cx, float cz, float rx, float rz)
        {
            float u = (x - cx) / rx, v = (z - cz) / rz;
            return Mathf.Exp(-(u * u + v * v));
        }

        void BuildLandscape()
        {
            var lateral = new List<float> { -430f,-370f,-315f,-270f,-230f,-198f,-170f,-148f,-126f,-108f,
                -93f,-80f,-68f,-57f,-48f,-40f,-33f,-27f,-21f,-16f,-12f,-9f,-7f,-6f,-5f,-4f,-3f,-2f,-1f,
                0f,1f,2f,3f,4f,5f,6f,7f,9f,12f,16f,21f,27f,33f,40f,48f,57f,68f,80f,93f,108f,126f,
                148f,170f,198f,230f,270f,315f,370f,440f };
            var verts = new List<Vector3>();
            var roadCoordinates = new List<Vector2>();
            var colors = new List<Color>();
            var tris = new List<int>();
            int rows = 0;
            for (float z = -85f; z <= 1040f; z += z < 105f ? 1.6f : z < 330f ? 3.4f : 7f)
            {
                for (int i = 0; i < lateral.Count; i++)
                {
                    float offset = lateral[i] * Mathf.Lerp(1f, 0.72f, Mathf.InverseLerp(0f, 270f, z));
                    // Dense samples along the shore keep the beach from stair-stepping.
                    float x = RoadX(z) + offset;
                    float height = GroundHeight(x, z);
                    roadCoordinates.Add(new Vector2(offset, RoadHalfWidth(z)));
                    verts.Add(new Vector3(x, height, z));
                    colors.Add(GroundColor(x, z, height));
                    if (rows == 0 || i == 0) continue;
                    int d = verts.Count - 1, c = d - 1, b = d - lateral.Count, a = b - 1;
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(b); tris.Add(c); tris.Add(d);
                }
                rows++;
            }
            var mesh = BuildMesh(verts, tris, colors);
            mesh.SetUVs(0, roadCoordinates);
            reliefSurfaces.Add(mesh);
            soil = Alpine(Surface.Soil);
            // Share the lake footprint with its wet-sand mask.
            soil.SetVector("_LandscapeSurface", new Vector4((int)Surface.Soil, LakeX, LakeZ, LakeLevel));
            soil.SetTextureScale("_BaseMap", new Vector2(1f / LakeRadiusX, 1f / LakeRadiusZ));
            var ground = MeshNode("Долина и грунтовая дорога", mesh, soil, solid: true);
            groundCollider = ground.GetComponent<MeshCollider>();
            BuildHorizon(verts, lateral.Count);
            Physics.SyncTransforms();
        }

        // Continue the visible surface beyond the physical terrain, sharing its
        // boundary exactly. This skirt never participates in placement or physics.
        void BuildHorizon(List<Vector3> ground, int columns)
        {
            var points = new List<Vector3>();
            var indices = new List<int>();
            var colors = new List<Color>();
            var uv = new List<Vector2>();
            const int width = 17;
            for (int side = -1; side <= 1; side += 2)
            {
                int first = side < 0 ? 0 : columns - 1;
                for (int row = first; row < ground.Count; row += columns)
                {
                    Vector3 edge = ground[row];
                    for (int j = 0; j < width; j++)
                    {
                        float x = edge.x + side * j * 16f;
                        float rise = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(395, 570, Mathf.Abs(x)));
                        float y = GroundHeight(x, edge.z) + rise * (42 + 24 * MeadowNoise(x, edge.z));
                        points.Add(j == 0 ? edge : new Vector3(x, y, edge.z));
                        colors.Add(GroundColor(x, edge.z, y) * (1 - .3f * rise));
                        uv.Add(new Vector2(x - RoadX(edge.z), RoadHalfWidth(edge.z)));
                        if (j == 0 || row == first) continue;
                        int d = points.Count - 1, c = d - 1, b = d - width, a = b - 1;
                        if (side < 0) { (a, b) = (b, a); (c, d) = (d, c); }
                        indices.Add(a); indices.Add(c); indices.Add(b);
                        indices.Add(b); indices.Add(c); indices.Add(d);
                    }
                }
            }
            var mesh = BuildMesh(points, indices, colors);
            mesh.SetUVs(0, uv);
            reliefSurfaces.Add(mesh);
            MeshNode("Дальние склоны", mesh, soil).shadowCastingMode = ShadowCastingMode.Off;
        }

        float SurfaceHeight(float x, float z)
        {
            var down = new Ray(new Vector3(x, 250f, z), Vector3.down);
            return groundCollider.Raycast(down, out var hit, 350f) ? hit.point.y : GroundHeight(x, z);
        }

        internal static float MeadowNoise(float x, float z) => Mathf.PerlinNoise(x * 0.020f + 15f, z * 0.016f + 62f);

        static Color GroundColor(float x, float z, float height)
        {
            float zone = MeadowNoise(x, z);
            float distance = Mathf.Abs(x - RoadX(z)) - RoadHalfWidth(z);
            float dry = Mathf.Exp(-Mathf.Abs(distance) / 11f - Mathf.Max(0f, z) / 130f);
            Color meadow = Color.Lerp(new Color(0.104f, 0.153f, 0.038f),
                new Color(0.43f, 0.337f, 0.072f), Mathf.Clamp01(zone * 1.47f - 0.26f));
            Color grass = Color.Lerp(meadow, new Color(0.66f, 0.32f, 0.056f), dry);
            if (LakeField(x,z) < 1.12f && height < LakeLevel + 1.3f)
                grass = Color.Lerp(new Color(0.61f, 0.52f, 0.36f), grass, 0.36f);
            return grass;
        }

        internal static void ConfigureWater(Material water)
        {
            water.SetColor("_DeepColor", new Color(0.11f, 0.31f, 0.55f, 0.98f));
            water.SetColor("_ShallowColor", new Color(0.34f, 0.57f, 0.62f, 0.75f));
            water.SetColor("_FoamColor", new Color(0.69f, 0.78f, 0.76f, 0.23f));
            water.SetFloat("_Sparkle", 0.03f);
            water.SetFloat("_RippleStrength", 0.043f);
            water.SetFloat("_FoamDistance", 0.08f);
            water.SetFloat("_ShoreDepth", 0.36f);
        }

        const float LakeX = -126f, LakeZ = 193f, LakeRadiusX = 102f, LakeRadiusZ = 81f;

        void BuildLake()
        {
            Shader lake = alpineShader.GetDependency("Lake");
            var water = Own(new Material(lake ? lake : waterShader) { name = "Benchmark · still blue lake" });
            if (lake)
            {
                water.SetTexture("_Grain", landscape.GetTexture("_Grain"));
                water.SetVector("_Basin", new Vector4(LakeX, LakeZ, 1f / LakeRadiusX, 1f / LakeRadiusZ));
            }
            else ConfigureWater(water);
            const int sections = 100;
            var points = new List<Vector3> { new Vector3(LakeX, LakeLevel, LakeZ) };
            var triangles = new List<int>();
            for (int i = 0; i < sections; i++)
            {
                float angle = i * Mathf.PI * 2f / sections;
                points.Add(new Vector3(LakeX + Mathf.Cos(angle) * LakeRadiusX, LakeLevel, LakeZ + Mathf.Sin(angle) * LakeRadiusZ));
                triangles.Add(0);
                triangles.Add((i + 1) % sections + 1);
                triangles.Add(i + 1);
            }
            MeshNode("Озеро в долине", BuildMesh(points, triangles), water);
        }

        void BuildRanges()
        {
            // Separate silhouettes give a warm rocky middle distance and cool snowy peaks.
            Mountain("Левый массив", -224f, 709f, 287f, 213f, 157f, 7, snowy: false);
            Mountain("Западный отрог", -502f, 720f, 197f, 177f, 172f, 19, snowy: false);
            Mountain("Лесной отрог", -128f, 689f, 136f, 136f, 135f, 27, snowy: false);
            Mountain("Правый зелёный склон", 348f, 535f, 238f, 203f, 139f, 37, snowy: false);
            for (int i = 0; i < 12; i++)
            {
                float x = (i - 5.2f) * 198f;
                float z = 1690f + 38f * (i % 4);
                float height = 224f + 142f * Mathf.Abs(Mathf.Sin(i * 0.79f)) - 64f * Mathf.Exp(-Mathf.Pow((i - 6f) / 1.5f, 2f));
                Mountain("Заснеженный хребет", x, z, 230f, 150f, height, 210 + i, snowy: true);
            }
        }

        void Mountain(string label, float x, float z, float rx, float rz, float top, int seed, bool snowy)
        {
            var mesh = MakeMountain(x, z, rx, rz, top, seed, snowy);
            // Only the test scene uses the elevation mask. Shared geometry stays intact.
            var points = mesh.vertices;
            var mask = new Vector2[points.Length];
            for (int i = 0; i < points.Length; i++)
                mask[i] = new Vector2((points[i].y - (snowy ? 21f : 27f)) / top, snowy ? 2f : 1f);
            mesh.uv = mask;
            if (snowy) mesh.uv2 = new Vector2[points.Length];
            else reliefSurfaces.Add(mesh);
            MeshNode(label, mesh, landscape).shadowCastingMode = ShadowCastingMode.Off;
        }

        internal static Mesh MakeMountain(float x, float z, float rx, float rz, float top, int seed,
            bool snowy, System.Func<float, float, float> ground = null)
        {
            bool world = ground != null;
            float baseY = world ? ground(x, z) : 29f;
            float shift = world ? Mathf.Min(rx, rz) / 180f : 1f;
            var rng = new System.Random(seed);
            const int sides = 14;
            float[] rings = { 1.0f, 0.78f, 0.54f, 0.32f, 0.16f };
            float[] levels = { 0f, 0.18f, 0.47f, 0.72f, 0.93f };
            var shape = new Vector3[rings.Length * sides + 1];
            float orientation = (seed % 103) * 0.061f;
            float breadth = snowy ? 0.18f : 0.32f;
            float lean = Mathf.Sin(seed % 79) * 0.23f;
            for (int ring = 0; ring < rings.Length; ring++)
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides + 0.09f * (ring % 2);
                float ridge = 0.8f + 0.24f * Mathf.Sin(a * 5f + seed) + 0.23f * (float)rng.NextDouble();
                float radius = seed == 7 && ring == 4 ? 0.235f : rings[ring];
                float radial = radius * ridge;
                if (world)
                {
                    // Keep concentric rings ordered even on narrow spurs.
                    radial = radius * (0.89f + 0.13f * Mathf.Sin(a * 5f + seed % 101) + 0.07f * ridge);
                }
                float peak = top * (levels[ring] + (float)(rng.NextDouble() - 0.45) * 0.23f);
                shape[ring * sides + i] = new Vector3(x + Mathf.Cos(a) * rx * radial - ring * 5.2f * shift,
                    snowy ? 21f + peak : 27f + peak, z + Mathf.Sin(a) * rz * radial + ring * 2.3f * shift);
                if (world)
                {
                    ref var v = ref shape[ring * sides + i];
                    // Stretch the upper rings along a seeded ridge. Shift each
                    // ring less than the gap to its neighbour to keep faces ordered.
                    float along = Mathf.Cos(a - orientation);
                    float crest = (1 - radius) * (breadth * along + lean);
                    v.x += rx * Mathf.Cos(orientation) * crest;
                    v.z += rz * Mathf.Sin(orientation) * crest;
                    float floor = ground(v.x, v.z);
                    float spur = Mathf.Sin(3 * a + orientation) * 0.11f + along * 0.13f;
                    float relief = peak + top * spur * (1 - radius);
                    v.y = ring == 0 ? floor - Mathf.Max(10f, top * 0.12f)
                        : Mathf.Lerp(floor, baseY, levels[ring]) + relief;
                }
                else if (ring == 0) shape[i].y = snowy ? 16f : GroundHeight(shape[i].x, shape[i].z) - 9f;
            }
            shape[^1] = new Vector3(x - 27f * shift, top + baseY, z + 7f * shift);
            if (world)
                shape[^1] += new Vector3(rx * Mathf.Cos(orientation) * lean, 0, rz * Mathf.Sin(orientation) * lean);
            var verts = new List<Vector3>();
            var colors = new List<Color>();
            var triangles = new List<int>();
            for (int ring = 0; ring < rings.Length; ring++)
            for (int i = 0; i < sides; i++)
            {
                int a = ring * sides + i, b = ring * sides + (i + 1) % sides;
                if (ring == rings.Length - 1) { Face(a, shape.Length - 1, b); continue; }
                Face(a, a + sides, b);
                Face(b, a + sides, b + sides);
            }
            if (world)
            {
                // A long outer edge can span a dip in the terrain between its
                // sampled ends. Close it down to below the island floor.
                for (int i = 0; i < sides; i++)
                {
                    Vector3 a = shape[i], b = shape[(i + 1) % sides];
                    Vector3 c = new(a.x, -80f, a.z), d = new(b.x, -80f, b.z);
                    var foot = snowy ? new Color(0.25f, 0.40f, 0.62f) : new Color(0.42f, 0.39f, 0.35f);
                    AddFace(verts, triangles, colors, a, b, c, foot);
                    AddFace(verts, triangles, colors, c, b, d, foot);
                }
            }
            var mountain = BuildMesh(verts, triangles, colors);
            if (world)
            {
                // Store height per peak before several ranges are batched together.
                var mask = new Vector2[verts.Count];
                for (int i = 0; i < mask.Length; i++)
                    mask[i] = new Vector2((verts[i].y - baseY) / Mathf.Max(1f, top), snowy ? 2f : 1f);
                mountain.uv = mask;
            }
            return mountain;

            void Face(int a, int b, int c)
            {
                var center = (shape[a] + shape[b] + shape[c]) / 3f;
                Vector3 normal = Vector3.Cross(shape[b] - shape[a], shape[c] - shape[a]).normalized;
                // Orient the faces outward, including the flattened summit.
                if (Vector3.Dot(normal, new Vector3(center.x - x, (center.y - baseY) * 0.24f, center.z - z)) < 0f)
                    (b, c) = (c, b);
                float variation = Mathf.Lerp(0.84f, 1.12f, (float)rng.NextDouble());
                var rock = snowy ? new Color(0.25f, 0.40f, 0.62f) : new Color(0.47f, 0.45f, 0.44f);
                var high = snowy ? new Color(0.89f, 0.94f, 0.99f) : new Color(0.50f, 0.53f, 0.27f);
                bool accent = snowy ? center.y > top * (0.49f + (float)rng.NextDouble() * 0.20f)
                    : center.y < top * 0.87f && Mathf.Abs(normal.y) > 0.58f;
                if (world)
                {
                    float altitude = (center.y - baseY) / top;
                    float slope = Mathf.Abs(normal.y);
                    accent = snowy ? altitude > 0.81f - slope * 0.50f :
                        slope > 0.55f && altitude < 0.78f;
                    if (snowy)
                    {
                        rock = new Color(0.16f, 0.26f, 0.45f);
                        high = new Color(0.70f, 0.80f, 0.95f);
                    }
                }
                Color color = (accent ? high : rock) * variation;
                int first = verts.Count;
                verts.Add(shape[a]); verts.Add(shape[b]); verts.Add(shape[c]);
                colors.Add(color); colors.Add(color); colors.Add(color);
                triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2);
            }
        }

        void BuildCliff()
        {
            var cliff = MakeCliffMesh(GroundHeight);
            reliefSurfaces.Add(cliff);
            MeshNode("Высокая правая скальная стена", cliff, Alpine(Surface.Granite), solid: true);
        }

        internal static Mesh MakeCliffMesh(System.Func<float, float, float> ground, int seed = 734, Color? stone = null)
        {
            var rng = new System.Random(seed);
            var verts = new List<Vector3>();
            var tris = new List<int>();
            var colors = new List<Color>();
            var outline = new Vector3[13 * 6];
            for (int j = 0; j < 13; j++)
            {
                float z = -7f + j * 8f;
                float toe = RoadX(z) + RoadHalfWidth(z) + 4.6f;
                float floor = ground(toe, z) - 1.8f;
                for (int row = 0; row < 6; row++)
                {
                    float y = row * 8.8f;
                    float x = toe + row * 2.35f + (float)(rng.NextDouble() - 0.5) * (row == 0 ? 1f : 3.8f);
                    outline[j * 6 + row] = new Vector3(x, floor + y, z + (float)(rng.NextDouble() - 0.5) * 4f);
                }
            }
            for (int j = 1; j < 13; j++)
            for (int row = 1; row < 6; row++)
            {
                int d = j * 6 + row, a = d - 7, b = d - 6, c = d - 1;
                Face(a, c, b);
                Face(b, c, d);
            }
            for (int j = 1; j < 13; j++)
            {
                Vector3 crestA = outline[(j - 1) * 6 + 5], crestB = outline[j * 6 + 5];
                Vector3 backA = Behind(crestA), backB = Behind(crestB);
                Surface(crestA, crestB, backA);
                Surface(crestB, backB, backA);
            }
            CloseEnd(0);
            CloseEnd(12);
            return BuildMesh(verts, tris, colors);

            Vector3 Behind(Vector3 crest)
            {
                float x = crest.x + 31f;
                return new Vector3(x, ground(x, crest.z) - 1.2f, crest.z);
            }

            void CloseEnd(int j)
            {
                var back = Behind(outline[j * 6 + 5]);
                for (int row = 1; row < 6; row++)
                    Surface(outline[j * 6 + row - 1], outline[j * 6 + row], back);
            }

            void Face(int a, int b, int c)
            {
                if (Vector3.Cross(outline[b] - outline[a], outline[c] - outline[a]).x > 0f) (b, c) = (c, b);
                Surface(outline[a], outline[b], outline[c]);
            }

            void Surface(Vector3 a, Vector3 b, Vector3 c)
            {
                var color = (stone ?? new Color(0.48f, 0.40f, 0.34f)) * Mathf.Lerp(0.71f, 1.24f, (float)rng.NextDouble());
                int i = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);
                colors.Add(color); colors.Add(color); colors.Add(color);
                tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
            }
        }

        internal static Mesh BuildMesh(List<Vector3> verts, List<int> triangles, List<Color> colors = null)
        {
            var mesh = new Mesh();
            if (verts.Count > ushort.MaxValue) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(verts);
            if (colors != null) mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            return mesh;
        }
    }
}
