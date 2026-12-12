using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    /// <summary>
    /// Сеть рек v15+: основное русло с двумя притоками.
    /// Уровень воды ≈ земля (чуть ниже), вдоль русла не растёт вверх (к морю),
    /// выход в море. Мосты — там, где дорога/рельс пересекает русло.
    /// Старые версии (≤14) — одна RiverZ, как раньше.
    /// </summary>
    public sealed partial class IslandLayout
    {
        public const int RiverNetworkVersion = 15;
        public bool HasRiverNetwork => _Version >= RiverNetworkVersion;
        /// <summary>Полуширина основного русла сети (вода + мелкая пляжная кромка).</summary>
        public const float RiverNetworkHalfWidth = 14f;

        public struct RiverChannel
        {
            public Vector2[] Path;
            /// <summary>Уровень поверхности воды; не растёт вдоль Path (исток → устье).</summary>
            public float[] SurfaceY;
            public float HalfWidth;
        }

        readonly List<RiverChannel> _Rivers = new();
        public IReadOnlyList<RiverChannel> Rivers => _Rivers;

        readonly Dictionary<Vector2Int, List<(int channel, int end)>> _RiverCells = new();

        // Route upstream from a low coastal outlet. The second and third searches
        // start on the trunk, so their last point is an exact shared junction.
        IEnumerable<object> BuildRiverNetwork()
        {
            bool inlandRoutes = _Version >= CoastalVersion;
            const int step = 40, n = 99, count = n * n;
            Vector2 Point(int i) => new Vector2(i % n - n / 2, i / n - n / 2) * step;
            var ground = new float[count];
            var cost = new float[count];
            var junctions = new HashSet<Vector2>();
            if (inlandRoutes)
                foreach (var path in _Roads)
                {
                    junctions.Add(path[0]);
                    junctions.Add(path[^1]);
                }
            var outlets = new SortedSet<(float score, int id)>();
            var roadAxis = new Vector2[count];
            var roadGap = new float[count];
            for (int i = 0; i < count; i++)
            {
                if (i % 256 == 0) yield return null;
                Vector2 p = Point(i);
                if (p.magnitude < (inlandRoutes ? 335 : 675) || MainYardDistance(p) < 160 || Vector2.Distance(p, LakeCenter) < 145 ||
                    Vector2.Distance(p, Quarry) < 165) continue;
                bool blocked = false;
                for (int j = 0; j < 4; j++)
                    if (Vector2.Distance(p, RegionalYard(j)) < 90) blocked = true;
                if (blocked || IsInRockPassBore(p, out _, out _, out _)) continue;
                float h = ground[i] = ReliefOnly(p);
                if (h > 96 || h < SeaLevel - 12) continue;
                float road = roadGap[i] = RoadDistance(p, out _, out int index, out int segment);
                if (road < 38) roadAxis[i] = (_Roads[index][segment + 1] - _Roads[index][segment]).normalized;
                if (road < 55 && (_RoadProfiles.ContainsKey(index) || h < 25)) continue;
                float excess = Mathf.Max(0, h - 37) / 15;
                cost[i] = 1 + excess * excess + (road < 25 ? 0.65f : 0) + (h < 28 ? 2 : 0);
                if (inlandRoutes)
                {
                    // Prefer inland valleys to following a low shelf around the coast.
                    foreach (Vector2 junction in junctions)
                        if ((junction-p).sqrMagnitude < 52*52) { cost[i] = 0; break; }
                    if (cost[i] == 0) continue;
                    float edge = Mathf.InverseLerp(850,1550,p.magnitude);
                    cost[i] = 1 + 0.33f * excess * excess + edge * 3 +
                        (road < 25 ? 0.65f : 0) + (h < 30 ? 3 : 0);
                }
                if (h > SeaLevel - 3) continue;
                float score = (h - SeaLevel + 4) * (h - SeaLevel + 4) + Noise(p, 0.002f) * 15;
                outlets.Add((score, i));
            }

            // An isolated pocket below sea level can have no navigable path inland.
            // Reject incomplete basins and try another outlet in deterministic order.
            int attempts = 0;
            foreach (var candidate in outlets)
            {
                if (cost[candidate.id] == 0) continue;
                if (++attempts > 16) break;
                foreach (var checkpoint in TryBasin(candidate.id)) yield return checkpoint;
                if (_Rivers.Count == 3) yield break;
                _Rivers.Clear();
                _RiverCells.Clear();
            }
            Debug.LogWarning("No connected river basin found for this island.");

            IEnumerable<object> TryBasin(int outlet)
            {
                var trunk = new List<int>();
                var occupied = new List<Vector2>();
                var joins = new List<Vector2>();
                for (int branch = 0; branch < 3; branch++)
                {
                    var distance = new float[count];
                    System.Array.Fill(distance, float.PositiveInfinity);
                    var parent = new int[count];
                    var joinLevel = new float[count];
                    var queue = new SortedSet<(float distance, int id)>();
                    void Start(int i)
                    {
                        distance[i] = 0;
                        parent[i] = -1;
                        if (inlandRoutes && branch > 0) joinLevel[i] = RiverSurfaceNear(Point(i));
                        queue.Add((0, i));
                    }
                    if (branch == 0) Start(outlet);
                    else foreach (int i in trunk)
                    {
                        Vector2 p = Point(i);
                        if (ground[i] < 32 || RiverSurfaceNear(p) < (inlandRoutes ? 20 : 32) || roadGap[i] < 40 ||
                            joins.Exists(q => Vector2.Distance(q, p) < 200)) continue;
                        Start(i);
                    }
                    int source = -1;
                    float best = 0;
                    int visited = 0;
                    while (queue.Count > 0)
                    {
                        if (++visited % 256 == 0) yield return null;
                        var item = queue.Min;
                        queue.Remove(item);
                        int i = item.id;
                        if (item.distance > distance[i]) continue;
                        Vector2 p = Point(i);
                        if (ground[i] >= 35 && roadGap[i] > 45 && distance[i] > 0)
                        {
                            float span = Vector2.Distance(p, Point(outlet));
                            if (branch > 0)
                            {
                                float nearest = float.PositiveInfinity;
                                foreach (var node in occupied) nearest = Mathf.Min(nearest, (node - p).sqrMagnitude);
                                span = Mathf.Sqrt(nearest);
                            }
                            float score = Mathf.Min(span, branch == 0 ? 2550 : 950) - distance[i] * 0.15f;
                            if (inlandRoutes) score = Mathf.Min(span,branch == 0 ? 3300 : 1500) -
                                distance[i] * 0.072f;
                            if (score > best) { source = i; best = score; }
                        }
                        for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int j = i + dx + dz * n;
                            if (j < 0 || j >= count || j == i || Mathf.Abs(i % n - j % n) > 1 ||
                                cost[j] == 0 || ground[j] < (branch == 0 ? SeaLevel : 30)) continue;
                            Vector2 q = Point(j);
                            if (inlandRoutes && branch > 0 && RoadElevation(q.magnitude - 60) - 1.9f < joinLevel[i] - 0.01f) continue;
                            if (branch > 0 && RiverDistance(q) < 30) continue;
                            float length = Vector2.Distance(p, q);
                            float climb = Mathf.Max(0, ground[i] - ground[j]);
                            float d = distance[i] + length * cost[j] + climb * 3;
                            // Penalise running along the road, favour short transverse decks.
                            Vector2 axis = roadGap[i] < roadGap[j] ? roadAxis[i] : roadAxis[j];
                            float parallel = Vector2.Dot(axis, q - p) / length;
                            d += 220 * parallel * parallel;
                            if (parent[i] >= 0 && i - parent[i] != j - i) d += 25;
                            if (d >= distance[j]) continue;
                            distance[j] = d;
                            parent[j] = i;
                            joinLevel[j] = joinLevel[i];
                            queue.Add((d, j));
                        }
                    }
                    if (source < 0 || best < (branch == 0 ? 550 : 100)) yield break;
                    var knots = new List<Vector2>();
                    for (int i = source; i >= 0; i = parent[i])
                    {
                        knots.Add(Point(i));
                        if (branch == 0) trunk.Add(i);
                    }
                    if (knots.Count < 2) yield break;
                    occupied.AddRange(knots);
                    Vector2 end = knots[knots.Count - 1];
                    if (branch > 0) joins.Add(end);
                    var path = SampleCatmullXZ(knots.ToArray(), 7f);
                    if (path == null || path.Length < 2) yield break;
                    var water = new float[path.Length];
                    // Check the spline between routing nodes as well, including both banks.
                    for (int i = 1; i < path.Length; i++)
                    {
                        Vector2 p = path[i];
                        Vector2 bank = Vector2.Perpendicular((p - path[i-1]).normalized) * RiverNetworkHalfWidth;
                        if (ReliefOnly(p) > 100 || ReliefOnly(p + bank) > 110 || ReliefOnly(p - bank) > 110 ||
                            IsInRockPassBore(p, out _, out _, out _))
                        {
                            // Close this saddle for subsequent searches instead of retrying
                            // the same invalid bend from every possible river mouth.
                            int x = Mathf.RoundToInt(p.x / step) + n / 2;
                            int z = Mathf.RoundToInt(p.y / step) + n / 2;
                            int blocked = Mathf.Clamp(z * n + x, 0, count - 1);
                            cost[blocked] = 0;
                            yield break;
                        }
                    }
                    int last = path.Length - 1;
                    water[last] = branch == 0 ? SeaLevel - 0.1f : RiverSurfaceNear(end);
                    // Start below the road deck. Drop to sea level only on the coastal approach.
                    float inland = RoadElevation(RegionalYardDistance) - 1.9f;
                    float drop = inland - water[last];
                    float reach = drop / 0.18f;
                    float remaining = 0;
                    if (branch == 0)
                    {
                        for (int i = last - 1; i >= 0 && remaining < reach; i--)
                        {
                            remaining += Vector2.Distance(path[i], path[i + 1]);
                            if (RoadDistance(path[i], out _) >= RiverNetworkHalfWidth + 12) continue;
                            reach = Mathf.Min(reach, remaining - 8);
                            break;
                        }
                        if (reach < drop / 0.30f) yield break;
                    }
                    remaining = 0;
                    for (int i = last - 1; i >= 0; i--)
                    {
                        remaining += Vector2.Distance(path[i], path[i + 1]);
                        water[i] = branch == 0 ? Mathf.Lerp(water[last], inland, remaining / reach) : water[last];
                    }
                    if (inlandRoutes)
                    {
                        // Grade downstream, including the shared junction. Tributaries
                        // may descend to the trunk but must never lower its endpoint.
                        float ceiling = inland;
                        for (int i = 0; i < last; i++)
                        {
                            ceiling = Mathf.Min(ceiling, RoadElevation(path[i].magnitude - 30) - 1.9f);
                            if (ceiling < water[last] - 0.01f) yield break;
                            water[i] = branch == 0 ? Mathf.Min(water[i],ceiling) :
                                Mathf.Min(ceiling, water[last] + Vector2.Distance(path[i],end)*0.04f);
                            ceiling = water[i];
                        }
                    }
                    _Rivers.Add(new RiverChannel { Path = path, SurfaceY = water, HalfWidth = RiverNetworkHalfWidth });
                    for (int i = 1; i < path.Length; i++)
                    {
                        var lo = RoadCell(Vector2.Min(path[i-1], path[i]) - Vector2.one * 100);
                        var hi = RoadCell(Vector2.Max(path[i-1], path[i]) + Vector2.one * 100);
                        for (int x = lo.x; x <= hi.x; x++)
                        for (int z = lo.y; z <= hi.y; z++)
                        {
                            var key = new Vector2Int(x,z);
                            if (!_RiverCells.TryGetValue(key, out var list)) _RiverCells.Add(key, list = new());
                            list.Add((branch, i));
                        }
                    }
                }
            }
        }

        float NearestChannel(Vector2 p, out float water)
        {
            float best = float.PositiveInfinity, level = SeaLevel;
            void Test(RiverChannel channel, int i)
            {
                Vector2 a = channel.Path[i-1], delta = channel.Path[i] - a;
                float t = Mathf.Clamp01(Vector2.Dot(p-a, delta) / Mathf.Max(0.0001f, delta.sqrMagnitude));
                float d = (p-a-delta*t).sqrMagnitude;
                if (d >= best) return;
                best = d;
                level = Mathf.Lerp(channel.SurfaceY[i-1], channel.SurfaceY[i], t);
            }
            if (_RiverCells.TryGetValue(RoadCell(p), out var segments))
                foreach (var (channel, i) in segments) Test(_Rivers[channel], i);
            water = level;
            return Mathf.Sqrt(best);
        }

        public float RiverDistance(Vector2 point)
        {
            if (HasRiverNetwork) return NearestChannel(point, out _);
            float slope = (RiverZ(point.x + 1f) - RiverZ(point.x - 1f)) * 0.5f;
            return Mathf.Abs(point.y - RiverZ(point.x)) / Mathf.Sqrt(1f + slope * slope);
        }

        public float RiverSurfaceNear(Vector2 p)
        {
            if (!HasRiverNetwork) return RiverLevel;
            NearestChannel(p, out float water);
            return water;
        }

        bool SegmentCrossesRiver(Vector2 a, Vector2 b, out Vector2 hit, out Vector2 direction)
        {
            hit = default;
            direction = (b-a).normalized;
            if (direction.sqrMagnitude < 1e-6f) return false;
            bool inside = RiverDistance(a) <= 13;
            for (int i = 1; i <= 12; i++)
            {
                hit = Vector2.Lerp(a,b,i/12f);
                if (inside != (RiverDistance(hit) <= 13)) return true;
            }
            return false;
        }
    }
}
