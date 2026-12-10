using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    public sealed partial class IslandLayout
    {
        const int LocalRoadVersion = 9;
        const int OuterRoadVersion = 10;

        void BuildLocalRoadNetwork(int seed)
        {
            int originalRoads = _Roads.Count;
            ExtendLocalRoadNetwork(seed, originalRoads * 6, outer: false);
            if (_Version >= OuterRoadVersion)
                ExtendLocalRoadNetwork(seed, originalRoads * 22, outer: true);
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
            var lateral = Vector2.Perpendicular(axis);

            // Keep the same grid vertices as v9, so extensions attach directly.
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
                    float bend = ((float)random.NextDouble() - 0.5f) * 36f;
                    bool bridge = outer && CanBridgeRiver(point, end);
                    var path = SampleLocalRoad(point, end, bridge ? 0f : bend);
                    if (LocalRoadFits(path, outer, bridge)) links.Add((key, other, path, bridge));
                }
            }

            // Seed the new network from existing roads. Then extend it only
            // from reachable nodes, allowing the same growth pass to close loops.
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
                // Grow toward the shore first. Keep the seeded order for links
                // within the same distance band to avoid a perfect radial pattern.
                var ranked = new List<(int band, int order, (Vector2Int a, Vector2Int b, Vector2[] path, bool bridge) link)>();
                for (int i = 0; i < links.Count; i++)
                {
                    var link = links[i];
                    int band = Mathf.FloorToInt(link.path[link.path.Length / 2].magnitude / 180f);
                    ranked.Add((band, i, link));
                }
                ranked.Sort((a, b) => a.band != b.band ? a.band.CompareTo(b.band) : a.order.CompareTo(b.order));
                for (int i = 0; i < ranked.Count; i++) links[i] = ranked[i].link;
            }
            if (outer) anchors.Sort((a, b) => nodes[b.key].sqrMagnitude.CompareTo(nodes[a.key].sqrMagnitude));
            int anchorCount = 0;
            foreach (var (key, path) in anchors)
            {
                if (_Roads.Count >= target || anchorCount >= (outer ? 20 : 12)) break;
                anchorCount++;
                _Roads.Add(path);
                connected.Add(key);
            }

            var newBridgeSites = new List<Vector2>();
            bool added = true;
            bool expanding = outer;
            while (added && _Roads.Count < target)
            {
                added = false;
                for (int i = links.Count - 1; i >= 0 && _Roads.Count < target; i--)
                {
                    var (a, b, path, bridge) = links[i];
                    bool fromConnected = connected.Contains(a), toConnected = connected.Contains(b);
                    if (!fromConnected && !toConnected || expanding && fromConnected && toConnected) continue;
                    if (bridge)
                    {
                        if (fromConnected && toConnected || newBridgeSites.Count >= 4) continue;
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
                if (!added && expanding)
                {
                    expanding = false;
                    added = true;
                }
            }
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
                (!bridge && Mathf.Abs(point.y - RiverZ(point.x)) < 34f) || RailClearance(point) < 19f)
                return false;
            for (int i = 0; i < 4; i++)
                if ((point - RegionalYard(i)).sqrMagnitude < 58f * 58f) return false;
            foreach (var pass in _RockPasses)
            {
                var axis = pass.Exit - pass.Enter;
                float t = Mathf.Clamp01(Vector2.Dot(point - pass.Enter, axis) / axis.sqrMagnitude);
                if ((point - pass.Enter - axis * t).sqrMagnitude < 26f * 26f) return false;
            }
            if (bridge && Mathf.Abs(point.y - RiverZ(point.x)) < 22f) return true;
            return Height(point) > SeaLevel + (outer ? 10f : 4f);
        }

        bool LocalRoadFits(Vector2[] path, bool outer, bool bridge = false)
        {
            int crowded = 0;
            for (int i = 0; i < path.Length; i++)
            {
                if (!LocalRoadLand(path[i], outer, bridge)) return false;
                if (RoadDistance(path[i], out _) < 15f) crowded++;
            }
            return crowded * 3 < path.Length;
        }

        bool CanBridgeRiver(Vector2 a, Vector2 b)
        {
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
            var control = (a + b) * 0.5f + Vector2.Perpendicular((b - a).normalized) * bend;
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
