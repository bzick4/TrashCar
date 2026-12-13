using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        Bounds? _HangarBounds;

        void PlaceYardHangar()
        {
            if (_Art == null || _Art.Hangar == null) return;
            const float hangarScale = 1.5f;
            var origin = Layout.MainYardOrigin + new Vector3(40f, 0.08f, -48f);
            var hangar = PlaceModel(_Art.Hangar, transform, origin, Quaternion.identity, Vector3.one * hangarScale);
            var hangarRenderers = hangar.GetComponentsInChildren<MeshRenderer>();
            if (hangarRenderers.Length > 0)
            {
                var bounds = hangarRenderers[0].bounds;
                foreach (var renderer in hangarRenderers) bounds.Encapsulate(renderer.bounds);
                _HangarBounds = bounds;
            }

            var shell = new GameObject("Ангар · коллизии");
            shell.transform.SetParent(transform, false);
            shell.transform.localPosition = origin;
            shell.transform.localScale = Vector3.one * hangarScale;
            void Solid(string name, Vector3 center, Vector3 size, float roofAngle = 0f)
            {
                var piece = new GameObject(name);
                piece.transform.SetParent(shell.transform, false);
                piece.transform.localPosition = center;
                piece.transform.localRotation = Quaternion.Euler(0f, 0f, roofAngle);
                piece.AddComponent<BoxCollider>().size = size;
            }

            // Верх плиты чуть выше модели пола, основание утоплено в грунт.
            MakeBox("Сплошной пол ангара", origin + Vector3.down * 0.185f,
                new Vector3(15.05f, 0.40f, 22.75f), MaterialFor(new Color(0.47f, 0.46f, 0.43f)));
            Solid("Задняя стена", new Vector3(0f, 2.1f, -7.43f), new Vector3(10f, 4.5f, 0.48f));
            Solid("Балка над въездом", new Vector3(0f, 4.02f, 7.46f), new Vector3(10f, 0.64f, 0.45f));
            for (int side = -1; side <= 1; side += 2)
            {
                Solid("Боковая стена", new Vector3(side * 4.97f, 2.1f, 0f), new Vector3(0.44f, 4.5f, 15f));
                Solid("Стена у въезда", new Vector3(side * 4.14f, 1.82f, 7.46f), new Vector3(1.72f, 3.94f, 0.45f));
                Solid("Скат крыши", new Vector3(side * 2.52f, 5.16f, 0f), new Vector3(5.45f, 0.28f, 15.55f),
                    -side * 20f);
            }
        }

        internal bool BlocksStockSpawn(Vector2 point) => TryHangarStockExit(point, out _);

        bool TryHangarStockExit(Vector2 point, out float exitZ)
        {
            exitZ = point.y;
            if (_HangarBounds is not Bounds bounds) return false;
            bounds.Expand(new Vector3(4f, 0f, 4f));
            if (point.x < bounds.min.x || point.x > bounds.max.x ||
                point.y < bounds.min.z || point.y > bounds.max.z) return false;
            exitZ = bounds.max.z + 1f;
            return true;
        }

        internal Vector3 KeepPartSpawnOutsideHangar(Vector3 position)
        {
            if (TryHangarStockExit(new Vector2(position.x, position.z), out float exitZ))
                position.z = exitZ;
            return position;
        }

        internal bool PlaceHaulingCart(Transform parent)
        {
            if (_Art == null || _Art.HaulingCart == null) return false;
            var cart = Instantiate(_Art.HaulingCart, parent);
            cart.transform.localPosition = Vector3.down * 0.55f;
            UseMatteEnvironmentMaterials(cart);
            return true;
        }

        readonly System.Collections.Generic.List<Vector2> _FreeJumpRamps = new();

        internal bool PlaceJumpRamp(Vector3 entry, Vector3 lip, float width, bool desert = false)
        {
            if (_Art == null) return false;
            var source = desert ? _Art.DesertJumpRamp : _Art.WoodenJumpRamp;
            if (source == null) return false;
            Vector3 delta = lip - entry;
            Vector3 flat = Vector3.ProjectOnPlane(delta, Vector3.up);
            var heading = Quaternion.LookRotation(flat);
            const float sourceLength = 4.8f, sourceWidth = 2.8f, sourceRise = 1.28f;
            float rise = Mathf.Max(1.05f, delta.y);
            var scaledLip = new Vector3(0f, rise, flat.magnitude);
            var pitch = Quaternion.FromToRotation(scaledLip, Quaternion.Inverse(heading) * delta);
            if (desert)
            {
                // FBX starts at Z=0, ends at Z=11, with the driving surface 2.25 m above the entry.
                var desertRamp = PlaceModel(source, transform, entry, heading * pitch,
                    new Vector3(width / 8f, rise / 2.25f, flat.magnitude / 11f));
                foreach (var filter in desertRamp.GetComponentsInChildren<MeshFilter>())
                {
                    if (filter.name != "Continuous drive surface and closed roadside banks") continue;
                    filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
                    return true;
                }
                Destroy(desertRamp);
                return false;
            }
            var pivot = new GameObject("Деревянный трамплин");
            pivot.transform.SetParent(transform, false);
            pivot.transform.SetPositionAndRotation(entry, heading * pitch);

            var model = PlaceModel(source, pivot.transform, entry, pivot.transform.rotation * Quaternion.Euler(0f, 180f, 0f),
                new Vector3(width / sourceWidth, rise / sourceRise, flat.magnitude / sourceLength));
            model.transform.localPosition = new Vector3(0f, -0.03f * rise / sourceRise, flat.magnitude * 0.5f);

            // Единая гладкая поверхность для колёс поверх стыков отдельных досок.
            Vector2[] profile = { Vector2.zero, new Vector2(0.21f, 0.085f), new Vector2(0.44f, 0.24f),
                new Vector2(0.61f, 0.44f), new Vector2(0.82f, 0.72f), Vector2.one };
            var surface = new System.Collections.Generic.List<Vector3>(profile.Length);
            foreach (var sample in profile)
                surface.Add(pivot.transform.TransformPoint(0f, sample.y * rise + 0.015f, sample.x * flat.magnitude));
            MakeStrip("Деревянный трамплин · поверхность", surface, width * 0.5f, MaterialFor(Color.white),
                visible: false);
            return true;
        }

        void PlaceFreeJumpRamps(int seed)
        {
            if (_Art == null || _Art.WoodenJumpRamp == null) return;
            var random = new System.Random(seed ^ 0x4A754D50);
            var stunts = Layout.StuntSites();
            const float length = 7.5f, width = 4.5f;
            for (int attempt = 0; attempt < 1200 && _FreeJumpRamps.Count < 12; attempt++)
            {
                var at = new Vector2(random.Next(-1150, 1151), random.Next(-1150, 1151));
                float road = Layout.RoadDistance(at, out _);
                if (road < 30f || road > 115f || Layout.MainYardDistance(at) < 175f || NearRoadTunnel(at, 55f)) continue;
                if (_FreeJumpRamps.Exists(other => (other - at).sqrMagnitude < 130f * 130f)) continue;
                if (stunts.Exists(site => (site.at - at).sqrMagnitude < 70f * 70f) ||
                    (IslandLayout.Quarry - at).sqrMagnitude < 85f * 85f) continue;
                bool nearYard = false;
                for (int i = 0; i < 4; i++)
                    nearYard |= (Layout.RegionalYard(i) - at).sqrMagnitude < 80f * 80f;
                if (nearYard) continue;

                float angle = (float)random.NextDouble() * 2f * Mathf.PI;
                var forward = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                var side = new Vector2(-forward.y, forward.x);
                float HeightAt(Vector2 point) => _Terrain.SampleHeight(new Vector3(point.x, 0f, point.y)) + HeightOrigin;
                float ground = HeightAt(at);
                bool clear = ground > IslandLayout.LakeLevel + 1f;
                for (int z = -14; clear && z <= 30; z += 4)
                for (int x = -4; clear && x <= 4; x += 4)
                {
                    var sample = at + forward * z + side * x;
                    clear = Mathf.Abs(HeightAt(sample) - ground) <= 0.75f &&
                        Layout.RoadDistance(sample, out _) > 18f && Layout.RailClearance(sample) > 22f &&
                        (Layout.HasRiverNetwork ? Layout.RiverDistance(sample) : Mathf.Abs(sample.y - Layout.RiverZ(sample.x))) > 36f &&
                        Layout.LakeDistance(sample) > 110f;
                }
                if (!clear) continue;
                var end = at + forward * length;
                var entry = new Vector3(at.x, ground, at.y);
                var lip = new Vector3(end.x, HeightAt(end) + 2.2f, end.y);
                if (PlaceJumpRamp(entry, lip, width, Layout.Biome(at) == RaceBiome.Desert)) _FreeJumpRamps.Add(at);
            }
        }

        void AddBridgeArt(GameObject deck, GameObject pier, Vector3 center, Vector3 forward,
            float length, float width, bool rail)
        {
            if (_Art == null || _Art.BridgeSpan == null || _Art.BridgeTrestle == null) return;
            deck.GetComponent<MeshRenderer>().enabled = false;
            pier.GetComponent<MeshRenderer>().enabled = false;

            int spans = Mathf.CeilToInt(length / 6f);
            float step = length / spans;
            float end = length * 0.5f;
            float surface = center.y + deck.transform.localScale.y * 0.5f;
            Vector3 Abutment(float offset)
            {
                var point = center + forward * offset;
                point.y = surface;
                if (!Layout.Natural || rail) return point;
                if (Layout.RoadDistance(new Vector2(point.x, point.z), out var road) > 30f) return point;
                return new Vector3(road.x, (Layout.HasRiverNetwork ? Layout.RoadSurfaceHeight(road, 0.16f) : IslandLayout.RoadElevation(road.magnitude)) - 0.05f, road.y);
            }

            Vector3 start = Abutment(-end);
            for (int i = 0; i < spans; i++)
            {
                Vector3 finish = Abutment(-end + (i + 1) * step);
                Vector3 delta = finish - start;
                if (delta.sqrMagnitude < 0.25f) continue;
                var rotation = Quaternion.LookRotation(delta);
                var model = (i == 0 || i == spans - 1) && _Art.BridgeApproach != null ? _Art.BridgeApproach : _Art.BridgeSpan;
                var scale = new Vector3(width / 8f, 1f, delta.magnitude / (model == _Art.BridgeApproach ? 2f : 4f));
                PlaceModel(model, transform, start, rotation, scale);

                if (!rail && _Art.BridgeGuardrail != null)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Vector3 offset = rotation * Vector3.right * (width * 0.5f - 0.05f) * side;
                        var guard = PlaceModel(_Art.BridgeGuardrail, transform, start + offset, rotation,
                            new Vector3(1f, 1f, delta.magnitude / 4f));
                        // Модель перил — только вид (коллайдеры в PlaceModel выключены): нужна своя коробка.
                        AddGuardrailCollider(guard);
                        if (_Art.BridgeEndPost != null && (i == 0 || i == spans - 1))
                            PlaceModel(_Art.BridgeEndPost, transform, (i == 0 ? start : finish) + offset,
                                rotation, Vector3.one);
                    }

                if (i % 2 == 0)
                {
                    Vector3 midpoint = (start + finish) * 0.5f;
                    float ground = _Terrain.SampleHeight(midpoint) + HeightOrigin;
                    float height = Mathf.Max(0.5f, midpoint.y - ground);
                    if (height > 0.8f)
                        PlaceModel(_Art.BridgeTrestle, transform, midpoint, rotation,
                            new Vector3(width / 7.72f, height / 3.63f, 1.6f));
                }
                start = finish;
            }
        }

        void PlaceRiverStones(Transform parent, int cx, int cz)
        {
            if (_Art == null) return;
            if (Layout.HasRiverNetwork)
            {
                foreach (var river in Layout.Rivers)
                for (int i = 9; i < river.Path.Length; i += 18)
                {
                    var normal = Vector2.Perpendicular((river.Path[i] - river.Path[i - 1]).normalized);
                    var p = river.Path[i] + normal * (i % 4 == 1 ? 20 : -20);
                    if (Mathf.FloorToInt(p.x / SceneryChunkSize) != cx || Mathf.FloorToInt(p.y / SceneryChunkSize) != cz ||
                        Layout.InRiver(p) || Layout.RoadDistance(p, out _) < 20 || Layout.RailClearance(p) < 15) continue;
                    var stone = Layout.Biome(p) == RaceBiome.Snow ? _Art.WinterRiverStones : _Art.RiverStones;
                    PlaceEnvironmentProp(stone, parent, GroundPoint(p), i * 13f, 0.7f, _SmallDecorLayer, rockCollision: true);
                }
                return;
            }
            float x = (cx + 0.37f) * SceneryChunkSize;
            for (int bank = -1; bank <= 1; bank += 2)
            {
                float z = Layout.RiverZ(x) + bank * 19f;
                if (Mathf.FloorToInt(z / SceneryChunkSize) != cz || Mathf.Abs(x) > 1450f) continue;
                var point = new Vector2(x, z);
                if (Layout.RoadDistance(point, out _) < 20f || Layout.RailClearance(point) < 15f) continue;
                var position = new Vector3(x, 0f, z);
                position.y = _Terrain.SampleHeight(position) + HeightOrigin;
                if (position.y < IslandLayout.RiverLevel - 1f) continue;
                var stone = Layout.Biome(point) == RaceBiome.Snow ? _Art.WinterRiverStones : _Art.RiverStones;
                PlaceEnvironmentProp(stone, parent, position, bank * 13f, 0.7f, _SmallDecorLayer, rockCollision: true);
            }
        }

        void PlaceForestSlopeTrees(Transform parent, int cx, int cz)
        {
            if (_Art == null || _Art.Forest == null || _Art.Forest.Length == 0) return;
            int seed = _ScenerySeed ^ (cx * 374761393) ^ (cz * 668265263);
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            var colors = new List<Color>();
            var foliage = new System.Random(seed ^ 7531);
            PlaceTrees(12, seed, forestOnly: false);
            PlaceTrees(Layout.HasSlopeGroves ? 30 : 17, seed ^ 0x5a613, forestOnly: true);

            if (vertices.Count > 0)
            {
                var grove = ChunkLandscape(parent, VisualBenchmark.BuildMesh(vertices, indices, colors), "Хвойная роща", _alpineFirs);
                if (_TreeDecorLayer >= 0) grove.layer = _TreeDecorLayer;
            }

            void PlaceTrees(int cells, int passSeed, bool forestOnly)
            {
                var random = new System.Random(passSeed);
                for (int i = 0; i < cells * cells; i++)
                {
                    var p = new Vector2((cx + (i % cells + (float)random.NextDouble()) / cells) * SceneryChunkSize,
                        (cz + (i / cells + (float)random.NextDouble()) / cells) * SceneryChunkSize);
                    // One jittered grid keeps the new groves spaced even across chunk seams.
                    bool grovePass = Layout.HasSlopeGroves && forestOnly;
                    if (grovePass)
                    {
                        var center = new Vector2(cx + (i % cells + 0.5f) / cells,
                            cz + (i / cells + 0.5f) / cells) * SceneryChunkSize;
                        p = Vector2.Lerp(center, p, 0.65f);
                    }
                    var biome = Layout.Biome(p);
                    if (Layout.HasSlopeGroves && !forestOnly && biome != RaceBiome.Snow) continue;
                    bool alpine = grovePass && biome == RaceBiome.Mountains && MeadowCover(p) > 0.24f;
                    if (UnderMassif(p) || Layout.InBenchmarkValley(p) || forestOnly && biome != RaceBiome.Forest && !alpine) continue;
                    var trees = biome == RaceBiome.Snow ? _Art.Snow : _Art.Forest;
                    if ((biome != RaceBiome.Forest && biome != RaceBiome.Snow && !alpine) || trees == null || trees.Length == 0 ||
                        Layout.MainYardDistance(p) < (Layout.RevisedCorridors ? 90f : 145f) || NearRoadTunnel(p, 30f) ||
                        Layout.RoadDistance(p, out _) < (grovePass ? 15f : 26f) || Layout.RailClearance(p) < 26f ||
                        (Layout.HasRiverNetwork ? Layout.RiverDistance(p) : Mathf.Abs(p.y - Layout.RiverZ(p.x))) < 38f ||
                        Layout.LakeDistance(p) < 115f ||
                        NearRegionalYard(p) ||
                        _FreeJumpRamps.Exists(at => (p - at).sqrMagnitude < 48f * 48f)) continue;
                    var position = GroundPoint(p);
                    var uv = (p + Vector2.one * IslandLayout.HalfSize) / (IslandLayout.HalfSize * 2f);
                    float slope = _Terrain.terrainData.GetSteepness(uv.x, uv.y);
                    float grove = Mathf.PerlinNoise(p.x * 0.012f + (_ScenerySeed & 1023), p.y * 0.012f);
                    float threshold = Layout.RevisedCorridors ? 0.42f : 0.28f;
                    if (grovePass)
                    {
                        threshold = alpine ? 0.49f : 0.40f;
                        // Leave the valley floor open and gather firs in bands on the hillsides.
                        threshold += 0.10f - 0.17f * Mathf.InverseLerp(3f, 19f, slope);
                        if (Layout.TryGorgeWater(p, out _) || slope > (alpine ? 29f : 38f)) continue;
                    }
                    if (position.y < IslandLayout.LakeLevel + 2f || slope > 43f || grove < threshold) continue;
                    var model = trees[random.Next(trees.Length)];
                    float yaw = random.Next(360);
                    float height = Mathf.Lerp(4.5f, 10f, (float)random.NextDouble());
                    if (grovePass) height *= Mathf.Lerp(0.92f, 1.42f, Mathf.InverseLerp(0.34f, 0.72f, grove));
                    if (_LandscapeMatte != null && (biome == RaceBiome.Forest || alpine))
                    {
                        int first = vertices.Count;
                        VisualBenchmark.AddFir(vertices, indices, colors, position - Vector3.up * 0.32f,
                            height, yaw * Mathf.Deg2Rad, foliage, trunk: true);
                        if (_alpineFirs != null)
                            for (int v = first; v < vertices.Count; v++)
                                colors[v] *= Mathf.Lerp(.52f,1.32f,(vertices[v].y-position.y)/height);
                        var trunk = parent.gameObject.AddComponent<CapsuleCollider>();
                        trunk.center = position + Vector3.up * height * 0.36f;
                        trunk.height = height * 0.76f;
                        trunk.radius = height * 0.037f;
                    }
                    else PlaceEnvironmentProp(model, parent, position, yaw, height, _TreeDecorLayer, treeCollision: true);
                }
            }
        }

        bool NearRegionalYard(Vector2 point)
        {
            for (int i = 0; i < 4; i++)
                if ((Layout.RegionalYard(i) - point).sqrMagnitude < 70f * 70f) return true;
            return false;
        }

        void SelectEnvironmentProp(RaceBiome biome, int index, int cx, int cz, bool ridge,
            ref GameObject model, ref float height)
        {
            GameObject variant = null;
            float variantHeight = height;
            if (ridge && index == 0)
                variant = biome switch
                {
                    RaceBiome.Desert => _Art.DesertCliff,
                    RaceBiome.Snow => _Art.WinterCliff,
                    RaceBiome.Mountains => _Art.Cliff,
                    _ => null,
                };
            else if (!ridge && (index % 4 == 2 || index == 4 && (biome == RaceBiome.Desert || biome == RaceBiome.Snow)))
            {
                variant = biome switch
                {
                    RaceBiome.Desert => index == 4 ? _Art.DesertWash : _Art.DesertRock,
                    RaceBiome.Snow => index == 4 ? _Art.WinterRiverStones : _Art.WinterBoulder,
                    RaceBiome.Mountains => _Art.Boulder,
                    RaceBiome.Forest when index % 8 == 6 => _Art.Boulder,
                    _ => null,
                };
                variantHeight = variant == _Art.DesertWash || variant == _Art.WinterRiverStones ? 0.65f : 2.6f;
                if (biome == RaceBiome.Forest && variant == null && _Art.ForestFloor is { Length: > 0 })
                {
                    int choice = (int)((uint)unchecked(cx * 37 + cz * 19 + index + _ScenerySeed)
                        % (uint)_Art.ForestFloor.Length);
                    variant = _Art.ForestFloor[choice];
                    // Модели пней, брёвен и ели уже экспортированы в натуральном масштабе.
                    variantHeight = 0f;
                }
            }
            else if (biome == RaceBiome.Forest && index == 3 && (cx + cz) % 4 == 0)
            {
                variant = _Art.ForesterShelter;
                variantHeight = 0f;
            }

            if (variant == null) return;
            model = variant;
            height = variantHeight;
        }

        readonly System.Collections.Generic.Dictionary<Material, Material> _MattePropMaterials = new();

        Material MatteEnvironmentMaterial(Material source)
        {
            if (source == null) return null;
            if (_MattePropMaterials.TryGetValue(source, out var material)) return material;

            material = Own(new Material(source));
            SetMatteEnvironment(material);
            _MattePropMaterials.Add(source, material);
            return material;
        }

        static void SetMatteEnvironment(Material material)
        {
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0f);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
            if (material.HasProperty("_SpecStrength")) material.SetFloat("_SpecStrength", 0f);
            if (material.HasProperty("_RimStrength")) material.SetFloat("_RimStrength", 0f);
            if (material.HasProperty("_SpecularHighlights")) material.SetFloat("_SpecularHighlights", 0f);
            if (material.HasProperty("_EnvironmentReflections")) material.SetFloat("_EnvironmentReflections", 0f);
            material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        }

        void UseMatteEnvironmentMaterials(GameObject model)
        {
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++) materials[i] = MatteEnvironmentMaterial(materials[i]);
                renderer.sharedMaterials = materials;
            }
        }

        void PlaceEnvironmentProp(GameObject model, Transform parent, Vector3 position, float angle, float targetHeight, int renderLayer,
            bool embedOnSlope = false, bool treeCollision = false, bool rockCollision = false)
        {
            if (model == null) return;
            var prop = PlaceModel(model, parent, position, Quaternion.Euler(0f, angle, 0f), Vector3.one);
            var renderers = prop.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) { Destroy(prop); return; }
            TintBenchmarkProp(model, renderers);
            foreach (var renderer in renderers)
                if (renderLayer >= 0) renderer.gameObject.layer = renderLayer;
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            float scale = targetHeight > 0f ? targetHeight / Mathf.Max(0.01f, bounds.size.y) : 1f;
            prop.transform.localScale *= scale;
            float baseHeight = position.y;
            if (embedOnSlope)
            {
                Vector3 half = bounds.extents * (scale * 0.8f);
                Vector3 center = position + (bounds.center - position) * scale;
                for (int x = -1; x <= 1; x++)
                for (int z = -1; z <= 1; z++)
                    baseHeight = Mathf.Min(baseHeight, GroundPoint(
                        new Vector2(center.x + x * half.x, center.z + z * half.z)).y);
            }
            prop.transform.position += Vector3.up * ((position.y - bounds.min.y - bounds.size.y * 0.045f) * scale + baseHeight - position.y);
            var placedBounds = new Bounds(prop.transform.position + (bounds.center - position) * scale, bounds.size * scale);
            if (Layout.RevisedCorridors && rockCollision && targetHeight >= 8f)
            {
                // Test the scaled footprint, not just the model pivot.
                var center = new Vector2(placedBounds.center.x, placedBounds.center.z);
                var extent = new Vector2(placedBounds.extents.x, placedBounds.extents.z);
                if (Layout.RoadDistance(center, out _) < extent.magnitude + 8f)
                {
                    prop.SetActive(false);
                    Destroy(prop);
                    return;
                }
            }
            if (targetHeight >= 12f) AddFlightObstacle(prop.transform, placedBounds);
            if (treeCollision || rockCollision)
                AddSceneryCollider(parent, placedBounds, treeCollision, prop.transform.position);
        }

        static void AddSceneryCollider(Transform parent, Bounds bounds, bool tree, Vector3 origin)
        {
            var collision = new GameObject(tree ? "Коллизия ствола" : "Коллизия камня");
            collision.transform.SetParent(parent, false);
            if (tree)
            {
                float height = bounds.size.y * 0.6f;
                collision.transform.position = new Vector3(origin.x, bounds.min.y + height * 0.5f, origin.z);
                var trunk = collision.AddComponent<CapsuleCollider>();
                trunk.height = height;
                trunk.radius = Mathf.Clamp(Mathf.Min(bounds.size.x, bounds.size.z) * 0.1f, 0.15f, 0.65f);
            }
            else
            {
                collision.transform.position = bounds.center - Vector3.up * (bounds.size.y * 0.08f);
                collision.AddComponent<BoxCollider>().size = Vector3.Scale(bounds.size, new Vector3(0.75f, 0.84f, 0.75f));
            }
        }

        GameObject PlaceModel(GameObject model, Transform parent, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            if (scale == Vector3.one)
            {
                var prop = Instantiate(model, parent);
                prop.transform.SetPositionAndRotation(position, rotation * prop.transform.localRotation);
                foreach (var collider in prop.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
                UseMatteEnvironmentMaterials(prop);
                return prop;
            }

            // Масштабируем вдоль осей моста, сохраняя поворот, заданный импортом FBX.
            var module = new GameObject(model.name);
            module.transform.SetParent(parent, false);
            module.transform.SetPositionAndRotation(position, rotation);
            module.transform.localScale = scale;
            var instance = Instantiate(model, module.transform);
            foreach (var collider in instance.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            UseMatteEnvironmentMaterials(instance);
            return module;
        }

        /// <summary>
        /// Невидимая коробка вдоль пролёта: PlaceModel гасит коллайдеры модели,
        /// без неё сквозь брус перил можно провалиться в воду.
        /// Модуль уже растянут по Z (≈ length/4), поэтому локальный размер Z = 4.
        /// </summary>
        static void AddGuardrailCollider(GameObject module)
        {
            if (module == null) return;
            var col = new GameObject("Перила · коллизия");
            col.transform.SetParent(module.transform, false);
            col.transform.localPosition = new Vector3(0f, 0.55f, 0f);
            col.AddComponent<BoxCollider>().size = new Vector3(0.28f, 1.15f, 4f);
        }
    }
}
