using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    public sealed partial class IslandLayout
    {
        const int LocalRoadVersion = 9;
        const int OuterRoadVersion = 10;
        /// <summary>Базовая доля кандидатов; плотность по биомам — LocalLinkKeepAt.</summary>
        const float LocalLinkKeep = 0.8f;

        // Проценты принятия рёбер/узлов по биому (средина ребра / узел).
        const float LinkKeepForest = 0.58f;
        const float LinkKeepMountains = 0.78f;
        const float LinkKeepDesert = 0.72f;
        const float LinkKeepSnow = 0.58f;
        const float NodeKeepForest = 0.72f;
        const float AnchorKeepForest = 0.65f;
        const float DeadEndCloseForest = 0.55f;

        /// <summary>Доля принимаемых рёбер по биому.</summary>
        float LocalLinkKeepAt(Vector2 mid)
        {
            switch (Biome(mid))
            {
                case RaceBiome.Snow: return LinkKeepSnow;
                case RaceBiome.Forest: return LinkKeepForest;
                case RaceBiome.Mountains: return LinkKeepMountains;
                case RaceBiome.Desert: return LinkKeepDesert;
                default: return LocalLinkKeep;
            }
        }

        /// <summary>Приоритет при расширении: горы/снег раньше леса.</summary>
        int LocalBiomePriority(Vector2 mid)
        {
            switch (Biome(mid))
            {
                case RaceBiome.Mountains: return 0;
                case RaceBiome.Snow: return 1;
                case RaceBiome.Desert: return 2;
                default: return 3;
            }
        }

        void BuildLocalRoadNetwork(int seed)
        {
            int originalRoads = _Roads.Count;
            ExtendLocalRoadNetwork(seed, Mathf.RoundToInt(originalRoads * 6f * LocalLinkKeep), outer: false);
            if (_Version >= OuterRoadVersion)
                ExtendLocalRoadNetwork(seed, Mathf.RoundToInt(originalRoads * 22f * LocalLinkKeep), outer: true);
        }

        void ExtendLocalRoadNetwork(int seed, int target, bool outer)
        {
            var random = new System.Random(seed ^ 0x271928);
            var nodes = new Dictionary<Vector2Int, Vector2>();
            var links = new List<(Vector2Int a, Vector2Int b, Vector2[] path, bool bridge)>();
            var connected = new HashSet<Vector2Int>();
            const int innerRadius = 6;
            float angle = (float)random.NextDouble() * Mathf.PI * 2f;
            var axis = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            var lateral = new Vector2(-axis.y, axis.x);

            for (int z = -innerRadius; z <= innerRadius; z++)
            for (int x = -innerRadius; x <= innerRadius; x++) AddNode(x, z);
            if (outer)
            {
                const int outerRadius = 9;
                for (int z = -outerRadius; z <= outerRadius; z++)
                for (int x = -outerRadius; x <= outerRadius; x++)
                    if (Mathf.Abs(x) > innerRadius || Mathf.Abs(z) > innerRadius) AddNode(x, z);
            }

            void AddNode(int x, int z)
            {
                float east = x * 210f + ((float)random.NextDouble() - 0.5f) * 138f;
                float north = z * 210f + ((float)random.NextDouble() - 0.5f) * 138f;
                Vector2 point = axis * east + lateral * north;
                if (!LocalRoadLand(point, outer)) return;
                if (Biome(point) == RaceBiome.Forest && random.NextDouble() > NodeKeepForest) return;
                if (outer && RoadDistance(point, out _) < 0.1f) connected.Add(new Vector2Int(x, z));
                nodes.Add(new Vector2Int(x, z), point);
            }

            foreach (var (key, point) in nodes)
            {
                AddLink(Vector2Int.right);
                AddLink(Vector2Int.up);
                if (outer && ((key.x + key.y) & 1) == 0) AddLink(Vector2Int.one);
                void AddLink(Vector2Int offset)
                {
                    var other = key + offset;
                    if (!nodes.TryGetValue(other, out var end)) return;
                    Vector2 mid = (point + end) * 0.5f;
                    if (random.NextDouble() > LocalLinkKeepAt(mid)) return;
                    float bend = ((float)random.NextDouble() - 0.5f) * 36f;
                    bool bridge = outer && CanBridgeRiver(point, end);
                    var path = SampleLocalRoad(point, end, bridge ? 0f : bend);
                    if (LocalRoadFits(path, outer, bridge)) links.Add((key, other, path, bridge));
                }
            }

            var anchors = new List<(Vector2Int key, Vector2[] path)>();
            foreach (var (key, point) in nodes)
            {
                float distance = RoadDistance(point, out var join);
                if (outer && distance > 110f) distance = FindOuterRoadAnchor(point, out join);
                if (distance < 30f || distance > (outer ? 280f : 110f)) continue;
                var path = SampleLocalRoad(join, point, 0f);
                if (LocalRoadFits(path, outer)) anchors.Add((key, path));
            }
            Shuffle(anchors);
            Shuffle(links);
            if (outer)
            {
                var ranked = new List<(int pri, int band, int order, (Vector2Int a, Vector2Int b, Vector2[] path, bool bridge) link)>();
                for (int i = 0; i < links.Count; i++)
                {
                    var link = links[i];
                    Vector2 mid = link.path[link.path.Length / 2];
                    ranked.Add((LocalBiomePriority(mid), Mathf.FloorToInt(mid.magnitude / 180f), i, link));
                }
                ranked.Sort((a, b) =>
                    a.pri != b.pri ? a.pri.CompareTo(b.pri) :
                    a.band != b.band ? a.band.CompareTo(b.band) :
                    a.order.CompareTo(b.order));
                for (int i = 0; i < ranked.Count; i++) links[i] = ranked[i].link;
            }
            if (outer) anchors.Sort((a, b) =>
            {
                int pa = LocalBiomePriority(nodes[a.key]);
                int pb = LocalBiomePriority(nodes[b.key]);
                if (pa != pb) return pa.CompareTo(pb);
                return nodes[b.key].sqrMagnitude.CompareTo(nodes[a.key].sqrMagnitude);
            });

            int anchorCount = 0;
            int anchorCap = outer ? 22 : 14;
            foreach (var (key, path) in anchors)
            {
                if (_Roads.Count >= target || anchorCount >= anchorCap) break;
                if (Biome(nodes[key]) == RaceBiome.Forest && random.NextDouble() > AnchorKeepForest) continue;
                anchorCount++;
                _Roads.Add(path);
                connected.Add(key);
            }

            var newBridgeSites = new List<Vector2>();
            bool added = true;
            int guard = 0;
            while (added && _Roads.Count < target && guard++ < 40)
            {
                added = false;
                for (int i = links.Count - 1; i >= 0 && _Roads.Count < target; i--)
                {
                    var (a, b, path, bridge) = links[i];
                    if (!connected.Contains(a) || !connected.Contains(b)) continue;
                    if (bridge && newBridgeSites.Count >= 4) continue;
                    if (bridge)
                    {
                        Vector2 site = path[path.Length / 2];
                        if (newBridgeSites.Exists(other => (site - other).sqrMagnitude < 240f * 240f)) continue;
                        newBridgeSites.Add(site);
                    }
                    _Roads.Add(path);
                    links.RemoveAt(i);
                    added = true;
                }
                for (int i = links.Count - 1; i >= 0 && _Roads.Count < target; i--)
                {
                    var (a, b, path, bridge) = links[i];
                    bool fromConnected = connected.Contains(a), toConnected = connected.Contains(b);
                    if (!fromConnected && !toConnected) continue;
                    if (fromConnected && toConnected) continue;
                    if (bridge)
                    {
                        if (newBridgeSites.Count >= 4) continue;
                        Vector2 site = path[path.Length / 2];
                        if (newBridgeSites.Exists(other => (site - other).sqrMagnitude < 240f * 240f)) continue;
                        newBridgeSites.Add(site);
                    }
                    _Roads.Add(path);
                    connected.Add(a);
                    connected.Add(b);
                    links.RemoveAt(i);
                    added = true;
                }
            }

            CloseLocalDeadEnds(nodes, connected, outer, target, random);
            IndexNaturalRoads();

            void Shuffle<T>(List<T> items)
            {
                for (int i = items.Count - 1; i > 0; i--)
                {
                    int j = random.Next(i + 1);
                    (items[i], items[j]) = (items[j], items[i]);
                }
            }
        }

        void CloseLocalDeadEnds(
            Dictionary<Vector2Int, Vector2> nodes,
            HashSet<Vector2Int> connected,
            bool outer,
            int target,
            System.Random random)
        {
            var degree = new Dictionary<Vector2Int, int>();
            foreach (var key in connected) degree[key] = 0;
            var nodeList = new List<KeyValuePair<Vector2Int, Vector2>>(nodes);
            foreach (var road in _Roads)
            {
                if (road == null || road.Length < 2) continue;
                Vector2[] ends = { road[0], road[road.Length - 1] };
                Vector2Int?[] hit = new Vector2Int?[2];
                for (int e = 0; e < 2; e++)
                {
                    float best = 45f * 45f;
                    Vector2Int? bestKey = null;
                    foreach (var (key, point) in nodeList)
                    {
                        float d = (point - ends[e]).sqrMagnitude;
                        if (d < best) { best = d; bestKey = key; }
                    }
                    hit[e] = bestKey;
                }
                if (hit[0] is Vector2Int k0) degree[k0] = degree.TryGetValue(k0, out var d0) ? d0 + 1 : 1;
                if (hit[1] is Vector2Int k1)
                {
                    if (hit[0] is Vector2Int ka && ka == k1) continue;
                    degree[k1] = degree.TryGetValue(k1, out var d1) ? d1 + 1 : 1;
                }
            }

            var leaves = new List<Vector2Int>();
            foreach (var (key, deg) in degree)
                if (deg <= 1) leaves.Add(key);
            if (leaves.Count == 0) return;

            var live = new List<Vector2Int>();
            foreach (var (key, deg) in degree)
                if (deg >= 2) live.Add(key);

            int attempts = 0;
            while (leaves.Count > 0 && attempts++ < leaves.Count + 8 && _Roads.Count < target + 12)
            {
                Vector2Int leaf = leaves[leaves.Count - 1];
                leaves.RemoveAt(leaves.Count - 1);
                if (!nodes.TryGetValue(leaf, out var from)) continue;

                Vector2Int? bestKey = null;
                float best = float.PositiveInfinity;
                foreach (var key in live)
                {
                    if (key == leaf || !nodes.TryGetValue(key, out var livePt)) continue;
                    float d = (livePt - from).sqrMagnitude;
                    if (d < best) { best = d; bestKey = key; }
                }
                if (bestKey == null)
                {
                    foreach (var key in leaves)
                    {
                        if (key == leaf || !nodes.TryGetValue(key, out var leafPt)) continue;
                        float d = (leafPt - from).sqrMagnitude;
                        if (d < best) { best = d; bestKey = key; }
                    }
                }
                if (bestKey == null || best > 420f * 420f) continue;

                Vector2 targetPoint = nodes[bestKey.Value];
                var path = SampleLocalRoad(from, targetPoint, 0f);
                if (!LocalRoadFits(path, outer)) continue;
                Vector2 midLeaf = (from + targetPoint) * 0.5f;
                if (Biome(midLeaf) == RaceBiome.Forest && random.NextDouble() > DeadEndCloseForest) continue;

                bool duplicate = false;
                foreach (var road in _Roads)
                {
                    if (road == null || road.Length < 2) continue;
                    if ((road[0] - from).sqrMagnitude < 20f * 20f && (road[^1] - targetPoint).sqrMagnitude < 20f * 20f ||
                        (road[0] - targetPoint).sqrMagnitude < 20f * 20f && (road[^1] - from).sqrMagnitude < 20f * 20f)
                    {
                        duplicate = true;
                        break;
                    }
                }
                if (duplicate) continue;

                _Roads.Add(path);
                degree[leaf] = degree.TryGetValue(leaf, out var dl) ? dl + 1 : 2;
                var other = bestKey.Value;
                degree[other] = degree.TryGetValue(other, out var dother) ? dother + 1 : 2;
                if (degree[other] >= 2 && !live.Contains(other)) live.Add(other);
                if (degree[leaf] >= 2 && leaves.Contains(leaf)) leaves.Remove(leaf);
            }
        }

        float FindOuterRoadAnchor(Vector2 point, out Vector2 anchor)
        {
            anchor = point;
            const float reach = 280f;
            float best = reach * reach;
            foreach (var road in _Roads)
            for (int i = 1; i < road.Length; i++)
            {
                Vector2 a = road[i - 1], delta = road[i] - a;
                if (Mathf.Abs(a.x - point.x) > reach + 8f || Mathf.Abs(a.y - point.y) > reach + 8f) continue;
                float t = Mathf.Clamp01(Vector2.Dot(point - a, delta) / Mathf.Max(0.001f, delta.sqrMagnitude));
                var candidate = a + delta * t;
                float distance = (point - candidate).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                anchor = candidate;
            }
            return best < reach * reach ? Mathf.Sqrt(best) : float.PositiveInfinity;
        }

        bool LocalRoadLand(Vector2 point, bool outer, bool bridge = false)
        {
            if ((!outer && point.sqrMagnitude > 1450f * 1450f) ||
                (outer && (Mathf.Abs(point.x) > HalfSize - 85f || Mathf.Abs(point.y) > HalfSize - 85f)) || MainYardDistance(point) < 90f ||
                (point - LakeCenter).sqrMagnitude < 110f * 110f ||
                (point - Quarry).sqrMagnitude < 145f * 145f ||
                (!bridge && RiverDistance(point) < 34f) || RailClearance(point) < 19f)
                return false;
            for (int i = 0; i < 4; i++)
                if ((point - RegionalYard(i)).sqrMagnitude < 58f * 58f) return false;
            foreach (var pass in _RockPasses)
            {
                var axis = pass.Exit - pass.Enter;
                float t = Mathf.Clamp01(Vector2.Dot(point - pass.Enter, axis) / axis.sqrMagnitude);
                if ((point - pass.Enter - axis * t).sqrMagnitude < 26f * 26f) return false;
            }
            if (bridge && RiverDistance(point) < 22f) return true;
            return Height(point) > SeaLevel + (outer ? 10f : 4f);
        }

        bool LocalRoadFits(Vector2[] path, bool outer, bool bridge = false)
        {
            int crowded = 0;
            for (int i = 0; i < path.Length; i++)
            {
                if (InBenchmarkValley(path[i]) || !LocalRoadLand(path[i], outer, bridge)) return false;
                if (RoadDistance(path[i], out _) < 15f) crowded++;
            }
            return crowded * 3 < path.Length;
        }

        bool CanBridgeRiver(Vector2 a, Vector2 b)
        {
            if (SegmentCrossesRiver(a, b, out _, out _)) return true;
            float from = a.y - RiverZ(a.x), to = b.y - RiverZ(b.x);
            if (from * to >= 0f || Mathf.Abs(from) < 38f || Mathf.Abs(to) < 38f) return false;
            Vector2 at = Vector2.Lerp(a, b, from / (from - to));
            if (Mathf.Abs(at.x) > 1450f || RoadDistance(at, out _) < 75f) return false;
            Vector2 along = (b - a).normalized;
            float riverSlope = (RiverZ(at.x + 1f) - RiverZ(at.x - 1f)) * 0.5f;
            return Mathf.Abs(along.y - along.x * riverSlope) >= 0.75f;
        }

        static Vector2[] SampleLocalRoad(Vector2 a, Vector2 b, float bend)
        {
            var control = (a + b) * 0.5f + new Vector2(-(b - a).y, (b - a).x).normalized * bend;
            int count = Mathf.CeilToInt((Vector2.Distance(a, control) + Vector2.Distance(control, b)) / 4.5f);
            var points = new Vector2[count + 1];
            for (int i = 0; i <= count; i++)
            {
                float t = (float)i / count;
                points[i] = Vector2.Lerp(Vector2.Lerp(a, control, t), Vector2.Lerp(control, b, t), t);
            }
            return points;
        }
    }
}
