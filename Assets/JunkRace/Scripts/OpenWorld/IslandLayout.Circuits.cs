using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    public sealed partial class IslandLayout
    {
        // Build complete itineraries before the river and rail passes. Their indexes
        // must see the final road geometry when choosing crossings and bridges.
        IEnumerable<object> BuildRoadCircuits()
        {
            const int sectors = 32;
            bool hasSummit = _RoadProfiles.TryGetValue(8, out var climb);
            Vector2 summit = hasSummit ? _Roads[8][^1] : default;
            var ring = new Vector2[sectors];
            var coast = new float[sectors];
            Vector2 Point(int i, float radius)
            {
                float a = i * (2 * Mathf.PI / sectors) + _CoastPhase;
                return _CoastCenter + Vector2.Scale(_CoastScale, new Vector2(Mathf.Cos(a), Mathf.Sin(a))) * radius;
            }
            for (int i = 0; i < sectors; i++)
            {
                float a = i * (2 * Mathf.PI / sectors) + _CoastPhase;
                // Stay inside bays and leave space for the coastal railway.
                float limit = CoastRadius(a);
                for (int k = -3; k <= 3; k++) limit = Mathf.Min(limit, CoastRadius(a + k * 0.032f));
                coast[i] = limit;
                ring[i] = Point(i, limit - 155);
            }

            // Relax the closed contour, including the seam. Prefer low saddles
            // over deep cuts, and keep the two adjacent spans clear together.
            for (int pass = 0; pass < 3; pass++)
            for (int i = 0; i < sectors; i++)
            {
                yield return null;
                Vector2 prev = ring[(i + sectors - 1) % sectors], next = ring[(i + 1) % sectors];
                float best = float.PositiveInfinity;
                for (float r = coast[i] - 110; r > 650; r -= 48)
                {
                    Vector2 p = Point(i, r);
                    float cost = (p - (prev + next) * 0.5f).magnitude + (coast[i] - r) * 0.46f;
                    if (cost >= best) continue;
                    for (int j = -6; j <= 6; j++)
                    {
                        Vector2 q = Vector2.Lerp(p, j < 0 ? prev : next, Mathf.Abs(j) / 7f);
                        if (!Clear(q, 16) || (hasSummit && (q-summit).sqrMagnitude < 175*175)) { cost += 10000; continue; }
                        cost += CutCost(q) * 0.16f;
                    }
                    if (cost < best) { best = cost; ring[i] = p; }
                }
            }

            int original = _Roads.Count;
            var spokes = new List<Vector2>();
            var joins = new List<Vector2>();
            var edges = new List<Vector2[]>();
            for (int i = 0; i < sectors; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % sectors];
                var tangent = (b - ring[(i + sectors - 1) % sectors]).normalized;
                float bow = Vector2.Dot(tangent, Vector2.Perpendicular((b-a).normalized)) * (b-a).magnitude * 0.5f;
                var arc = Link(a, b, Mathf.Clamp(bow, -75, 75), false);
                if (arc != null) edges.Add(arc);
            }

            // Each radial link starts on a real sample of the original network.
            // Reserve distinct junctions instead of collecting roads at one hub.
            for (int i = 0; i < sectors; i += 2)
            {
                yield return null;
                Vector2 end = ring[i];
                var candidates = new List<(float score, Vector2 p)>();
                for (int r = 1; r < original; r++)
                {
                    yield return null;
                    if (_RoadProfiles.ContainsKey(r)) continue;
                    var path = _Roads[r];
                    for (int k = 4; k < path.Length - 4; k += 8)
                    {
                        var p = path[k];
                        float dist = Vector2.Distance(p,end);
                        if (dist < 165 || dist > 1550 || !Clear(p, 4)) continue;
                        var axis = (path[k+3] - path[k-3]).normalized;
                        float parallel = Mathf.Abs(Vector2.Dot(axis,(end-p).normalized));
                        if (parallel > 0.89f || joins.Exists(q => (q-p).sqrMagnitude < 88*88)) continue;
                        candidates.Add((dist + 170*parallel, p));
                    }
                }
                candidates.Sort((a,b) => a.score.CompareTo(b.score));
                foreach (var candidate in candidates)
                {
                    var link = Link(candidate.p, end, (i % 4 == 0 ? 1 : -1) * 66, true);
                    if (link == null) continue;
                    joins.Add(candidate.p);
                    spokes.Add(link[link.Length / 2]);
                    _Roads.Add(link);
                    break;
                }
            }

            // Only publish perimeter spans reachable from the existing roads.
            var reached = new HashSet<Vector2>();
            for (int i = original; i < _Roads.Count; i++) reached.Add(_Roads[i][^1]);
            bool changed;
            do
            {
                changed = false;
                for (int i = edges.Count - 1; i >= 0; i--)
                {
                    var e = edges[i];
                    if (!reached.Contains(e[0]) && !reached.Contains(e[^1])) continue;
                    reached.Add(e[0]);
                    reached.Add(e[^1]);
                    _Roads.Add(e);
                    edges.RemoveAt(i);
                    changed = true;
                }
            } while (changed);

            // Alternating curved shortcuts form smaller loops between spokes.
            for (int i = 0; i < spokes.Count; i++)
            {
                int j = (i + 1) % spokes.Count;
                float gap = Vector2.Distance(spokes[i], spokes[j]);
                if (gap < 175 || gap > 920) continue;
                var path = Link(spokes[i], spokes[j], i % 2 == 0 ? -68 : 58, true);
                if (path != null) _Roads.Add(path);
            }
            if (_Version >= CoastalVersion)
            {
                IndexNaturalRoads();
                // Detours across broad headlands. Keep the original route inland
                // and connect both ends and the middle before publishing a loop.
                for (int i = 0; i < sectors; i += 4)
                {
                    yield return null;
                    int mid = i + 2, end = (i + 4) % sectors;
                    if (!reached.Contains(ring[i]) || !reached.Contains(ring[mid]) ||
                        !reached.Contains(ring[end])) continue;
                    for (float r = coast[mid] + 45; r > coast[mid] - 100; r -= 30)
                    {
                        Vector2 tip = Point(mid,r);
                        if (RoadDistance(tip,out _) < 120 || ReliefOnly(tip) < 12) continue;
                        var arc = SampleCatmullXZ(new[]{ring[i], Point(i+1, coast[i+1]-26),
                            tip, Point(i+3, coast[i+3]-26), ring[end]},4.5f);
                        bool safe = true;
                        for (int k = 0; k < arc.Length; k++)
                        {
                            Vector2 p = arc[k];
                            if (!Clear(p,8) || ReliefOnly(p) < 8 || CutCost(p) > 36 ||
                                (k > 14 && k < arc.Length-15 && RoadDistance(p,out _) < 18))
                            { safe = false; break; }
                        }
                        if (!safe) continue;
                        var spur = Link(ring[mid],tip,30,true);
                        if (spur == null) continue;
                        arc[0] = ring[i];
                        arc[^1] = ring[end];
                        int joint = System.Array.FindIndex(arc, p => (p-tip).sqrMagnitude < 0.01f);
                        if (joint < 0) continue;
                        arc[joint] = tip;
                        _Roads.Add(arc);
                        _Roads.Add(spur);
                        break;
                    }
                }
            }

            // Junctions can lie inside a span. Never prune a radial with a live
            // midpoint connection: shorten it to that junction instead.
            do
            {
                changed = false;
                var degree = new Dictionary<Vector2,int>();
                for (int i = original; i < _Roads.Count; i++)
                    foreach (var p in _Roads[i])
                        degree[p] = degree.TryGetValue(p,out int n) ? n+1 : 1;
                for (int i = _Roads.Count-1; i >= original; i--)
                {
                    var e = _Roads[i];
                    int first = 0, last = e.Length - 1;
                    while (last > first && degree[e[last]] == 1 && !joins.Contains(e[last])) last--;
                    while (first < last && degree[e[first]] == 1 && !joins.Contains(e[first])) first++;
                    if (first == 0 && last == e.Length - 1) continue;
                    if (first == last) _Roads.RemoveAt(i);
                    else _Roads[i] = e[first..(last+1)];
                    changed = true;
                }
            } while (changed);
            IndexNaturalRoads();
            // The original summit climb has a height profile of its own. Route
            // its descent to an existing sample, matching the level at both ends.
            if (hasSummit)
            {
                var ascent = _Roads[8];
                Vector2 top = ascent[^1], heading = (top - ascent[^2]).normalized;
                Vector2[] descent = null;
                float endHeight = 0, bestCost = float.PositiveInfinity;
                for (int r = 1; r < _Roads.Count; r++)
                {
                    yield return null;
                    if (_RoadProfiles.ContainsKey(r)) continue;
                    var road = _Roads[r];
                    for (int k = 1; k < road.Length; k += 7)
                    {
                        Vector2 end = road[k], axis = (end-top).normalized;
                        float gap = Vector2.Distance(top,end);
                        float y = RoadHeightNear(end,r,k-1);
                        if (gap < 220 || gap > 930 || !Clear(end,0)) continue;
                        float turn = 1 - Vector2.Dot(heading,axis);
                        if (turn > 1.8f || gap + turn * 90 >= bestCost) continue;
                        var knots = new[]{top,top + heading * 64, Vector2.Lerp(top,end,0.56f)
                            + Vector2.Perpendicular(axis) * 54, end};
                        var path = SampleCatmullXZ(knots,4.5f);
                        float length = PathLength(path);
                        float grade = Mathf.Abs(y-climb[^1]) / length;
                        float cost = length + turn * 90 + Mathf.Max(0, grade-0.08f)*5000;
                        if (cost >= bestCost || grade > 0.15f) continue;
                        bool ok = true;
                        for (int j = 0; j < path.Length; j++)
                        {
                            if (!Clear(path[j],0)) { ok = false; break; }
                            if (j > 8 && j < path.Length-8 && RoadDistance(path[j],out _) < 12) { ok = false; break; }
                        }
                        if (!ok) continue;
                        descent = path;
                        bestCost = cost;
                        endHeight = y;
                    }
                }
                // A narrow saddle may have no safe way down the far side.
                // Return along a second shelf to the climb itself in that case.
                if (descent == null)
                {
                    for (int back = 24; back >= 8 && descent == null; back -= 4)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        int join = ascent.Length - 1 - back;
                        if (join < 1) continue;
                        Vector2 end = ascent[join];
                        Vector2 normal = Vector2.Perpendicular((top-end).normalized) * side;
                        var path = SampleCatmullXZ(new[]{top, top + heading * 19 + normal * 21,
                            Vector2.Lerp(top,end,0.4f) + normal * 39, end + normal * 22, end}, 4);
                        bool valid = true;
                        for (int j = 1; j < path.Length-1; j++)
                            if (!Clear(path[j], 0) || (j > 4 && j < path.Length-5 && RoadDistance(path[j],out _) < 12))
                            { valid = false; break; }
                        if (!valid) continue;
                        descent = path;
                        endHeight = climb[join];
                        break;
                    }
                }
                if (descent != null)
                {
                    var profile = new float[descent.Length];
                    float distance = 0, length = PathLength(descent);
                    for (int i = 0; i < descent.Length; i++)
                    {
                        if (i > 0) distance += Vector2.Distance(descent[i-1], descent[i]);
                        profile[i] = Mathf.SmoothStep(climb[^1],endHeight,distance/length);
                    }
                    _RoadProfiles[_Roads.Count] = profile;
                    _Roads.Add(descent);
                    IndexNaturalRoads();
                }
            }


            bool Clear(Vector2 p, float margin)
            {
                if (Mathf.Max(Mathf.Abs(p.x),Mathf.Abs(p.y)) > HalfSize-65 ||
                    MainYardDistance(p) < 90+margin || (p-Quarry).sqrMagnitude < 145*145 ||
                    IsInRockPassBore(p, out _) || ReliefOnly(p) < SeaLevel+9) return false;
                for (int j = 0; j < 4; j++)
                    if ((p-RegionalYard(j)).sqrMagnitude < (60+margin)*(60+margin)) return false;
                return true;
            }

            float CutCost(Vector2 p) => Mathf.Max(0, ReliefOnly(p) - RoadElevation(p.magnitude) - 16);

            Vector2[] Link(Vector2 a, Vector2 b, float bow, bool internalRoad)
            {
                float best = float.PositiveInfinity;
                Vector2[] chosen = null;
                foreach (float bend in new[]{bow, 0, -bow, 2.3f*bow, -2.3f*bow})
                {
                    var path = SampleLocalRoad(a, b, bend);
                    float score = Mathf.Abs(bend-bow)*0.08f;
                    int crowd = 0;
                    for (int i = 0; i < path.Length; i++)
                    {
                        var p = path[i];
                        if (!Clear(p, 0) || (hasSummit && (p-summit).sqrMagnitude < 120*120)) { score = float.PositiveInfinity; break; }
                        if (i % 3 != 0) continue;
                        if (internalRoad && RoadDistance(p,out _,out int road,out _) < 18)
                        {
                            if (_RoadProfiles.ContainsKey(road)) { score = float.PositiveInfinity; break; }
                            crowd++;
                        }
                        score += CutCost(p) * 3f / path.Length;
                    }
                    if (crowd*9 > path.Length || score >= best) continue;
                    best = score;
                    chosen = path;
                }
                if (chosen != null) { chosen[0] = a; chosen[^1] = b; }
                return chosen;
            }
        }
    }
}
