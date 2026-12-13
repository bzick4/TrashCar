using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    sealed partial class OpenWorldIsland : MonoBehaviour
    {
        internal static OpenWorldIsland Active { get; private set; }
        const int HeightResolution = 513;
        const int ColorResolution = 256;
        const float HeightOrigin = -64f;
        const float VerticalSize = 360f;
        readonly List<Object> _OwnedAssets = new();
        OpenWorldLandscapeArt _Art;
        internal float DayCycleMinutes => _Art != null ? _Art.DayCycleMinutes : 30f;
        Terrain _Terrain;
        Texture2D _MatteGroundMask;
        public IslandLayout Layout { get; private set; }

        // A checkpoint is cheap. Only give up a frame when the time slice is spent.
        static System.Collections.IEnumerator InSlices(System.Collections.IEnumerator work, double seconds)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + seconds;
            while (work.MoveNext())
            {
                if (Time.realtimeSinceStartupAsDouble < deadline) continue;
                yield return null;
                deadline = Time.realtimeSinceStartupAsDouble + seconds;
            }
        }

        /// <summary>
        /// Покадровая сборка: разметка по шагам, heightmap полосами —
        /// WebGL не висит одним длинным вызовом на экране загрузки.
        /// </summary>
        public System.Collections.IEnumerator BuildAsync(OpenWorldSave world)
        {
            Layout = new IslandLayout(world.Seed, world.GeneratorVersion, deferBuild: true);
            var steps = InSlices(Layout.BuildSteps(), 0.012);
            while (steps.MoveNext())
                yield return steps.Current;

            GameLoading.WorldProgress(.25f);
            _Art = Resources.Load<OpenWorldLandscapeArt>("Environment/OpenWorldLandscapeArt");
            if (_Art != null && _Art.BenchmarkRoadShader != null)
            {
                _LandscapeMatte = Own(new Material(_Art.BenchmarkRoadShader) { name = "Benchmark · cliffs and firs" });
                _LandscapeMatte.SetFloat("_WorldLighting", 1f);
            }
            if (_Art != null && _Art.SkyPanorama != null) RenderSettings.skybox = _Art.SkyPanorama;
            var data = Own(new TerrainData
            {
                heightmapResolution = HeightResolution,
                alphamapResolution = ColorResolution,
                size = new Vector3(IslandLayout.HalfSize * 2f, VerticalSize, IslandLayout.HalfSize * 2f),
            });

            var heights = new float[HeightResolution, HeightResolution];
            for (int z = 0; z < HeightResolution; z++)
            {
                for (int x = 0; x < HeightResolution; x++)
                    heights[z, x] = (Layout.TerrainHeight(GridPoint(x, z, HeightResolution)) - HeightOrigin) / VerticalSize;
                if ((z & 7) == 7)
                {
                    GameLoading.WorldProgress(.25f + .25f * z / HeightResolution);
                    yield return null;
                }
            }
            data.SetHeights(0, 0, heights);
            if (_LandscapeMatte != null)
            {
                var lighting = InSlices(PrepareLighting(heights), .012);
                while (lighting.MoveNext()) yield return null;
            }
            yield return null;

            // URP Terrain читает гладкость из альфа-канала цветовой текстуры, если нет маски.
            _MatteGroundMask = Own(new Texture2D(1, 1, TextureFormat.RGBA32, false, true));
            _MatteGroundMask.SetPixel(0, 0, new Color(0f, 1f, 0f, 0f));
            _MatteGroundMask.Apply(false, true);

            data.terrainLayers = new[]
            {
                Layer(0, new Color(0.35f, 0.48f, 0.23f)),
                Layer(1, new Color(0.66f, 0.47f, 0.25f)),
                Layer(2, new Color(0.42f, 0.40f, 0.36f)),
                Layer(3, new Color(0.72f, 0.78f, 0.80f)),
                Layer(4, new Color(0.48f, 0.34f, 0.20f)),
            };
            var colors = new float[ColorResolution, ColorResolution, 5];
            for (int z = 0; z < ColorResolution; z++)
            for (int x = 0; x < ColorResolution; x++)
            {
                if (x == 0 && (z & 15) == 15)
                {
                    GameLoading.WorldProgress(.5f + .12f * z / ColorResolution);
                    yield return null;
                }
                Vector2 p = GridPoint(x, z, ColorResolution);
                float yardDistance = Layout.MainYardDistance(p);
                float yardWeight = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(49f, 73f, yardDistance));
                for (int i = 0; i < 4; i++)
                    yardWeight = Mathf.Max(yardWeight, 1f - Mathf.SmoothStep(0f, 1f,
                        Mathf.InverseLerp(12f, 25f, Vector2.Distance(p, Layout.RegionalYard(i)))));
                // Compacted earth still shows the local biome through the yard.
                yardWeight *= 0.62f;
                colors[z, x, 4] = yardWeight;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    Vector2 sample = p + new Vector2(dx, dz) * 32f;
                    var biome = Layout.Biome(sample);
                    float weight = (1f - yardWeight) / 9f;
                    if (biome == RaceBiome.Forest && Layout.InBenchmarkValley(sample))
                    {
                        float dry = Mathf.Lerp(0.13f, 0.45f, Mathf.PerlinNoise(sample.x * 0.013f, sample.y * 0.013f));
                        float rock = 0.83f * Mathf.SmoothStep(0f, 1f,
                            Mathf.InverseLerp(0.88f, 0.30f, Layout.BenchmarkMassif(sample)));
                        colors[z, x, (int)RaceBiome.Mountains - 1] += weight * rock;
                        colors[z, x, (int)RaceBiome.Desert - 1] += weight * (1f - rock) * dry;
                        weight *= (1f - rock) * (1f - dry);
                    }
                    colors[z, x, (int)biome - 1] += weight;
                }
            }
            if (Layout.HasFoothills) PaintFoothills(data, colors, world.Seed);
            data.SetAlphamaps(0, 0, colors);
            var terrain = Terrain.CreateTerrainGameObject(data);
            terrain.name = "Остров";
            terrain.transform.SetParent(transform);
            terrain.transform.position = new Vector3(-IslandLayout.HalfSize, HeightOrigin, -IslandLayout.HalfSize);
            _Terrain = terrain.GetComponent<Terrain>();
            var terrainCollider = terrain.GetComponent<TerrainCollider>();
            if (terrainCollider == null) terrainCollider = terrain.AddComponent<TerrainCollider>();
            terrainCollider.terrainData = data;
            terrainCollider.enabled = true;
            // Плоская свалка имеет отдельную опору для PhysX, пока браузер подготавливает TerrainCollider.
            var yardSupport = new GameObject("Коллизия грунта свалки");
            yardSupport.transform.SetParent(transform, false);
            yardSupport.transform.localPosition = Layout.MainYardOrigin + new Vector3(0f, -1.04f, -5f);
            yardSupport.AddComponent<BoxCollider>().size = new Vector3(124f, 2f, 136f);
            _Terrain.heightmapPixelError = Layout.RevisedCorridors ? 3f : 10f;
            // То же семейство шейдеров, что и у тестовых сцен: JunkRace/Toon Terrain,
            // если на арте не задан TerrainShader. Глобальный рендерер не меняем.
            var terrainShader = _Art != null && _Art.TerrainShader != null
                ? _Art.TerrainShader
                : Shader.Find("JunkRace/Toon Terrain");
            if (terrainShader != null)
            {
                var terrainMaterial = Own(new Material(terrainShader));
                // Дальняя трава — цвет земли: крупные природные пятна, матовый лесной тон.
                if (terrainMaterial.HasProperty("_GrassColor"))
                    terrainMaterial.SetColor("_GrassColor", new Color(0.40f, 0.55f, 0.26f, 1f));
                if (terrainMaterial.HasProperty("_DryGrassColor"))
                    terrainMaterial.SetColor("_DryGrassColor", new Color(0.68f, 0.62f, 0.34f, 1f));
                if (terrainMaterial.HasProperty("_PatchScale"))
                    terrainMaterial.SetFloat("_PatchScale", 0.0032f);
                if (terrainMaterial.HasProperty("_PatchStrength"))
                    terrainMaterial.SetFloat("_PatchStrength", 0.72f);
                OpenWorldGraphics.TintGround(terrainMaterial);
                _Terrain.materialTemplate = terrainMaterial;
            }

            yield return null;
            GameLoading.WorldProgress(.64f);
            var roads = InSlices(BuildRoads(), 0.012);
            while (roads.MoveNext()) yield return null;
            GameLoading.WorldProgress(.72f);
            yield return null;
            if (Layout.HasBenchmarkValley) BuildBenchmarkScenery();
            // Сначала скальные проезды (порталы/тоннели v7) — регистрируют _RoadTunnels,
            // затем общие тоннели не лезут в эти же секции.
            BuildRockPassArt();
            BuildRoadTunnels();
            BuildWater();
            GameLoading.WorldProgress(.78f);
            yield return null;
            BuildYardFence();
            PlaceYards(world);
            PlaceYardHangar();
            PlaceFreeJumpRamps(world.Seed);
            _FreeJumpRamps.Add(Layout.QuarryLip);
            foreach (var site in Layout.StuntSites()) _FreeJumpRamps.Add(site.at);
            if (Layout.HasMountainRanges) BuildMountainRanges(world.Seed);
            yield return null;
            _ScenerySeed = world.Seed;
            Active = this;
            RouteAirTraffic.BuildOpenWorld(this, world.Seed);
        }

        // Декоративные горы не имеют коллайдеров. Для самолёта учитываем их видимый объём.
        readonly List<(Transform owner, Bounds bounds)> flightObstacles = new();

        void AddFlightObstacle(Transform owner, Bounds bounds) => flightObstacles.Add((owner, bounds));

        internal void PruneFlightObstacles() => flightObstacles.RemoveAll(item => item.owner == null);

        internal float FlightObstacleHeight(Vector3 position)
        {
            float top = GroundPoint(new Vector2(position.x, position.z)).y;
            foreach (var (owner, bounds) in flightObstacles)
            {
                if (owner == null || !owner.gameObject.activeInHierarchy) continue;
                const float margin = 10f;
                if (Mathf.Abs(position.x - bounds.center.x) <= bounds.extents.x + margin &&
                    Mathf.Abs(position.z - bounds.center.z) <= bounds.extents.z + margin)
                    top = Mathf.Max(top, bounds.max.y);
            }
            return top;
        }

        public static (float grip, float drag) WheelContact(RaycastHit hit)
        {
            if (hit.collider is not TerrainCollider) return (1f, 1f);
            var island = hit.collider.GetComponentInParent<OpenWorldIsland>();
            if (island == null) return (1f, 1f);

            Vector2 point = new Vector2(hit.point.x, hit.point.z);
            // Вода — по координатам острова (включая поднятые броды).
            float depth = island.Layout.WaterDepth(point);
            var kind = island.Layout.SurfaceAt(point, hit.point.y, depth);
            return kind switch
            {
                // Брод: проезжаемо, но вода тормозит.
                IslandLayout.SurfaceKind.Ford => (0.72f, 1.8f),
                // Мелководье: сцепление падает, сопротивление высокое.
                IslandLayout.SurfaceKind.ShallowWater => (0.45f, 3.2f),
                // Грязь: проскальзывает, вязнет.
                IslandLayout.SurfaceKind.Mud => (0.48f, 3.4f),
                // Лёд: почти нет сцепления, но и почти нет сопротивления — машина скользит.
                IslandLayout.SurfaceKind.Ice => (0.22f, 1.1f),
                IslandLayout.SurfaceKind.Snow => (0.58f, 1.65f),
                IslandLayout.SurfaceKind.Sand => (0.72f, 2.2f),
                IslandLayout.SurfaceKind.Rock => (0.88f, 1.5f),
                _ => (0.82f, 1.8f),
            };
        }

        const float MainYardHalfWidth = 53f;
        const float MainYardFront = 52.6f;
        const float MainYardBack = 62.6f;
        const float RegionalYardHalfSize = 14f;

        System.Collections.IEnumerator BuildRoads()
        {
            var roads = new Material[4];
            Shader roadShader = _Art != null ? _Art.BenchmarkRoadShader : null;
            for (int i = 0; i < roads.Length; i++)
            {
                roads[i] = roadShader != null
                    ? Own(new Material(roadShader))
                    : LandscapeMaterial(_Art != null ? _Art.Roads[i] : null, new Color(0.43f, 0.34f, 0.25f));
                if (roadShader != null)
                {
                    roads[i].SetColor("_BaseColor", OpenWorldGraphics.RoadColor(i));
                    roads[i].SetFloat("_Road", 1f);
                }
            }
            var yardRoad = roadShader == null && _Art != null && _Art.YardRoad != null ? LandscapeMaterial(_Art.YardRoad, Color.white) : null;
            var shoulders = new Material[roads.Length];
            var layers = _Terrain.terrainData.terrainLayers;
            for (int i = 0; i < shoulders.Length; i++)
            {
                if (roadShader != null)
                {
                    var layer = layers[i];
                    var verge = shoulders[i] = Own(new Material(roads[i]));
                    verge.SetTexture("_BaseMap", layer.diffuseTexture);
                    verge.SetVector("_Verge", new Vector4(1f / layer.tileSize.x, 1f / layer.tileSize.y, IslandLayout.HalfSize, 1));
                    verge.SetVector("_GroundTint", layer.diffuseRemapMax);
                    continue;
                }
                shoulders[i] = LandscapeMaterial(layers[i].diffuseTexture, Color.white);
                shoulders[i].color = (Color)layers[i].diffuseRemapMax;
            }
            var junctions = Layout.RevisedCorridors ? new RoadSurfaceUnion() : null;
            var shoulderJobs = new List<System.Action>();
            var approaches = new List<(List<Vector3> points, float width)>();
            void BuildApproach(string label, List<Vector3> points, float width,
                Vector2 startDirection = default, Vector2 endDirection = default)
            {
                if (points.Count < 2) return;
                MakeStrip(label, points, width, roads[0], biomeMaterials: roads,
                    startDirection: startDirection, endDirection: endDirection, yardApproach: yardRoad, junctions: junctions);
                if (junctions == null) MakeRoadShoulders(points, width, shoulders, layers, startDirection, endDirection);
                else
                {
                    approaches.Add((points, width));
                    shoulderJobs.Add(() => MakeRoadShoulders(points, width, shoulders, layers, startDirection, endDirection, junctions));
                }
            }

            if (Layout.Natural)
            {
                // Publish the main strip first so side roads meet its edges.
                for (int order = 0; order < Layout.Roads.Count; order++)
                {
                    yield return null;
                    int i = junctions != null && order < 2 ? 1 - order : order;
                    var road = Layout.Roads[i];
                    var points = new List<Vector3>(road.Length);
                    foreach (var p in road)
                        points.Add(new Vector3(p.x, Layout.RoadSurfaceHeight(p, 0.16f), p.y));
                    float width = IslandLayout.RoadHalfWidth(i == 1);
                    Vector2 startDirection = Vector2.zero, endDirection = Vector2.zero;
                    if (i == 0 && TrimYardApproach(points, Layout.MainYard, Vector2.up, MainYardFront, fromStart: true))
                        startDirection = Vector2.up;
                    if (i >= 2 && i < 6)
                    {
                        Vector2 outward = RegionalEntrance(i - 2);
                        if (TrimYardApproach(points, Layout.RegionalYard(i - 2), outward, RegionalYardHalfSize, fromStart: false))
                            endDirection = -outward;
                    }
                    BuildApproach($"Дорога острова {i + 1}", points, width, startDirection, endDirection);
                }
                if (junctions != null)
                {
                    BuildRoundedJunctions(approaches, roads, junctions);
                    junctions.ClearGroundUnderPavement(_Terrain.terrainData, Layout);
                }
                foreach (var buildShoulders in shoulderJobs)
                {
                    yield return null;
                    buildShoulders();
                }
            }
            else
            {
                var circle = new List<Vector3>(361);
                for (int i = 0; i <= 360; i++) circle.Add(RingPoint(IslandLayout.RoadRadius, i * Mathf.Deg2Rad));
                float ringHalf = IslandLayout.RoadHalfWidth(true);
                MakeStrip("Кольцевая дорога", circle, ringHalf, roads[0], biomeMaterials: roads);
                MakeRoadShoulders(circle, ringHalf, shoulders, layers);
                for (int i = 0; i < 4; i++)
                {
                    Vector2 axis = IslandLayout.Axis(i);
                    var points = new List<Vector3>();
                    for (int distance = 48; distance <= IslandLayout.RegionalYardDistance; distance += 2)
                    {
                        Vector2 p = axis * distance;
                        points.Add(new Vector3(p.x, Layout.RoadSurfaceHeight(p, 0.10f), p.y));
                    }
                    float mainBoundary = axis.y > 0.5f ? MainYardFront :
                        axis.y < -0.5f ? MainYardBack : MainYardHalfWidth + 0.1f;
                    TrimYardApproach(points, Layout.MainYard, axis, mainBoundary, fromStart: true);
                    TrimYardApproach(points, Layout.RegionalYard(i), -axis, RegionalYardHalfSize, fromStart: false);
                    BuildApproach($"Подъезд {i + 1}", points, IslandLayout.RoadHalfWidth(false), axis, axis);
                }
            }
        }

        bool TrimYardApproach(List<Vector3> points, Vector2 center, Vector2 outward, float boundary, bool fromStart)
        {
            float Distance(Vector3 point) => Vector2.Dot(new Vector2(point.x, point.z) - center, outward) - boundary;
            int direction = fromStart ? 1 : -1;
            int inside = fromStart ? 0 : points.Count - 1;
            if (Distance(points[inside]) > 0f) return false;

            int outside = inside + direction;
            while (outside >= 0 && outside < points.Count && Distance(points[outside]) <= 0f)
            {
                inside = outside;
                outside += direction;
            }
            if (outside < 0 || outside >= points.Count)
            {
                points.Clear();
                return false;
            }

            float innerDistance = Distance(points[inside]);
            Vector3 seam = Vector3.Lerp(points[inside], points[outside],
                -innerDistance / (Distance(points[outside]) - innerDistance));
            if (fromStart) points.RemoveRange(0, inside);
            else points.RemoveRange(inside + 1, points.Count - inside - 1);

            int end = fromStart ? 0 : points.Count - 1;
            Vector2 seamPoint = new Vector2(seam.x, seam.z);
            float roadLift = Layout.RevisedCorridors ? 0.012f : 0.025f;
            points[end] = GroundPoint(seamPoint) + Vector3.up * roadLift;
            for (int i = end + direction; i >= 0 && i < points.Count; i += direction)
            {
                Vector2 position = new Vector2(points[i].x, points[i].z);
                float distance = Vector2.Distance(position, seamPoint);
                if (distance >= 38f) break;
                float profile = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(12f, 38f, distance));
                points[i] = Vector3.Lerp(GroundPoint(position) + Vector3.up * roadLift, points[i], profile);
            }
            return true;
        }

        Vector3 StripEdge(List<Vector3> points, int sample, float offset, Vector2 startDirection, Vector2 endDirection)
        {
            Vector2 seamDirection = sample == 0 ? startDirection : sample == points.Count - 1 ? endDirection : Vector2.zero;
            bool atGate = seamDirection.sqrMagnitude > 0f;
            Vector3 forward = atGate ? new Vector3(seamDirection.x, 0f, seamDirection.y) :
                points[Mathf.Min(sample + 1, points.Count - 1)] - points[Mathf.Max(sample - 1, 0)];
            int last = points.Count - 1;
            if (Layout.RevisedCorridors && (sample == 0 || sample == last) && last > 2 &&
                (points[0] - points[last]).sqrMagnitude < 0.0001f)
                forward = points[1] - points[last - 1];
            Vector3 edge = points[sample] + Vector3.Cross(Vector3.up, forward).normalized * offset;
            ConformAtGate(points[0], startDirection);
            ConformAtGate(points[points.Count - 1], -endDirection);
            return edge;

            void ConformAtGate(Vector3 gate, Vector2 outward)
            {
                if (outward == Vector2.zero) return;
                var delta = new Vector2(edge.x - gate.x, edge.z - gate.z);
                if (delta.sqrMagnitude > 38f * 38f) return;
                float depth = Mathf.Min(0f, Vector2.Dot(delta, outward));
                edge.x -= outward.x * depth;
                edge.z -= outward.y * depth;
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(12f, 38f, delta.magnitude));
                edge.y = Mathf.Lerp(GroundPoint(new Vector2(edge.x, edge.z)).y + (Layout.RevisedCorridors ? 0.012f : 0.025f), edge.y, blend);
            }
        }

        void MakeRoadShoulders(List<Vector3> road, float halfWidth, Material[] materials, TerrainLayer[] layers,
            Vector2 startDirection = default, Vector2 endDirection = default, RoadSurfaceUnion junctions = null)
        {
            bool blendVerge = materials[0].HasProperty("_Verge");
            float shoulderWidth = Layout.RevisedCorridors ? _Terrain.terrainData.heightmapScale.x * 1.8f : 5f;
            var vertices = new List<Vector3>(road.Count * 4);
            var uv = new List<Vector2>(road.Count * 4);
            var triangles = new[] { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 1; i < road.Count; i++)
                {
                    Vector3 innerA = StripEdge(road, i - 1, side * halfWidth, startDirection, endDirection);
                    Vector3 innerB = StripEdge(road, i, side * halfWidth, startDirection, endDirection);
                    Vector3 edgeA = StripEdge(road, i - 1, side * Width(i - 1), startDirection, endDirection);
                    Vector3 edgeB = StripEdge(road, i, side * Width(i), startDirection, endDirection);
                    Vector3 outerA = GroundPoint(new Vector2(edgeA.x, edgeA.z));
                    Vector3 outerB = GroundPoint(new Vector2(edgeB.x, edgeB.z));
                    var midpoint = (innerA + innerB) * 0.5f;
                    var p = new Vector2(midpoint.x, midpoint.z);
                    bool overWater = Layout.InRiver(p) && (Layout.HasRiverNetwork || !Layout.RevisedCorridors ||
                        Mathf.Min(outerA.y, outerB.y) < IslandLayout.RiverLevel + 0.15f);
                    if (overWater || Layout.RailAtRoadLevel(p, midpoint.y, 8f) ||
                        !Layout.RevisedCorridors && (Mathf.Abs(outerA.y - innerA.y) > 1.5f || Mathf.Abs(outerB.y - innerB.y) > 1.5f)) continue;
                    // Нижний край немного уходит под грунт, верхний совпадает с краем полотна.
                    outerA.y -= 0.025f;
                    outerB.y -= 0.025f;
                    int v = vertices.Count;
                    if (side < 0) vertices.AddRange(new[] { outerA, innerA, outerB, innerB });
                    else vertices.AddRange(new[] { innerA, outerA, innerB, outerB });
                    int biome = (int)Layout.Biome(p) - 1;
                    for (int j = 0; j < 4; j++)
                    {
                        var point = vertices[v + j];
                        if (blendVerge)
                        {
                            // Trim interpolates UVs at junctions. Store distance from the paved edge in metres.
                            Vector3 delta = point - (j < 2 ? innerA : innerB);
                            uv.Add(new Vector2(new Vector2(delta.x, delta.z).magnitude, 0));
                            continue;
                        }
                        var terrainPosition = new Vector2(point.x, point.z) + Vector2.one * IslandLayout.HalfSize;
                        uv.Add(Vector2.Scale(terrainPosition, new Vector2(1f / layers[biome].tileSize.x, 1f / layers[biome].tileSize.y)));
                    }
                    triangles[biome].AddRange(new[] { v, v + 2, v + 1, v + 1, v + 2, v + 3 });
                }
            }
            if (vertices.Count == 0) return;
            var mesh = Own(new Mesh { name = "Плавная обочина", subMeshCount = materials.Length });
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            for (int i = 0; i < materials.Length; i++) mesh.SetTriangles(triangles[i], i);
            mesh.RecalculateNormals();
            junctions?.Trim(mesh);
            var node = new GameObject(mesh.name);
            node.transform.SetParent(transform, false);
            node.AddComponent<MeshFilter>().sharedMesh = mesh;
            node.AddComponent<MeshRenderer>().sharedMaterials = materials;
            node.AddComponent<MeshCollider>().sharedMesh = mesh;

            float Width(int sample)
            {
                float distance = float.PositiveInfinity;
                if (startDirection != Vector2.zero) distance = Vector3.Distance(road[sample], road[0]);
                if (endDirection != Vector2.zero)
                    distance = Mathf.Min(distance, Vector3.Distance(road[sample], road[road.Count - 1]));
                return halfWidth + shoulderWidth * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(distance / 12f));
            }
        }

        /// <summary>
        /// Забор центральной свалки с проёмом для выезда.
        /// </summary>
        void BuildYardFence()
        {
            var fence = MaterialFor(new Color(0.62f, 0.60f, 0.57f));
            var post = MaterialFor(new Color(0.38f, 0.36f, 0.33f));
            const float half = MainYardHalfWidth, depth = 57.5f, height = 2.4f, thick = 0.22f;
            const float roadClearance = 8.5f;
            void Boundary(string label, Vector3 center, Vector3 normal, float length, bool front = false)
            {
                Vector3 along = Quaternion.LookRotation(normal) * Vector3.right;
                float start = -length * 0.5f;
                int steps = Mathf.CeilToInt(length / 0.25f);
                float step = length / steps;
                bool IsRoad(float offset)
                {
                    Vector3 p = Layout.MainYardOrigin + center + along * offset;
                    return Layout.RoadDistance(new Vector2(p.x, p.z), out _) < roadClearance;
                }
                void Segment(float from, float to)
                {
                    if (to - from < 0.5f) return;
                    BuildFenceSide(label, Layout.MainYardOrigin + center + along * ((from + to) * 0.5f),
                        normal, to - from, height, thick, fence);
                }

                float runStart = start;
                bool previous = IsRoad(start);
                for (int i = 1; i <= steps; i++)
                {
                    float offset = start + i * step;
                    bool road = IsRoad(offset);
                    if (road == previous) continue;
                    float edge = offset - step * 0.5f;
                    if (!previous) Segment(runStart, edge);
                    else if (front && runStart < 0f && edge > 0f)
                    {
                        Vector3 position = Layout.MainYardOrigin + center + along * ((runStart + edge) * 0.5f);
                        BuildYardArch(GroundPoint(new Vector2(position.x, position.z)), edge - runStart, post);
                    }
                    runStart = edge;
                    previous = road;
                }
                if (!previous) Segment(runStart, start + length);
            }
            Boundary("Забор свалки · Л", new Vector3(-half - 0.1f, 0f, -5f), Vector3.right, depth * 2f);
            Boundary("Забор свалки · П", new Vector3(half + 0.1f, 0f, -5f), Vector3.left, depth * 2f);
            Boundary("Забор свалки · Зад", new Vector3(0f, 0f, -MainYardBack), Vector3.forward, half * 2f);
            Boundary("Забор свалки · Перед", new Vector3(0f, 0f, MainYardFront), Vector3.back, half * 2f, front: true);
        }

        void BuildYardArch(Vector3 position, float opening, Material fallback)
        {
            var model = _Art != null ? _Art.YardArch : null;
            if (model != null)
            {
                var arch = new GameObject("Арка свалки");
                arch.transform.SetParent(transform, false);
                var instance = PlaceModel(model, arch.transform, Vector3.zero, Quaternion.identity, Vector3.one);
                var renderers = instance.GetComponentsInChildren<Renderer>();
                if (renderers.Length > 0)
                {
                    Bounds bounds = renderers[0].bounds;
                    foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
                    var scale = new Vector3((opening + 1.8f) / Mathf.Max(0.01f, bounds.size.x),
                        5.5f / Mathf.Max(0.01f, bounds.size.y), 1f);
                    arch.transform.localScale = scale;
                    arch.transform.position = position - Vector3.Scale(
                        new Vector3(bounds.center.x, bounds.min.y, bounds.center.z), scale);
                    return;
                }
                Destroy(arch);
            }

            foreach (int side in new[] { -1, 1 })
                MakeBox("Арка свалки · столб", position + new Vector3(side * (opening * 0.5f + 0.5f), 2.55f, 0f),
                    new Vector3(0.8f, 5.1f, 0.8f), fallback);
            MakeBox("Арка свалки · балка", position + Vector3.up * 5.05f,
                new Vector3(opening + 1.8f, 0.7f, 0.9f), fallback);
        }

        void BuildFenceSide(string label, Vector3 groundCenter, Vector3 normal, float length, float height,
            float thickness, Material fallback)
        {
            var wall = MakeBox(label, groundCenter + Vector3.up * (height * 0.5f),
                new Vector3(length, height, thickness), fallback);
            // Куб задаёт непрерывную коллизию, модель рисует секции и столбы.
            wall.transform.rotation = Quaternion.LookRotation(normal);
            var model = _Art != null ? _Art.YardFence : null;
            if (model == null) return;

            var groups = new Dictionary<Material, List<CombineInstance>>();
            var renderers = model.GetComponentsInChildren<MeshRenderer>();
            if (renderers.Length == 0) return;
            Bounds modelBounds = renderers[0].bounds;
            foreach (var renderer in renderers) modelBounds.Encapsulate(renderer.bounds);
            float sectionWidth = Mathf.Max(0.01f, modelBounds.size.x);
            float sectionHeight = Mathf.Max(0.01f, modelBounds.size.y);
            int count = Mathf.CeilToInt(length / sectionWidth);
            float step = length / count;
            var rotation = Quaternion.LookRotation(normal);
            Vector3 along = rotation * Vector3.right;
            foreach (var renderer in renderers)
            {
                var filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                var mesh = filter.sharedMesh;
                var materials = renderer.sharedMaterials;
                // Матрица включает импортированный поворот корня FBX.
                Matrix4x4 local = Matrix4x4.Translate(-new Vector3(modelBounds.center.x, modelBounds.min.y, modelBounds.center.z))
                    * renderer.localToWorldMatrix;
                for (int submesh = 0; submesh < Mathf.Min(mesh.subMeshCount, materials.Length); submesh++)
                {
                    Material material = materials[submesh];
                    if (material == null) continue;
                    if (!groups.TryGetValue(material, out var instances))
                        groups.Add(material, instances = new List<CombineInstance>());
                    for (int i = 0; i < count; i++)
                    {
                        Vector3 position = groundCenter + along * ((i + 0.5f) * step - length * 0.5f);
                        var section = Matrix4x4.TRS(position, rotation,
                            new Vector3(step / sectionWidth, height / sectionHeight, 0.48f));
                        instances.Add(new CombineInstance { mesh = mesh, subMeshIndex = submesh, transform = section * local });
                    }
                }
            }
            if (groups.Count == 0) return;

            // Один меш на материал и сторону свалки вместо рендера каждого пролёта.
            wall.GetComponent<MeshRenderer>().enabled = false;
            foreach (var (material, instances) in groups)
            {
                var mesh = Own(new Mesh { name = label, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 });
                mesh.CombineMeshes(instances.ToArray());
                var visual = new GameObject(label);
                visual.transform.SetParent(transform, false);
                visual.AddComponent<MeshFilter>().sharedMesh = mesh;
                visual.AddComponent<MeshRenderer>().sharedMaterial = MatteEnvironmentMaterial(material);
            }
        }

        void BuildWater()
        {
            bool benchmark = _Art != null && _Art.BenchmarkWaterShader != null;
            var water = benchmark ? Own(new Material(_Art.BenchmarkWaterShader) { name = "Benchmark · water" })
                : MaterialFor(new Color(0.20f, 0.49f, 0.54f));
            if (benchmark)
            {
                VisualBenchmark.ConfigureWater(water);
                water.SetColor("_DeepColor", new Color(.23f,.42f,.61f,.98f));
                water.SetFloat("_RippleStrength", .025f);
            }
            MakeWaterVisual("Море", Vector2.zero, IslandLayout.SeaLevel, Vector2.one * (benchmark ? 10000f : 4000f), water);
            var lake = !benchmark ? MaterialFor(new Color(0.16f, 0.37f, 0.56f)) : water;
            if (Layout.HasBenchmarkValley || Layout.RaisedLake) BuildBenchmarkLake(_alpineWater != null ? _alpineWater : lake);
            else MakeWaterVisual("Озеро", Layout.LakeCenter, IslandLayout.LakeLevel, new Vector2(155f, 155f), lake);
            if (Layout.Natural)
            {
                if (Layout.HasRiverNetwork)
                {
                    // Сеть рек по плану: каждое русло — лента на своём уровне (у земли, к морю).
                    foreach (var ch in Layout.Rivers)
                    {
                        if (ch.Path == null || ch.SurfaceY == null || ch.Path.Length < 2) continue;
                        var pts = new List<Vector3>(ch.Path.Length);
                        for (int i = 0; i < ch.Path.Length; i++)
                            pts.Add(new Vector3(ch.Path[i].x, ch.SurfaceY[i], ch.Path[i].y));
                        MakeStrip("Река", pts, ch.HalfWidth, water, collision: false);
                    }
                }
                else
                {
                    var river = new List<Vector3>();
                    for (int x = -(int)IslandLayout.HalfSize; x <= IslandLayout.HalfSize; x += 4)
                        river.Add(new Vector3(x, IslandLayout.RiverLevel, Layout.RiverZ(x)));
                    MakeStrip("Извилистая река", river, 13f, water, collision: false);
                }

                // Мелкая река в ущельях, где дорога идёт на мосту.
                foreach (var gorge in Layout.GorgeStreams)
                {
                    if (gorge.Path == null || gorge.Path.Length < 2) continue;
                    var stream = new List<Vector3>(gorge.Path.Length);
                    foreach (var p in gorge.Path)
                        stream.Add(new Vector3(p.x, gorge.WaterY, p.y));
                    MakeStrip("Река в ущелье", stream, 5.5f, water, collision: false);
                }
            }
            else
            {
                for (int x = -1480; x < 1480; x += 16)
                {
                    float center = x + 8;
                    MakeWaterVisual("Река", new Vector2(center, Layout.RiverZ(center)), IslandLayout.RiverLevel,
                        new Vector2(16f, 22f), water);
                }
            }
            WaterFx.Ensure();

            var bridge = MaterialFor(new Color(0.47f, 0.40f, 0.33f));
            if (Layout.Natural)
            {
                foreach (var (point, direction, length, halfWidth) in Layout.Bridges)
                {
                    bool rail = halfWidth < 2f;
                    // Высота колоды — по полотну дороги (не только радиус кольца).
                    float y = rail
                        ? IslandLayout.RoadElevation(IslandLayout.RailRadius)
                        : Layout.RoadSurfaceHeight(new Vector2(point.x, point.y), 0.16f);
                    var forward = new Vector3(direction.x, 0f, direction.y);
                    var center = new Vector3(point.x, y - 0.44f, point.y);
                    var deck = MakeBox("Пролёт моста", center, new Vector3(halfWidth * 2f + 0.35f, 0.8f, length), bridge);
                    deck.transform.rotation = Quaternion.LookRotation(forward);
                    // Дорожная лента сама держит машину, колода проходит под её криволинейным профилем.
                    if (!rail || Layout.RevisedCorridors) deck.GetComponent<Collider>().enabled = false;
                    if (rail && Layout.RevisedCorridors) deck.GetComponent<Renderer>().enabled = false;
                    var pier = MakeBox("Опора моста", new Vector3(point.x, y * 0.5f - 1f, point.y),
                        new Vector3(halfWidth * 1.6f, y + 2f, 2.4f), bridge);
                    pier.transform.rotation = deck.transform.rotation;
                    if (!rail || !Layout.RevisedCorridors) AddBridgeArt(deck, pier, center, forward, length, halfWidth * 2f + 0.35f, rail);
                }
                return;
            }
            BridgePiers(IslandLayout.RoadRadius, 4f, bridge);
            // Рельс уже (2.3 м) — колода с запасом, чтобы не проваливаться с краёв.
            BridgePiers(IslandLayout.RailRadius, 2.8f, bridge);
            float northZ = Layout.RiverZ(0f);
            float height = IslandLayout.RoadElevation(northZ);
            MakeBox("Опора моста через реку", new Vector3(0f, height * 0.5f, northZ),
                new Vector3(4f, height, 2.4f), bridge);
        }

        void BridgePiers(float radius, float width, Material material)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * Mathf.Sqrt(radius * radius - 141f * 141f);
                for (int i = 0; i < 4; i++)
                {
                    float z = Layout.RiverZ(x);
                    x = side * Mathf.Sqrt(radius * radius - z * z);
                }
                float y = IslandLayout.RoadElevation(radius);
                // Колода моста — несущая поверхность: её верх совпадает с покрытием дороги/рельса,
                // а ширина перекрывает ленту (у рельса она уже колоды — игрок раньше проваливался с краёв).
                var deck = MakeBox("Пролёт моста", new Vector3(x, y - 0.275f, Layout.RiverZ(x)),
                    new Vector3(width, 0.7f, 48f), material);
                deck.transform.rotation = Quaternion.LookRotation(new Vector3(-Layout.RiverZ(x), 0f, x));
                var pier = MakeBox("Бык моста", new Vector3(x, y * 0.5f, Layout.RiverZ(x)),
                    new Vector3(width * 0.75f, y, 2f), material);
                AddBridgeArt(deck, pier, deck.transform.position, deck.transform.forward, 48f, width,
                    Mathf.Approximately(radius, IslandLayout.RailRadius));
            }
        }

        void MakeWaterVisual(string label, Vector2 center, float elevation, Vector2 size, Material material)
        {
            var visual = MakeBox(label, new Vector3(center.x, elevation - 0.10f, center.y),
                new Vector3(size.x, 0.20f, size.y), material);
            var collider = visual.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
        }

        public bool TryWaterDepth(Vector3 p, out float depth)
        {
            float surface = 0f;
            bool covered = false;
            if (p.y <= IslandLayout.SeaLevel && Mathf.Abs(p.x) <= 2000f && Mathf.Abs(p.z) <= 2000f)
            {
                surface = IslandLayout.SeaLevel;
                covered = true;
            }
            else if (p.y <= Layout.LakeHeightAt(new Vector2(p.x,p.z)) && (Layout.HasBenchmarkValley || Layout.RaisedLake
                ? Layout.InLake(new Vector2(p.x, p.z))
                : Mathf.Abs(p.x - Layout.LakeCenter.x) <= 77.5f && Mathf.Abs(p.z - Layout.LakeCenter.y) <= 77.5f))
            {
                surface = Layout.LakeHeightAt(new Vector2(p.x,p.z));
                covered = true;
            }
            else if (Layout.HasRiverNetwork)
            {
                var plan = new Vector2(p.x, p.z);
                if (Layout.InRiver(plan))
                {
                    surface = Layout.RiverSurfaceNear(plan);
                    covered = p.y <= surface;
                }
            }
            else if (p.y <= IslandLayout.RiverLevel && (Layout.Natural || p.x >= -1480f && p.x < 1480f))
            {
                float center = Mathf.Floor((p.x + 1480f) / 16f) * 16f - 1472f;
                if (Layout.Natural ? Layout.InRiver(new Vector2(p.x, p.z)) : Mathf.Abs(p.z - Layout.RiverZ(center)) <= 11f)
                {
                    surface = IslandLayout.RiverLevel;
                    covered = true;
                }
            }
            depth = covered ? surface - p.y : 0f;
            return covered;
        }

        void PlaceYards(OpenWorldSave world)
        {
            for (int i = 0; i < 4; i++)
            {
                var point = Layout.RegionalYard(i);
                var yard = new GameObject($"Региональная свалка {i + 1}");
                yard.transform.SetParent(transform, false);
                yard.transform.position = GroundPoint(point);
                OpenWorldIdentity.Assign(yard, OpenWorldIdentity.PlacementId(world, $"yard/{i}"));
            }
        }

        Vector2 RegionalEntrance(int region)
        {
            if (!Layout.Natural) return -IslandLayout.Axis(region);
            var road = Layout.Roads[region + 2];
            return (road[Mathf.Max(0, road.Length - 5)] - road[road.Length - 1]).normalized;
        }

        internal Vector2 RegionalStockPoint(int region, int slot)
        {
            Vector2 forward = RegionalEntrance(region);
            Vector2 right = new Vector2(forward.y, -forward.x);
            return Layout.RegionalYard(region) + right * ((slot % 2 == 0 ? -1f : 1f) * (4f + (slot / 2 % 3) * 3f))
                + forward * (3f - slot / 6 * 3f);
        }

        internal List<JunkPile>[] BuildRegionalYards(List<JunkPile> templates)
        {
            var result = new List<JunkPile>[4];
            var material = MaterialFor(new Color(0.51f, 0.44f, 0.34f));
            for (int region = 0; region < result.Length; region++)
            {
                var center = Layout.RegionalYard(region);
                Vector2 forward = RegionalEntrance(region);
                Vector2 right = new Vector2(forward.y, -forward.x);
                Vector3 facing = new Vector3(forward.x, 0f, forward.y);
                Vector3 sideways = new Vector3(right.x, 0f, right.y);
                result[region] = new List<JunkPile>(2);

                void Fence(Vector2 point, Vector3 normal, float length)
                {
                    BuildFenceSide($"Региональная свалка {region + 1} · забор", GroundPoint(point),
                        normal, length, 2f, 0.2f, material);
                }

                Fence(center - forward * 14f, facing, 28f);
                Fence(center - right * 14f, sideways, 28f);
                Fence(center + right * 14f, -sideways, 28f);
                Fence(center + forward * RegionalYardHalfSize - right * 9.5f, -facing, 9f);
                Fence(center + forward * RegionalYardHalfSize + right * 9.5f, -facing, 9f);
                for (int j = 0; j < 2 && templates.Count > 0; j++)
                {
                    Vector2 point = center - forward * 8.5f + right * (j == 0 ? -8.5f : 8.5f);
                    var clone = Instantiate(templates[(region * 2 + j) % templates.Count], GroundPoint(point),
                        Quaternion.LookRotation(facing), transform);
                    clone.name = $"Региональная свалка {region + 1} · куча {j + 1}";
                    clone.ClearStash();
                    clone.transform.localScale *= 0.7f;
                    result[region].Add(clone);
                }
            }
            return result;
        }

        internal Vector3 GroundPoint(Vector2 point)
        {
            var position = new Vector3(point.x, 0f, point.y);
            position.y = _Terrain.SampleHeight(position) + HeightOrigin;
            return position;
        }

        // ---------------- Потоковая загрузка декораций ----------------

        /// <summary>Размер чанка декораций, м. Крупные объекты редкие — чанк крупный.</summary>
        const float SceneryChunkSize = 256f;
        const int SceneryPerChunk = 28;
        const float SceneryLoadRadius = 640f, SceneryUnloadRadius = 780f;
        const float SceneryStreamStep = 0.5f;

        readonly Dictionary<long, GameObject> _SceneryChunks = new();
        int _ScenerySeed;
        int _SmallDecorLayer = -1, _TreeDecorLayer = -1;
        Vector2 _LastSceneryCenter;
        bool _SceneryCentered;
        readonly List<long> _SceneryToRemove = new();

        System.Collections.IEnumerator SceneryStream()
        {
            var wait = new WaitForSeconds(SceneryStreamStep);
            while (true)
            {
                yield return wait;
                var work = InSlices(StreamScenery(), 0.004);
                while (work.MoveNext()) yield return null;
            }
        }

        internal void ApplySceneryCulling(Camera camera, StylizedAtmosphere atmosphere)
        {
            _SmallDecorLayer = LayerMask.NameToLayer("JR_DecorSmall");
            _TreeDecorLayer = LayerMask.NameToLayer("JR_DecorTrees");
            if (camera == null) return;
            if (Layout.HasMountainRanges) camera.farClipPlane = Mathf.Max(camera.farClipPlane, 6800f);
            float scale = TouchControls.TouchMode ? 0.78f : 1f;
            var distances = camera.layerCullDistances;
            if (_SmallDecorLayer >= 0) distances[_SmallDecorLayer] = atmosphere.SmallCullDistance * scale;
            if (_TreeDecorLayer >= 0) distances[_TreeDecorLayer] = (Layout.HasSlopeGroves ? Mathf.Max(440f, atmosphere.TreeCullDistance) : atmosphere.TreeCullDistance) * scale;
            camera.layerCullDistances = distances;
        }

        internal System.Collections.IEnumerator PrepareSpawnScenery()
        {
            var work = InSlices(StreamScenery(force: true), 0.012);
            while (work.MoveNext()) yield return null;
            // Keep a single writer for the chunk dictionaries.
            StartCoroutine(SceneryStream());
        }

        System.Collections.IEnumerator StreamScenery(bool force = false)
        {
            // У потокового декора коллайдеры выключены. Каждый клиент загружает только своё окружение.
            Vector2 center = Layout.MainYard;
            if (World.Local is Component local)
            {
                Vector3 position = local.transform.position;
                center = new Vector2(position.x, position.z);
            }

            const float moveThresholdSquared = 16f * 16f;
            if (!force && _SceneryCentered && (center - _LastSceneryCenter).sqrMagnitude < moveThresholdSquared) yield break;
            _SceneryCentered = true;
            _LastSceneryCenter = center;

            const float loadSquared = 720f * 720f;
            const float unloadSquared = SceneryUnloadRadius * SceneryUnloadRadius;
            int cx0 = Mathf.FloorToInt((center.x - SceneryLoadRadius) / SceneryChunkSize);
            int cz0 = Mathf.FloorToInt((center.y - SceneryLoadRadius) / SceneryChunkSize);
            int cx1 = Mathf.FloorToInt((center.x + SceneryLoadRadius) / SceneryChunkSize);
            int cz1 = Mathf.FloorToInt((center.y + SceneryLoadRadius) / SceneryChunkSize);
            for (int cx = cx0; cx <= cx1; cx++)
            for (int cz = cz0; cz <= cz1; cz++)
            {
                var key = ChunkKey(cx, cz);
                if (_SceneryChunks.ContainsKey(key) ||
                    (ChunkCenter(cx, cz) - center).sqrMagnitude > loadSquared) continue;
                LoadSceneryChunk(cx, cz, key);
                yield return null;
            }

            _SceneryToRemove.Clear();
            foreach (var pair in _SceneryChunks)
            {
                Unpack(pair.Key, out int cx, out int cz);
                if ((ChunkCenter(cx, cz) - center).sqrMagnitude > unloadSquared) _SceneryToRemove.Add(pair.Key);
            }
            foreach (var key in _SceneryToRemove)
            {
                RemoveGrass(key);
                if (_SceneryMeshes.Remove(_SceneryChunks[key].transform, out var meshes))
                    foreach (var mesh in meshes) Destroy(mesh);
                Destroy(_SceneryChunks[key]);
                _SceneryChunks.Remove(key);
            }
            foreach (var step in StreamGrass(center)) yield return step;
        }

        void LoadSceneryChunk(int cx, int cz, long key)
        {
            var root = new GameObject($"Декор {cx},{cz}");
            root.transform.SetParent(transform, false);
            _SceneryChunks[key] = root;
            PlaceRiverStones(root.transform, cx, cz);
            PlaceForestSlopeTrees(root.transform, cx, cz);

            // Свой генератор на чанк: одинаковый seed и координаты — одинаковый лес у всех.
            var random = new System.Random(_ScenerySeed ^ (cx * 73856093) ^ (cz * 19349663));
            float x0 = cx * SceneryChunkSize, z0 = cz * SceneryChunkSize;
            var ridges = new List<Vector2>(3);
            for (int i = 0; i < SceneryPerChunk + 14; i++)
            {
                var p = new Vector2(x0 + (float)random.NextDouble() * SceneryChunkSize,
                                    z0 + (float)random.NextDouble() * SceneryChunkSize);
                bool roadside = i >= SceneryPerChunk;
                if (roadside && Layout.Natural)
                {
                    float distance = Layout.RoadDistance(p, out _);
                    if (distance < 23f || distance > 55f) continue;
                }
                else if (roadside)
                {
                    float offset = Mathf.Lerp(31f, 48f, (float)random.NextDouble());
                    if (Mathf.Abs(p.x) > Mathf.Abs(p.y)) p.y = p.y < 0f ? -offset : offset;
                    else p.x = p.x < 0f ? -offset : offset;
                    if (p.x < x0 || p.x >= x0 + SceneryChunkSize || p.y < z0 || p.y >= z0 + SceneryChunkSize ||
                        p.magnitude > IslandLayout.RegionalYardDistance - 24f) continue;
                }
                float radius = p.magnitude;
                bool nearRoad = Layout.Natural ? Layout.RoadDistance(p, out _) < 24f :
                    Mathf.Abs(radius - IslandLayout.RoadRadius) < 16f ||
                    radius < 700f && Mathf.Min(Mathf.Abs(p.x), Mathf.Abs(p.y)) < 24f;
                if (UnderMassif(p) || Layout.MainYardDistance(p) < 110f || Layout.RailClearance(p) < 20f || nearRoad ||
                    (Layout.HasRiverNetwork ? Layout.RiverDistance(p) : Mathf.Abs(p.y - Layout.RiverZ(p.x))) < 28f) continue;
                float height = _Terrain.SampleHeight(new Vector3(p.x, 0f, p.y)) + HeightOrigin;
                if (height < IslandLayout.LakeLevel + 0.5f || Layout.RaisedLake && Layout.InLake(p)) continue;
                var position = new Vector3(p.x, height, p.y);
                var biome = Layout.Biome(p);
                if (_Art == null || roadside && biome != RaceBiome.Forest && biome != RaceBiome.Snow) continue;
                bool ridge = !roadside && i < 5 && radius > 300f &&
                    (biome == RaceBiome.Mountains || biome == RaceBiome.Snow || biome == RaceBiome.Desert);
                if (Layout.Natural)
                {
                    bool nearYard = false;
                    for (int yard = 0; yard < 4; yard++)
                        nearYard |= (p - Layout.RegionalYard(yard)).sqrMagnitude < 60f * 60f;
                    if (nearYard || NearRoadTunnel(p, ridge ? 56f : 30f) || ridge && (Layout.RoadDistance(p, out _) < 88f || Layout.RailClearance(p) < 75f)) continue;
                }
                else if (ridge && Mathf.Min(Mathf.Abs(p.x), Mathf.Abs(p.y)) < 85f) continue;
                if (ridge && (ridges.Count >= 3 || ridges.Exists(at => (p - at).sqrMagnitude < 78f * 78f))) continue;
                float rampClearance = ridge ? 90f : 48f;
                if (_FreeJumpRamps.Exists(at => (p - at).sqrMagnitude < rampClearance * rampClearance)) continue;
                if (biome == RaceBiome.Forest && Layout.InBenchmarkValley(p)) continue;
                var models = biome switch
                {
                    RaceBiome.Forest => _Art.Forest,
                    RaceBiome.Snow => ridge ? _Art.SnowMountains : _Art.Snow,
                    RaceBiome.Mountains => _Art.Mountains,
                    _ => _Art.Desert,
                };
                if (models.Length == 0) continue;

                float targetHeight = ridge ? Mathf.Lerp(biome == RaceBiome.Desert ? 14f : 28f,
                    biome == RaceBiome.Desert ? 29f : 54f, (float)random.NextDouble())
                    : biome == RaceBiome.Forest || biome == RaceBiome.Snow ? Mathf.Lerp(5f, 11f, (float)random.NextDouble())
                    : Mathf.Lerp(1.5f, 4.5f, (float)random.NextDouble());
                var model = models[random.Next(models.Length)];
                float angle = random.Next(360);
                if (!roadside) SelectEnvironmentProp(biome, i, cx, cz, ridge, ref model, ref targetHeight);
                int renderLayer = ridge ? -1 : targetHeight < 4.5f ? _SmallDecorLayer :
                    biome == RaceBiome.Forest || biome == RaceBiome.Snow ? _TreeDecorLayer : -1;
                // SelectEnvironmentProp мог сменить model на вариант (Boulder, DesertRock…):
                // без этого часть деревьев/камней оставалась без коллизии.
                bool tree = !ridge && (biome == RaceBiome.Forest || biome == RaceBiome.Snow) &&
                    (System.Array.IndexOf(models, model) >= 0 || model == _Art.Boulder ||
                     model == _Art.WinterBoulder);
                bool rock = ridge || biome == RaceBiome.Mountains || model == _Art.Boulder ||
                    model == _Art.WinterBoulder || model == _Art.DesertRock || model == _Art.DesertCliff ||
                    model == _Art.Cliff || model == _Art.WinterCliff || model == _Art.RiverStones ||
                    model == _Art.WinterRiverStones || model == _Art.DesertWash;
                // Крупный декор без явного флага (пустынные «деревья» и т.п.) — тоже твёрдый.
                bool bulky = !ridge && targetHeight >= 2.2f;
                if (_LandscapeMatte != null)
                {
                    // The rail index covers only a narrow band beside the track.
                    // A center-only query can miss a track under a broad foothill.
                    if (Layout.HasMountainRanges && ridge && targetHeight >= 27f &&
                        (biome == RaceBiome.Mountains || biome == RaceBiome.Snow) &&
                        !ClearMountainSite(p, targetHeight * 1.32f)) continue;
                    if (ridge && TryBenchmarkCliff(root.transform, position, angle, targetHeight, biome))
                    {
                        ridges.Add(p);
                        continue;
                    }
                    if (tree && !rock && biome == RaceBiome.Forest && _Art.BenchmarkPine != null)
                        model = _Art.BenchmarkPine;
                    if (model == _Art.Boulder && _Art.BenchmarkBoulder != null) model = _Art.BenchmarkBoulder;
                }
                PlaceEnvironmentProp(model, root.transform, position, angle, targetHeight, renderLayer,
                    embedOnSlope: ridge,
                    treeCollision: tree || bulky && !rock && biome != RaceBiome.Mountains,
                    rockCollision: rock || bulky && !tree);
                if (ridge) ridges.Add(p);
            }

            PlaceTurnRocks(root.transform, cx, cz);
            if (Layout.HasFoothills) PlaceFoothills(root.transform, cx, cz);
        }

        /// <summary>
        /// Крупные угловатые скалы у поворотов дороги: меняют вид с камеры,
        /// коллизия — там, куда реально можно доехать (не на полотне).
        /// </summary>
        void PlaceTurnRocks(Transform parent, int cx, int cz)
        {
            if (_Art == null || !Layout.Natural) return;
            float x0 = cx * SceneryChunkSize, z0 = cz * SceneryChunkSize;
            var random = new System.Random(_ScenerySeed ^ (cx * 8191) ^ (cz * 4093));
            int placed = 0;
            const int maxRocks = 6;

            for (int r = 0; r < Layout.Roads.Count && placed < maxRocks; r++)
            {
                var road = Layout.Roads[r];
                for (int i = 2; i + 2 < road.Length && placed < maxRocks; i += 4)
                {
                    Vector2 a = road[i - 1], b = road[i], c = road[i + 2];
                    Vector2 ab = b - a, bc = c - b;
                    float la = ab.magnitude, lc = bc.magnitude;
                    if (la < 1f || lc < 1f) continue;
                    float turn = Vector2.Angle(ab, bc);
                    if (turn < 28f) continue; // только заметные повороты
                    if (b.x < x0 || b.x >= x0 + SceneryChunkSize || b.y < z0 || b.y >= z0 + SceneryChunkSize) continue;
                    if (Layout.RoadDistance(b, out _) > 70f) continue;
                    if (Layout.RailClearance(b) < 24f) continue;

                    // Скала с внешней стороны поворота, в 28–45 м от оси — не на дороге.
                    Vector2 normal = new Vector2(-bc.y, bc.x).normalized;
                    float side = Vector2.Dot(normal, ab) >= 0f ? 1f : -1f;
                    float dist = 28f + (float)random.NextDouble() * 17f;
                    var p = b + normal * side * dist;
                    if (UnderMassif(p) || Layout.RoadDistance(p, out _) < 22f) continue;
                    if (Layout.RaisedLake && (Layout.LakeDistance(p) < 110f ||
                        _FreeJumpRamps.Exists(at => (p - at).sqrMagnitude < 65f * 65f))) continue;
                    if (Layout.RailClearance(p) < 18f) continue;
                    if ((Layout.HasRiverNetwork ? Layout.RiverDistance(p) : Mathf.Abs(p.y - Layout.RiverZ(p.x))) < 30f) continue;

                    var biome = Layout.Biome(p);
                    GameObject model = biome switch
                    {
                        RaceBiome.Mountains => _Art.Cliff,
                        RaceBiome.Snow => _Art.WinterCliff,
                        RaceBiome.Desert => _Art.DesertCliff,
                        _ => _Art.Boulder,
                    };
                    if (model == null) continue;
                    var position = GroundPoint(p);
                    if (position.y < IslandLayout.LakeLevel + 1f) continue;
                    float yaw = random.Next(360);
                    float height = 9f + (float)random.NextDouble() * 14f;
                    float facing = Mathf.Atan2(b.y - p.y, p.x - b.x) * Mathf.Rad2Deg;
                    if (_LandscapeMatte == null || !TryBenchmarkCliff(parent, position, facing, height, biome))
                        PlaceEnvironmentProp(model, parent, position, yaw, height, -1, embedOnSlope: true, rockCollision: true);
                    placed++;
                }
            }
        }

        static long ChunkKey(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

        static void Unpack(long key, out int cx, out int cz)
        {
            cx = (int)(key >> 32);
            cz = (int)(key & 0xFFFFFFFF);
        }

        Vector2 ChunkCenter(int cx, int cz) =>
            new Vector2((cx + 0.5f) * SceneryChunkSize, (cz + 0.5f) * SceneryChunkSize);

        public GameObject MakeBox(string label, Vector3 center, Vector3 size, Material material)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = label;
            box.transform.SetParent(transform);
            box.transform.localPosition = center;
            box.transform.localScale = size;
            box.GetComponent<Renderer>().sharedMaterial = material;
            return box;
        }

        public void MakeStrip(string label, List<Vector3> points, float halfWidth, Material material, bool collision = true, Material[] biomeMaterials = null, bool visible = true,
            Vector2 startDirection = default, Vector2 endDirection = default, Material yardApproach = null) =>
            MakeStrip(label, points, halfWidth, material, null, collision, biomeMaterials, visible,
                startDirection, endDirection, yardApproach);

        void MakeStrip(string label, List<Vector3> points, float halfWidth, Material material, RoadSurfaceUnion junctions, bool collision = true,
            Material[] biomeMaterials = null, bool visible = true, Vector2 startDirection = default,
            Vector2 endDirection = default, Material yardApproach = null)
        {
            var vertices = new Vector3[points.Count * 2];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[(points.Count - 1) * 6];
            const float textureTile = 9f;
            float along = 0f;
            for (int i = 0; i < points.Count; i++)
            {
                vertices[i * 2] = StripEdge(points, i, -halfWidth, startDirection, endDirection);
                vertices[i * 2 + 1] = StripEdge(points, i, halfWidth, startDirection, endDirection);
                if (i > 0) along += Vector3.Distance(points[i - 1], points[i]);
                uv[i * 2] = new Vector2(0f, along / textureTile);
                uv[i * 2 + 1] = new Vector2(1f, along / textureTile);
                if (i == points.Count - 1) continue;
                int v = i * 2, t = i * 6;
                triangles[t] = v;
                triangles[t + 1] = v + 2;
                triangles[t + 2] = v + 1;
                triangles[t + 3] = v + 1;
                triangles[t + 4] = v + 2;
                triangles[t + 5] = v + 3;
            }
            var mesh = Own(new Mesh { name = label, vertices = vertices, uv = uv });
            if (biomeMaterials == null) mesh.triangles = triangles;
            else
            {
                bool hasYardApproach = yardApproach != null && (startDirection != Vector2.zero || endDirection != Vector2.zero);
                int yardSubmesh = biomeMaterials.Length;
                var sections = new List<int>[yardSubmesh + (hasYardApproach ? 1 : 0)];
                for (int i = 0; i < sections.Length; i++) sections[i] = new List<int>();
                for (int i = 0; i < points.Count - 1; i++)
                {
                    Vector3 center = (points[i] + points[i + 1]) * 0.5f;
                    const float yardApproachLength = 24f;
                    var at = new Vector2(center.x, center.z);
                    float distance = (uv[i * 2].y + uv[(i + 1) * 2].y) * (textureTile * 0.5f);
                    bool useYardRoad = hasYardApproach &&
                        ((startDirection != Vector2.zero && distance <= yardApproachLength) ||
                         (endDirection != Vector2.zero && along - distance <= yardApproachLength));
                    var section = sections[useYardRoad ? yardSubmesh : (int)Layout.Biome(at) - 1];
                    for (int j = 0; j < 6; j++) section.Add(triangles[i * 6 + j]);
                }
                mesh.subMeshCount = sections.Length;
                for (int i = 0; i < sections.Length; i++) mesh.SetTriangles(sections[i], i);
                if (hasYardApproach)
                {
                    var materials = new Material[sections.Length];
                    System.Array.Copy(biomeMaterials, materials, yardSubmesh);
                    materials[yardSubmesh] = yardApproach;
                    biomeMaterials = materials;
                }
            }
            mesh.RecalculateNormals();
            junctions?.Trim(mesh);
            var node = new GameObject(label);
            node.transform.SetParent(transform, false);
            node.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = node.AddComponent<MeshRenderer>();
            renderer.enabled = visible;
            if (biomeMaterials != null) renderer.sharedMaterials = biomeMaterials;
            else renderer.sharedMaterial = material;
            if (collision) node.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        public Material MaterialFor(Color color)
        {
            var shader = _Art != null ? _Art.LitShader : null;
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var material = Own(new Material(shader) { color = color });
            material.SetFloat("_Smoothness", 0f);
            return material;
        }

        Material LandscapeMaterial(Texture2D texture, Color fallback)
        {
            if (_Art == null || _Art.SurfaceShader == null)
            {
                var matte = MaterialFor(fallback);
                SetMatteEnvironment(matte);
                return matte;
            }
            var material = Own(new Material(_Art.SurfaceShader) { color = texture != null ? Color.white : fallback });
            material.mainTexture = texture;
            material.SetFloat("_SpecStrength", 0f);
            material.SetFloat("_RimStrength", 0f);
            return material;
        }

        TerrainLayer Layer(int biome, Color color)
        {
            Texture2D diffuse = _Art == null ? null : biome == 4 ? _Art.Yard : _Art.Grounds[biome];
            if (biome == 4)
            {
                diffuse = Own(OpenWorldGraphics.MakeGranite(new Color(0.19f, 0.12f, 0.075f),
                    new Color(0.34f, 0.235f, 0.15f)));
            }
            bool natural = biome is 0 or 1 or 3;
            if (natural) diffuse = Own(OpenWorldGraphics.MakeGround((RaceBiome)(biome + 1)));
            bool granite = Layout.HasMountainRanges &&
                biome == (int)RaceBiome.Mountains - 1;
            if (granite) diffuse = Own(OpenWorldGraphics.MakeGranite());
            if (diffuse != null)
                return Own(new TerrainLayer
                {
                    diffuseTexture = diffuse,
                    tileSize = Vector2.one * (natural || granite ? OpenWorldGraphics.MeadowSpan : biome == 4 ? 48f : 24f),
                    smoothness = 0f,
                    metallic = 0f,
                    maskMapTexture = _MatteGroundMask,
                    diffuseRemapMax = Layout.HasMountainRanges &&
                        biome == (int)RaceBiome.Snow - 1 ? new Vector4(0.61f, 0.68f, 0.78f, 1) : Vector4.one,
                });
            var texture = Own(new Texture2D(1, 1));
            texture.SetPixel(0, 0, color);
            texture.Apply();
            return Own(new TerrainLayer { diffuseTexture = texture, tileSize = Vector2.one * 16f, maskMapTexture = _MatteGroundMask });
        }

        static Vector2 GridPoint(int x, int z, int resolution) =>
            (new Vector2(x, z) / (resolution - 1) * 2f - Vector2.one) * IslandLayout.HalfSize;

        public static Vector3 RingPoint(float radius, float angle) =>
            new Vector3(radius * Mathf.Cos(angle), IslandLayout.RoadElevation(radius) + 0.1f, radius * Mathf.Sin(angle));

        internal Mesh OwnRailMesh(Mesh mesh) => Own(mesh);

        T Own<T>(T asset) where T : Object
        {
            _OwnedAssets.Add(asset);
            return asset;
        }

        void OnDestroy()
        {
            ReleaseLighting();
            if (Active == this) Active = null;
            foreach (var filter in _GrassChunks.Values)
                if (filter != null) Destroy(filter.sharedMesh);
            foreach (var filter in _DenseGrassChunks.Values)
                if (filter != null) Destroy(filter.sharedMesh);
            foreach (var meshes in _SceneryMeshes.Values)
                foreach (var mesh in meshes) Destroy(mesh);
            foreach (var asset in _OwnedAssets) Destroy(asset);
        }
    }
}
