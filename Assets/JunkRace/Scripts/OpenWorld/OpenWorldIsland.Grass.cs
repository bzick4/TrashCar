using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        Material _GrassMaterial;
        Material _DenseGrassMaterial;
        const float DenseGrassTileSize = 24f;
        readonly Dictionary<long, MeshFilter> _DenseGrassChunks = new();
        readonly List<long> _DenseGrassToRemove = new();
        readonly Dictionary<long, MeshFilter> _GrassChunks = new();

        IEnumerable<object> StreamGrass(Vector2 center)
        {
            foreach (var step in StreamDenseGrass(center)) yield return step;
            foreach (var (key, root) in _SceneryChunks)
            {
                Unpack(key, out int cx, out int cz);
                float distance = (ChunkCenter(cx, cz) - center).sqrMagnitude;
                if (!_GrassChunks.ContainsKey(key) && distance < 475f * 475f)
                    _GrassChunks.Add(key, PlaceBiomeGrass(root.transform, cx, cz, SceneryChunkSize, 144, dense: false));
                else if (distance > 530f * 530f) RemoveGrass(key);
                yield return null;
            }
        }

        IEnumerable<object> StreamDenseGrass(Vector2 center)
        {
            float load = TouchControls.TouchMode ? 75f : 94f;
            float unload = load + 16f;
            int minX = Mathf.FloorToInt((center.x - load) / DenseGrassTileSize);
            int maxX = Mathf.FloorToInt((center.x + load) / DenseGrassTileSize);
            int minZ = Mathf.FloorToInt((center.y - load) / DenseGrassTileSize);
            int maxZ = Mathf.FloorToInt((center.y + load) / DenseGrassTileSize);
            for (int z = minZ; z <= maxZ; z++)
            for (int x = minX; x <= maxX; x++)
            {
                long key = ChunkKey(x, z);
                if (_DenseGrassChunks.ContainsKey(key) || DistanceSquared(x, z) > load * load) continue;
                _DenseGrassChunks.Add(key, PlaceBiomeGrass(transform, x, z, DenseGrassTileSize, 58, dense: true));
                yield return null;
            }

            _DenseGrassToRemove.Clear();
            foreach (long key in _DenseGrassChunks.Keys)
            {
                Unpack(key, out int x, out int z);
                if (DistanceSquared(x, z) > unload * unload) _DenseGrassToRemove.Add(key);
            }
            foreach (long key in _DenseGrassToRemove) RemoveGrass(key, _DenseGrassChunks);

            float DistanceSquared(int x, int z) =>
                (new Vector2((x + 0.5f) * DenseGrassTileSize, (z + 0.5f) * DenseGrassTileSize) - center).sqrMagnitude;
        }

        void RemoveGrass(long key) => RemoveGrass(key, _GrassChunks);

        void RemoveGrass(long key, Dictionary<long, MeshFilter> chunks)
        {
            if (!chunks.Remove(key, out var filter) || filter == null) return;
            Destroy(filter.sharedMesh);
            Destroy(filter.gameObject);
        }
        readonly Vector4[] _GrassVehicles = new Vector4[4];
        static readonly int GrassVehiclesId = Shader.PropertyToID("_GrassVehicles");

        void LateUpdate()
        {
            if (_GrassMaterial == null && _DenseGrassMaterial == null) return;
            int count = 0;
            foreach (var player in World.All())
            {
                if (player.Driving == null || count == _GrassVehicles.Length) continue;
                var p = player.Driving.transform.position;
                _GrassVehicles[count++] = new Vector4(p.x, p.y, p.z, 1f);
            }
            while (count < _GrassVehicles.Length) _GrassVehicles[count++] = Vector4.zero;
            if (_GrassMaterial != null) _GrassMaterial.SetVectorArray(GrassVehiclesId, _GrassVehicles);
            if (_DenseGrassMaterial != null) _DenseGrassMaterial.SetVectorArray(GrassVehiclesId, _GrassVehicles);
        }

        MeshFilter PlaceBiomeGrass(Transform parent, int cx, int cz, float tileSize, int cells, bool dense)
        {
            if (Layout == null || !Layout.Natural || _Terrain == null) return null;

            float x0 = cx * tileSize, z0 = cz * tileSize;
            var random = new System.Random(_ScenerySeed ^ (cx * 73856093) ^ (cz * 19349663));
            // Размещение по сиду, с отдельной дальностью загрузки для мелкой травы.
            float cell = tileSize / cells;
            var vertices = new List<Vector3>(1536);
            var triangles = new List<int>(2304);
            var colors = new List<Color32>(1536);
            var uv0 = new List<Vector2>(1536);

            var tile = new Rect(x0 - 14, z0 - 14, tileSize + 28, tileSize + 28);
            var ramps = _FreeJumpRamps.FindAll(at => tile.Contains(at));
            for (int gz = 0; gz < cells; gz++)
            for (int gx = 0; gx < cells; gx++)
            {
                float px = x0 + (gx + (float)random.NextDouble()) * cell;
                float pz = z0 + (gz + (float)random.NextDouble()) * cell;
                var p = new Vector2(px, pz);

                bool nearRamp = false;
                foreach (var at in ramps)
                    if ((at - p).sqrMagnitude < 14 * 14) { nearRamp = true; break; }
                if (nearRamp) continue;
                var biome = Layout.Biome(p);
                if (biome != RaceBiome.Forest && (!Layout.HasFoothills || biome != RaceBiome.Mountains)) continue;
                if (_MeadowCover != null)
                {
                    float cover = MeadowCover(p);
                    if (cover < 0.18f || cover < 0.93f && random.NextDouble() > cover) continue;
                }

                // Крупные природные пятна (~300 м) + мелкая вариация — не ровный ковёр.
                float patch = Mathf.PerlinNoise(px * 0.0035f + (_ScenerySeed & 1023) * 0.07f,
                    pz * 0.0035f + 17.3f);
                float fine = Mathf.PerlinNoise(px * 0.014f + 40f, pz * 0.014f - 11f);
                float patchWeight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 0.72f, patch));
                float density = Mathf.Lerp(0.40f, 0.92f, patchWeight) * Mathf.Lerp(0.80f, 1f, fine);

                float roadDist = Layout.RoadDistance(p, out _, out int roadIndex, out _);
                float verge = roadDist - IslandLayout.RoadHalfWidth(roadIndex == 1);
                float fringe = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(1f, 5f, verge));
                float riverDist = (Layout.HasRiverNetwork ? Layout.RiverDistance(p) : Mathf.Abs(p.y - Layout.RiverZ(p.x)));

                // Плотнее у обочин и берегов, но не на колеях/полотне.
                if (roadDist > 5f && roadDist < 32f) density = Mathf.Min(1f, density + 0.22f);
                if (riverDist > 9f && riverDist < 48f) density = Mathf.Min(1f, density + 0.20f);
                // The wider cards form a continuous base across the biome.
                // Patch noise varies only the extra close-range density and color.
                if (dense && random.NextDouble() > density) continue;

                // Не на дороге (колеи/асфальт-грунт), не на рельсе, не на свалке, не в тоннеле.
                if (verge < (dense ? 0.42f : 1.05f)) continue;
                if (fringe > 0)
                {
                    float clump = Mathf.PerlinNoise(px * 0.54f + 22f, pz * 0.54f + 31f);
                    if (verge < 0.48f + 1.5f * (1 - clump)) continue;
                }
                if (Layout.RailClearance(p) < 7f) continue;
                if (Layout.MainYardDistance(p) < 72f) continue;
                if (NearRoadTunnel(p, 14f)) continue;

                // Не в воде и не на мокром дне.
                if (Layout.InRiver(p)) continue;
                if (NearRegionalYard(p)) continue;

                float groundY = _Terrain.SampleHeight(new Vector3(px, 0f, pz)) + HeightOrigin;
                if (groundY < IslandLayout.SeaLevel + 0.35f) continue;
                Vector2 fromLake = (p - Layout.NearestLake(p, out float lakeY)) / Layout.LakeScale;
                if (Mathf.Abs(fromLake.x) <= 78f && Mathf.Abs(fromLake.y) <= 78f &&
                    groundY < lakeY + 0.35f) continue;
                if (riverDist < 10f && groundY < IslandLayout.RiverLevel + 0.4f) continue;

                // Голые скалы: крутой склон — без травы.
                var uv = (p + Vector2.one * IslandLayout.HalfSize) / (IslandLayout.HalfSize * 2f);
                float steepness = _Terrain.terrainData.GetSteepness(uv.x, uv.y);
                if (steepness > 48f) continue;

                float yaw = (float)random.NextDouble() * 360f;
                float scale = Mathf.Lerp(0.75f, 1.35f, (float)random.NextDouble());
                // Чуть ниже у скал, полнее на полянах.
                float heightScale = Mathf.Lerp(0.55f, 1f, 1f - Mathf.Clamp01(steepness / 48f)) * scale;
                heightScale *= Mathf.Lerp(1f, dense ? 1.24f : 0.85f, fringe);
                uint choice = unchecked((uint)(gx * 73856093 ^ gz * 19349663 ^ cx * 83492791 ^ cz * 297121507 ^ _ScenerySeed));
                choice ^= choice >> 16;
                uint roll = choice % 100;
                int variant = roll < 46 ? 0 : roll < 85 ? 1 : roll < 95 ? 2 : 3;
                float gold = _LandscapeMatte == null ? 0 : Mathf.Max(.43f + patchWeight * .45f,
                    1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(7f, 29f, roadDist)));
                AddGrassTuft(vertices, triangles, colors, uv0,
                    new Vector3(px, groundY - 0.015f, pz), yaw, heightScale, density, variant, dense, gold);
            }

            if (triangles.Count == 0) return null;

            var mesh = new Mesh { name = dense ? $"Густая трава {cx},{cz}" : $"Трава {cx},{cz}" };
            if (vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uv0);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            var bounds = mesh.bounds;
            bounds.Expand(1.5f);
            mesh.bounds = bounds;
            mesh.UploadMeshData(true);

            var go = new GameObject(mesh.name);
            go.transform.SetParent(parent, false);
            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;

            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = GrassMaterial(dense);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            // Each grass material fades its own distance. Small-prop culling would hide whole fields at once.
            return filter;
        }

        static void AddGrassTuft(List<Vector3> vertices, List<int> triangles, List<Color32> colors, List<Vector2> uv,
            Vector3 foot, float yaw, float scale, float density, int variant, bool dense, float gold)
        {
            float tintValue = Mathf.Lerp(1f, 0.86f, density);
            Color32 tint = new Color(tintValue, gold, 0, variant / 3f);
            int planes = dense ? 3 : 2;
            for (int plane = 0; plane < planes; plane++)
            {
                float angle = yaw * Mathf.Deg2Rad + plane * Mathf.PI / planes;
                var half = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * ((dense ? 0.24f : 0.65f) * scale);
                var top = Vector3.up * ((dense ? 0.39f : 0.49f) * scale);
                int n = vertices.Count;
                vertices.Add(foot - half); vertices.Add(foot + half);
                vertices.Add(foot - half + top); vertices.Add(foot + half + top);
                uv.Add(Vector2.zero); uv.Add(Vector2.right); uv.Add(Vector2.up); uv.Add(Vector2.one);
                colors.Add(tint); colors.Add(tint); colors.Add(tint); colors.Add(tint);
                triangles.Add(n); triangles.Add(n + 2); triangles.Add(n + 1);
                triangles.Add(n + 1); triangles.Add(n + 2); triangles.Add(n + 3);
            }
        }

        Material GrassMaterial(bool dense)
        {
            ref Material material = ref (dense ? ref _DenseGrassMaterial : ref _GrassMaterial);
            if (material != null) return material;
            var shader = Resources.Load<Shader>("Environment/MeadowGrass");
            material = Own(new Material(shader) { name = dense ? "Трава · ближняя" : "Трава · дальняя" });
            material.mainTexture = Resources.Load<Texture2D>("Environment/GrassTuft");
            Vector4 fade = dense
                ? (TouchControls.TouchMode ? new Vector4(35f, 53f, 0f, 0f) : new Vector4(44f, 69f, 0f, 0f))
                : new Vector4(168f, 238f, 0f, 0f);
            material.SetVector("_GrassFadeRange", fade);
            return material;
        }
    }
}
