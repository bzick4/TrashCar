using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        // Keep a single byte per splat texel for grass placement during streaming.
        byte[] _MeadowCover;

        void PaintFoothills(TerrainData data, float[,,] weights, int seed)
        {
            const int grass = (int)RaceBiome.Forest - 1, stone = (int)RaceBiome.Mountains - 1;
            const int snow = (int)RaceBiome.Snow - 1;
            _MeadowCover = new byte[ColorResolution * ColorResolution];
            for (int z = 0; z < ColorResolution; z++)
            for (int x = 0; x < ColorResolution; x++)
            {
                float u = x / (ColorResolution - 1f), v = z / (ColorResolution - 1f);
                float slope = data.GetSteepness(u, v);
                Vector2 p = GridPoint(x, z, ColorResolution);
                float patch = Mathf.PerlinNoise(p.x * 0.012f + (seed & 511), p.y * 0.009f + 81);
                float rise = slope + (patch - 0.5f) * 24;
                float exposed = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(16, 43, rise));
                float meadow = (1 - exposed) * Mathf.SmoothStep(0, 0.85f, Mathf.InverseLerp(0.27f, 0.76f, patch));
                float change = weights[z,x,grass] * exposed - weights[z,x,stone] * meadow;
                float bareSnow = weights[z,x,snow] * exposed * 0.65f;
                weights[z,x,snow] -= bareSnow;
                weights[z,x,stone] += change + bareSnow;
                weights[z,x,grass] -= change;
                _MeadowCover[z * ColorResolution + x] = (byte)Mathf.RoundToInt(255 * Mathf.Clamp01(weights[z,x,grass]));
            }
        }

        float MeadowCover(Vector2 p)
        {
            const int last = ColorResolution - 1;
            Vector2 cell = (p / IslandLayout.HalfSize + Vector2.one) * (last * 0.5f);
            int x = Mathf.Clamp(Mathf.FloorToInt(cell.x), 0, last - 1);
            int z = Mathf.Clamp(Mathf.FloorToInt(cell.y), 0, last - 1);
            int i = z * ColorResolution + x;
            float Row(int j) => Mathf.Lerp(_MeadowCover[j], _MeadowCover[j + 1], cell.x - x);
            return Mathf.Lerp(Row(i), Row(i + ColorResolution), cell.y - z) / 255f;
        }

        void PlaceFoothills(Transform parent, int cx, int cz)
        {
            if (_MountainMaterial == null) return;
            var rng = new System.Random(_ScenerySeed ^ cx * 73856093 ^ cz * 19349663 ^ 0x1e722);
            float Range(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());
            var solid = new StoneBatch();
            var loose = new StoneBatch();
            var terrain = _Terrain.terrainData;
            const int cells = 8;
            for (int k = 0; k < cells * cells; k++)
            {
                Vector2 p = new Vector2(cx + (k % cells + Range(0.15f, 0.85f)) / cells,
                    cz + (k / cells + Range(0.15f, 0.85f)) / cells) * SceneryChunkSize;
                if (Mathf.Abs(p.x) > IslandLayout.HalfSize - 32 || Mathf.Abs(p.y) > IslandLayout.HalfSize - 32) continue;
                var biome = Layout.Biome(p);
                if (biome == RaceBiome.Desert) continue;
                var uv = (p / IslandLayout.HalfSize + Vector2.one) * 0.5f;
                Vector3 normal = terrain.GetInterpolatedNormal(uv.x, uv.y);
                float slope = Vector3.Angle(Vector3.up, normal);
                float threshold = biome == RaceBiome.Mountains ? 12 : biome == RaceBiome.Snow ? 21 : 26;
                if (slope < threshold || slope > 61 || GroundPoint(p).y < IslandLayout.LakeLevel + 2 ||
                    !Clear(p, 10) || UnderMassif(p)) continue;

                Vector2 down = new Vector2(normal.x, normal.z).normalized;
                Vector2 across = Vector2.Perpendicular(down);
                Color color = CliffTint(biome);
                float size = Range(2.3f, 5.8f) * Mathf.Lerp(0.68f, 1.25f, slope / 50f);
                int slabs = rng.Next(2, 5);
                for (int j = 0; j < slabs; j++)
                {
                    var at = p + across * ((j - (slabs - 1) * 0.5f) * size * 0.96f) + down * Range(-1, 1);
                    float width = size * Range(0.58f, 1);
                    if (!Clear(at, width * 1.3f)) continue;
                    solid.Add(this, at, down, width, width * Range(0.52f, 0.86f),
                        width * Range(0.54f, 1.05f), color, rng);
                }

                // A short fan of fragments gets wider and finer downhill.
                float sourceY = GroundPoint(p).y;
                for (int j = 0; j < 24; j++)
                {
                    float t = Range(0, 1);
                    var at = p + down * (size * 0.65f + t * 16) + across * Range(-1, 1) * (size + t * 7);
                    if (!Clear(at, 1) || GroundPoint(at).y >= sourceY) continue;
                    float width = Range(0.14f, 0.68f) * (1 - t * 0.65f);
                    loose.Add(this, at, down, width, width * Range(0.5f, 1), width * Range(0.36f, 0.72f), color, rng);
                }
            }

            if (solid.vertices.Count > 0)
            {
                var mesh = solid.Mesh();
                var node = ChunkLandscape(parent, mesh, "Скальные выступы", _alpineRock);
                node.AddComponent<MeshCollider>().sharedMesh = mesh;
            }
            if (loose.vertices.Count > 0)
            {
                var node = ChunkLandscape(parent, loose.Mesh(), "Каменная осыпь", _alpineRock);
                node.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
                if (_SmallDecorLayer >= 0) node.layer = _SmallDecorLayer;
            }

            bool Clear(Vector2 p, float radius)
            {
                if (Layout.RoadDistance(p, out _) < radius + 11 || Layout.RailClearance(p) < radius + 10 ||
                    Layout.RiverDistance(p) < radius + 18 || Layout.TryGorgeWater(p, out _) ||
                    Layout.LakeDistance(p) < 106 + radius || Layout.MainYardDistance(p) < 90 + radius ||
                    NearRegionalYard(p) || NearRoadTunnel(p, radius + 25) ||
                    Vector2.Distance(p, IslandLayout.Quarry) < 140) return false;
                foreach (var ramp in _FreeJumpRamps)
                    if (Vector2.Distance(p, ramp) < 45 + radius) return false;
                return true;
            }
        }

        sealed class StoneBatch
        {
            internal readonly List<Vector3> vertices = new();
            readonly List<int> indices = new();
            readonly List<Color> colors = new();
            readonly Vector3[] rim = new Vector3[5], foot = new Vector3[5];

            internal Mesh Mesh() => VisualBenchmark.BuildMesh(vertices, indices, colors);

            internal void Add(OpenWorldIsland island, Vector2 p, Vector2 down, float width, float depth,
                float height, Color tint, System.Random rng)
            {
                float Range(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());
                Vector2 across = Vector2.Perpendicular(down);
                var peak = island.GroundPoint(p) + Vector3.up * height;
                float start = Range(0, 1.2f);
                for (int i = 0; i < 5; i++)
                {
                    float a = start + i * Mathf.PI * 0.4f;
                    var offset = (across * (width * Mathf.Cos(a)) + down * (depth * Mathf.Sin(a))) * Range(0.78f, 1.06f);
                    var basePoint = island.GroundPoint(p + offset);
                    foot[i] = basePoint - Vector3.up * (depth * 0.85f);
                    rim[i] = Vector3.Lerp(basePoint, peak, Range(0.14f, 0.36f));
                    rim[i].y = Mathf.Max(basePoint.y, peak.y - height * Range(0.16f, 0.53f));
                }
                for (int i = 0; i < 5; i++)
                {
                    int j = (i + 1) % 5;
                    Face(peak, rim[i], rim[j]);
                    Face(rim[i], foot[i], foot[j]);
                    Face(rim[i], foot[j], rim[j]);
                }

                void Face(Vector3 a, Vector3 b, Vector3 c)
                {
                    int idx = vertices.Count;
                    Color shade = tint * Range(0.66f, 1.04f);
                    vertices.Add(a); vertices.Add(b); vertices.Add(c);
                    indices.Add(idx); indices.Add(idx + 1); indices.Add(idx + 2);
                    colors.Add(shade); colors.Add(shade); colors.Add(shade);
                }
            }
        }
    }
}
