using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        Material _LandscapeMatte, _PineMatte, _StoneMatte;

        void TintBenchmarkProp(GameObject model, Renderer[] renderers)
        {
            if (_LandscapeMatte == null || _Art.SurfaceShader == null) return;
            bool pine = model == _Art.BenchmarkPine;
            if (!pine && model != _Art.BenchmarkBoulder) return;
            ref Material material = ref (pine ? ref _PineMatte : ref _StoneMatte);
            if (material == null)
            {
                var source = renderers[0].sharedMaterial;
                if (pine && _alpineFirs != null && source != null && source.mainTexture != null)
                {
                    material = Own(new Material(_alpineFirs));
                    material.SetTexture("_BaseMap", source.mainTexture);
                    material.SetVector("_LandscapeSurface", new Vector4(6,0,0,1));
                }
                else
                {
                    material = LandscapeMaterial(pine && source != null ? source.mainTexture as Texture2D : null, Color.white);
                    material.color = pine ? new Color(0.53f, 0.57f, 0.40f) : new Color(0.45f, 0.40f, 0.35f);
                    if (material.HasProperty("_ShadowColor"))
                        material.SetColor("_ShadowColor", new Color(0.48f, 0.53f, 0.66f));
                }
            }
            foreach (var renderer in renderers) renderer.sharedMaterial = material;
        }
        readonly Dictionary<Transform, List<Mesh>> _SceneryMeshes = new();

        GameObject ChunkLandscape(Transform parent, Mesh mesh, string label, Material surface = null)
        {
            if (!_SceneryMeshes.TryGetValue(parent, out var meshes))
                _SceneryMeshes.Add(parent, meshes = new List<Mesh>());
            meshes.Add(mesh);
            mesh.name = label;
            var node = new GameObject(label);
            node.transform.SetParent(parent, false);
            node.AddComponent<MeshFilter>().sharedMesh = mesh;
            node.AddComponent<MeshRenderer>().sharedMaterial = surface != null ? surface : _LandscapeMatte != null ? _LandscapeMatte : _MountainMaterial;
            return node;
        }

        static Color CliffTint(RaceBiome biome) => biome switch
        {
            RaceBiome.Snow => new Color(0.49f, 0.58f, 0.71f),
            RaceBiome.Desert => new Color(0.65f, 0.35f, 0.18f),
            _ => new Color(0.48f, 0.40f, 0.34f)
        };

        bool TryBenchmarkCliff(Transform parent, Vector3 center, float yaw, float height, RaceBiome biome)
        {
            float scale = height / 44f;
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            // Recenter the reference wall on its footprint. Its original toe follows
            // the fixed benchmark road, which has no relation to the seeded road here.
            Vector3 World(float x, float z)
            {
                float toe = VisualBenchmark.RoadX(z) + VisualBenchmark.RoadHalfWidth(z) + 4.6f;
                return center + rotation * new Vector3(x - toe - 21f, 0, z - 41f) * scale;
            }
            var plan = new Vector2(center.x, center.z);
            float reach = 61 * scale;
            if (Layout.RoadDistance(plan, out _) < reach + 9 || Layout.RailClearance(plan) < reach + 9 ||
                Layout.RiverDistance(plan) < reach + 16 || Layout.LakeDistance(plan) < reach + 100 ||
                Layout.MainYardDistance(plan) < reach + 76 || NearRoadTunnel(plan, reach + 16)) return false;
            for (int i = 0; i < 4; i++)
                if (Vector2.Distance(plan, Layout.RegionalYard(i)) < reach + 24) return false;

            int seed = _ScenerySeed ^ Mathf.RoundToInt(center.x * 331) ^ Mathf.RoundToInt(center.z * 753);
            if (Layout.HasMountainRanges && height >= 27f && (biome == RaceBiome.Mountains || biome == RaceBiome.Snow))
            {
                var spur = VisualBenchmark.MakeMountain(center.x, center.z, height * 1.12f, height * 0.83f,
                    height, seed & 8191, biome == RaceBiome.Snow,
                    (x, z) => _Terrain.SampleHeight(new Vector3(x, 0, z)) + HeightOrigin);
                var foothill = ChunkLandscape(parent, spur, "Горный отрог", _alpinePeaks);
                foothill.AddComponent<MeshCollider>().sharedMesh = spur;
                AddFlightObstacle(foothill.transform, spur.bounds);
                return true;
            }
            var mesh = VisualBenchmark.MakeCliffMesh((x,z) => 0f, seed, CliffTint(biome));
            var points = mesh.vertices;
            for (int i = 0; i < points.Length; i++)
            {
                var v = points[i];
                var at = World(v.x, v.z);
                float floor = _Terrain.SampleHeight(at) + HeightOrigin;
                // Embed both feet in the actual slope, keep the crest continuous.
                float taper = Mathf.SmoothStep(1f, 0.10f, Mathf.InverseLerp(15, 50, Mathf.Abs(v.z - 41f)));
                float ridge = Mathf.Lerp(0.72f, 1.18f, Mathf.PerlinNoise(at.x * 0.09f, at.z * 0.09f));
                at.y = v.y < 0 ? floor - Mathf.Max(1.2f, -v.y * scale)
                    : Mathf.Lerp(floor, center.y, Mathf.Clamp01(v.y / 42f) * taper) + v.y * scale * taper * ridge;
                points[i] = at;
            }
            mesh.vertices = points;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var node = ChunkLandscape(parent, mesh, "Скальная стена", _alpineRock);
            node.AddComponent<MeshCollider>().sharedMesh = mesh;
            AddFlightObstacle(node.transform, mesh.bounds);
            return true;
        }

        void BuildBenchmarkScenery()
        {
            if (_Art == null || _Art.BenchmarkRoadShader == null) return;

            Vector2 origin = IslandLayout.BenchmarkValleyOrigin;
            var mesh = Own(VisualBenchmark.MakeCliffMesh((x, z) => GroundPoint(origin + new Vector2(x, z)).y));
            var node = new GameObject("Скальная стена эталонной долины");
            node.transform.SetParent(transform, false);
            node.transform.localPosition = new Vector3(origin.x, 0f, origin.y);
            node.AddComponent<MeshFilter>().sharedMesh = mesh;
            var material = Own(new Material(_Art.BenchmarkRoadShader));
            material.SetFloat("_WorldLighting", 1f);
            node.AddComponent<MeshRenderer>().sharedMaterial = _alpineRock != null ? _alpineRock : material;
            node.AddComponent<MeshCollider>().sharedMesh = mesh;
            BuildBenchmarkFirs(origin, _alpineFirs != null ? _alpineFirs : material);
        }

        void BuildBenchmarkFirs(Vector2 origin, Material material)
        {
            var rng = new System.Random(862);
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var colors = new List<Color>();
            var root = new GameObject("Хвойные группы эталонной долины");
            root.transform.SetParent(transform, false);
            for (int z = -25; z < 405; z += 9)
            for (int x = -264; x < 220; x += 9)
            {
                float px = x + (float)rng.NextDouble() * 8f;
                float pz = z + (float)rng.NextDouble() * 8f;
                Vector2 point = origin + new Vector2(px, pz);
                if (Layout.RoadDistance(point, out _) < 12f || Layout.RailClearance(point) < 9f ||
                    Layout.MainYardDistance(point) < 75f || NearRegionalYard(point) || Layout.InLake(point) || Layout.InRiver(point)) continue;
                float cliffToe = VisualBenchmark.RoadX(pz) + VisualBenchmark.RoadHalfWidth(pz) + 1f;
                if (pz >= -11f && pz <= 94f && px >= cliffToe && px <= cliffToe + 47f) continue;
                float noise = Mathf.PerlinNoise(px * 0.012f + 51f, pz * 0.011f + 71f);
                if (noise < 0.38f || rng.NextDouble() > noise * 0.93f) continue;
                Vector3 at = GroundPoint(point);
                float height = Mathf.Lerp(4.1f, 11f, (float)rng.NextDouble());
                VisualBenchmark.AddFir(vertices, triangles, colors, at - Vector3.up * 0.3f, height,
                    (float)rng.NextDouble() * Mathf.PI * 2f, rng);
                var collider = root.AddComponent<CapsuleCollider>();
                collider.center = at + Vector3.up * height * 0.38f;
                collider.height = height * 0.76f;
                collider.radius = height * 0.037f;
            }
            var mesh = Own(VisualBenchmark.BuildMesh(vertices, triangles, colors));
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            root.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        void BuildBenchmarkLake(Material material)
        {
            if (!Layout.RaisedLake) BuildLakeMesh(material,Layout.LakeCenter,Layout.LakeSurface);
            else foreach (var lake in Layout.Lakes) BuildLakeMesh(material,lake.center,lake.level);
        }

        void BuildLakeMesh(Material material, Vector2 center, float surface)
        {
            const int segments = 104;
            var vertices = new Vector3[segments + 1];
            var triangles = new int[segments * 3];
            vertices[0] = new Vector3(center.x, surface, center.y);
            for (int i = 0; i < segments; i++)
            {
                float angle = i * Mathf.PI * 2f / segments;
                Vector2 ray = new(Mathf.Cos(angle), Mathf.Sin(angle));
                float low = 0f, high = 135f;
                for (int step = 0; step < 10; step++)
                {
                    float mid = (low + high) * 0.5f;
                    if (Layout.InLake(center + ray * mid)) low = mid;
                    else high = mid;
                }
                Vector2 bank = center + ray * low;
                vertices[i + 1] = new Vector3(bank.x, surface, bank.y);
                triangles[i * 3 + 1] = (i + 1) % segments + 1;
                triangles[i * 3 + 2] = i + 1;
            }

            var mesh = Own(new Mesh { name = "Озеро эталонной долины", vertices = vertices, triangles = triangles });
            if (_alpineWater != null && material == _alpineWater)
            {
                // Fan interpolation follows each generated shoreline, including asymmetric lakes.
                var bankDistance = new Vector2[vertices.Length];
                bankDistance[0] = new Vector2(70f * Layout.LakeScale, 0f);
                mesh.uv = bankDistance;
            }
            mesh.RecalculateNormals();
            var node = new GameObject(mesh.name);
            node.transform.SetParent(transform, false);
            node.AddComponent<MeshFilter>().sharedMesh = mesh;
            node.AddComponent<MeshRenderer>().sharedMaterial = material;
        }
    }
}
