using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        Material _MountainMaterial;
        readonly List<(Vector2 center, float radius)> _Massifs = new();

        bool UnderMassif(Vector2 p)
        {
            foreach (var (center, radius) in _Massifs)
                if ((center - p).sqrMagnitude < radius * radius) return true;
            return false;
        }

        void BuildMountainRanges(int seed)
        {
            if (_Art == null || _Art.BenchmarkRoadShader == null) return;
            var material = _LandscapeMatte;
            if (material == null)
            {
                material = Own(new Material(_Art.BenchmarkRoadShader));
                material.SetFloat("_WorldLighting", 1);
            }
            _MountainMaterial = material;
            var rng = new System.Random(seed ^ 0x26fa72);
            float Range(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());
            float Floor(float x, float z) => _Terrain.SampleHeight(new Vector3(x, 0, z)) + HeightOrigin;
            var root = new GameObject("Горные хребты").transform;
            root.SetParent(transform, false);

            void Place(Mesh mesh, string label, bool solid)
            {
                mesh.name = label;
                var go = new GameObject(label);
                go.transform.SetParent(root, false);
                go.AddComponent<MeshFilter>().sharedMesh = Own(mesh);
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = _alpinePeaks != null ? _alpinePeaks : material;
                if (solid)
                {
                    go.AddComponent<MeshCollider>().sharedMesh = mesh;
                    AddFlightObstacle(go.transform, mesh.bounds);
                }
                else renderer.shadowCastingMode = ShadowCastingMode.Off;
            }

            // The playable interior uses the completed road, river, rail and yard layout.
            // Sample across the whole footprint: route indices only cover nearby cells.
            foreach (var biome in new[] { RaceBiome.Mountains, RaceBiome.Snow })
            {
                var sites = new List<(Vector2 p, float score)>();
                for (int z = -1536; z <= 1536; z += 96)
                for (int x = -1536; x <= 1536; x += 96)
                {
                    Vector2 p = new(x + Range(-27, 27), z + Range(-27, 27));
                    float h = Floor(p.x, p.y);
                    if (h < 37 || Layout.Biome(p) != biome) continue;
                    sites.Add((p, h + Range(0, 18)));
                }
                sites.Sort((a, b) => b.score.CompareTo(a.score));
                int count = 0;
                foreach (var (p, _) in sites)
                {
                    if (count == 9) break;
                    float radius = 0;
                    for (float size = 165; size >= 75; size -= 30)
                    {
                        if (!ClearMountainSite(p, size)) continue;
                        radius = size;
                        break;
                    }
                    if (radius == 0) continue;
                    bool snow = biome == RaceBiome.Snow;
                    float height = radius * Range(0.66f, snow ? 1.08f : 0.93f);
                    float rx = radius * 0.84f, rz = radius * Range(0.52f, 0.78f);
                    if (rng.Next(2) == 0) (rx, rz) = (rz, rx);
                    int peakSeed = rng.Next(10000);
                    var cluster = new CombineInstance[3];
                    cluster[0].mesh = VisualBenchmark.MakeMountain(p.x, p.y, rx, rz, height, peakSeed, snow, Floor);
                    for (int j = 1; j <= 2; j++)
                    {
                        float a = peakSeed * 0.13f + j * 2.45f;
                        var spur = p + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (radius * 0.49f);
                        cluster[j].mesh = VisualBenchmark.MakeMountain(spur.x, spur.y, radius * 0.42f,
                            radius * 0.38f, height * (j == 1 ? 0.64f : 0.44f), peakSeed + j, snow, Floor);
                    }
                    var mesh = new Mesh();
                    mesh.CombineMeshes(cluster, true, false);
                    foreach (var part in cluster) Destroy(part.mesh);
                    Place(mesh, snow ? "Снежная вершина" : "Скальный массив", true);
                    _Massifs.Add((p, radius * 0.71f));
                    count++;
                }
            }

            // Offshore ranges stay beyond the square playable terrain. Batch by arc
            // so the camera can cull the opposite side and never stream peaks in.
            const int sectors = 12, peaks = 8;
            float phase = Range(0, 6.28f);
            for (int sector = 0; sector < sectors; sector++)
            {
                var parts = new CombineInstance[peaks];
                for (int j = 0; j < peaks; j++)
                {
                    float angle = phase + (sector * peaks + j) * 2 * Mathf.PI / (sectors * peaks);
                    Vector2 direction = new(Mathf.Cos(angle), Mathf.Sin(angle));
                    float edge = IslandLayout.HalfSize / Mathf.Max(Mathf.Abs(direction.x), Mathf.Abs(direction.y));
                    Vector2 center = direction * (edge + Range(555, 735));
                    float saddle = Mathf.Pow(Mathf.Abs(Mathf.Cos(3 * angle + phase)), 3);
                    float height = Range(255, 535) - saddle * 145;
                    parts[j].mesh = VisualBenchmark.MakeMountain(center.x, center.y, Range(300, 414),
                        Range(280, 416), height, rng.Next(10000), true, (_, _) => IslandLayout.SeaLevel - 18);
                }
                var arc = new Mesh();
                arc.CombineMeshes(parts, true, false);
                foreach (var part in parts) Destroy(part.mesh);
                Place(arc, "Дальний снежный хребет", false);
            }
        }

        bool ClearMountainSite(Vector2 p, float radius)
        {
            if (Layout.MainYardDistance(p) < radius + 90 || NearRoadTunnel(p, radius + 28) ||
                Layout.LakeDistance(p) < radius + 110 ||
                Vector2.Distance(p, IslandLayout.Quarry) < radius + 140) return false;
            foreach (var (center, other) in _Massifs)
                if (Vector2.Distance(p, center) < radius + other) return false;
            foreach (var ramp in _FreeJumpRamps)
                if (Vector2.Distance(p, ramp) < radius + 56) return false;
            for (int i = 0; i < 4; i++)
                if (Vector2.Distance(p, Layout.RegionalYard(i)) < radius + 64) return false;
            int steps = Mathf.CeilToInt(radius / 20f);
            for (int z = -steps; z <= steps; z++)
            for (int x = -steps; x <= steps; x++)
            {
                Vector2 offset = new Vector2(x, z) * 20;
                if (offset.magnitude > radius + 10) continue;
                var at = p + offset;
                if (Layout.RoadDistance(at, out _) < 29 || Layout.RailClearance(at) < 25 ||
                    Layout.RiverDistance(at) < 35 || Layout.TryGorgeWater(at, out _) ||
                    _Terrain.SampleHeight(new Vector3(at.x, 0, at.y)) + HeightOrigin < IslandLayout.SeaLevel + 5)
                    return false;
            }
            return true;
        }
    }
}
