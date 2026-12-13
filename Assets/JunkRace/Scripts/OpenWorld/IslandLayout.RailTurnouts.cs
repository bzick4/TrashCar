using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    public sealed partial class IslandLayout
    {
        const int JunctionRing = 1;

        IEnumerable<object> AddTurnoutLanes(Vector2[] center, float level, float halfSpacing)
        {
            var ring = _RailCircuits[JunctionRing].Points;
            for (int direction = 0; direction < 2; direction++)
            {
                var lane = new Vector3[center.Length];
                for (int i = 0; i < lane.Length; i++)
                {
                    int at = direction == 0 ? i : lane.Length - 1 - i;
                    Vector2 tangent = (center[Mathf.Min(at + 1, lane.Length - 1)] - center[Mathf.Max(0, at - 1)]).normalized;
                    Vector2 p = center[at] + Vector2.Perpendicular(tangent) * (direction == 0 ? halfSpacing : -halfSpacing);
                    lane[i] = new Vector3(p.x, level, p.y);
                }

                Vector3[] entry = null, exit = null;
                int enter = 0, leave = 0;
                foreach (var step in FindTurnout(ring, lane[0], (lane[1] - lane[0]).normalized,
                    false, (path,index) => { entry = path; enter = index; })) yield return step;
                foreach (var step in FindTurnout(ring, lane[^1], (lane[^1] - lane[^2]).normalized,
                    true, (path,index) => { exit = path; leave = index; })) yield return step;
                var points = new List<Vector3>(entry.Length + lane.Length + exit.Length);
                for (int i = 0; i < entry.Length - 1; i++) points.Add(entry[i]);
                points.AddRange(lane);
                for (int i = 1; i < exit.Length; i++) points.Add(exit[i]);
                AddRailCircuit(points.ToArray(), closed: false, ringStart: enter, ringEnd: leave);
            }
        }

        void AddRingCrossovers()
        {
            const int ringSegments = 16;
            const int samples = 64;
            const int sharedSegments = 8;
            int span = PairedSwitches ? 2 * ringSegments + sharedSegments : ringSegments;
            const float turnoutClearance = 180f;
            var outer = _RailCircuits[0];
            var inner = _RailCircuits[JunctionRing];
            int ringCount = inner.Points.Length - 1;
            var coastalTurnouts = new List<Vector3>();
            for (int i = 2; i < _RailCircuits.Count; i++)
            {
                coastalTurnouts.Add(inner.Points[_RailCircuits[i].RingStart]);
                coastalTurnouts.Add(inner.Points[_RailCircuits[i].RingEnd]);
            }

            for (int direction = 0; direction < 2; direction++)
            {
                bool fromOuter = direction == 0;
                int bestStart = 0;
                double bestScore = double.PositiveInfinity;
                for (int start = 0; start < ringCount; start += 3)
                {
                    double score = 0;
                    for (int i = 0; i <= span; i++)
                    {
                        int at = (start + i) % ringCount;
                        Vector3 sample = (inner.Points[at] + outer.Points[OutsideIndex(at)]) * 0.5f;
                        var p = new Vector2(sample.x, sample.z);
                        if (InRiver(p) || !RailAvoidsYards(p, 105f)) score += 100000;
                        float roadDistance = RoadDistance(p, out _);
                        if (roadDistance < 22f) score += Mathf.Pow(22f - roadDistance, 2f);
                        score += Mathf.Max(0f, Mathf.Abs(Height(p) - sample.y) - 3f);
                        foreach (var other in coastalTurnouts)
                        {
                            float distance = Vector3.Distance(sample, other);
                            if (distance < turnoutClearance) score += (turnoutClearance - distance) * 150f;
                        }
                    }
                    if (score >= bestScore) continue;
                    bestScore = score;
                    bestStart = start;
                }

                AddLink(bestStart, fromOuter);
                if (PairedSwitches)
                    AddLink((bestStart + ringSegments + sharedSegments) % ringCount, !fromOuter);
            }

            void AddLink(int bestStart, bool fromOuter)
            {
                var path = new Vector3[samples + 1];
                for (int i = 0; i <= samples; i++)
                {
                    float t = i / (float)samples;
                    float sample = bestStart + ringSegments * t;
                    int a = Mathf.FloorToInt(sample) % ringCount, b = (a + 1) % ringCount;
                    float fraction = sample - Mathf.Floor(sample);
                    Vector3 inside = Vector3.Lerp(inner.Points[a], inner.Points[b], fraction);
                    Vector3 outside = Vector3.Lerp(outer.Points[OutsideIndex(a)], outer.Points[OutsideIndex(b)], fraction);
                    float blend = Mathf.SmoothStep(0f, 1f, t);
                    path[i] = fromOuter ? Vector3.Lerp(outside, inside, blend) : Vector3.Lerp(inside, outside, blend);
                }
                int end = (bestStart + ringSegments) % ringCount;
                int startRing = fromOuter ? 0 : JunctionRing, endRing = fromOuter ? JunctionRing : 0;
                int startIndex = fromOuter ? OutsideIndex(bestStart) : bestStart;
                int endIndex = fromOuter ? end : OutsideIndex(end);
                path[0] = _RailCircuits[startRing].Points[startIndex];
                path[^1] = _RailCircuits[endRing].Points[endIndex];
                AddRailCircuit(path, closed: false, ringStart: startIndex, ringEnd: endIndex,
                    startRingTrack: startRing, endRingTrack: endRing);
                coastalTurnouts.Add(path[0]);
                coastalTurnouts.Add(path[^1]);
            }

            int OutsideIndex(int innerIndex) => (ringCount - innerIndex) % ringCount;
        }

        IEnumerable<object> FindTurnout(Vector3[] ring, Vector3 endpoint, Vector3 laneForward, bool joiningRing, System.Action<Vector3[],int> complete)
        {
            int count = ring.Length - 1;
            Vector3[] best = null;
            int ringIndex = 0;
            double bestCost = double.PositiveInfinity;
            int closest = 0;
            for (int i = 1; i < count; i++)
                if (PlanSqr(ring[i] - endpoint) < PlanSqr(ring[closest] - endpoint)) closest = i;

            for (int step = 6; step <= 56; step += 2)
            {
                int index = (closest + (joiningRing ? step : -step) + count) % count;
                Vector3 onRing = ring[index];
                Vector3 ringForward = (ring[(index + 1) % count] - ring[(index + count - 1) % count]).normalized;
                float distance = Vector3.Distance(onRing, endpoint);
                Vector3 from = joiningRing ? endpoint : onRing;
                Vector3 to = joiningRing ? onRing : endpoint;
                Vector3 fromAxis = joiningRing ? laneForward : ringForward;
                Vector3 toAxis = joiningRing ? ringForward : laneForward;
                foreach (float handleScale in new[] { 0.36f, 0.53f })
                {
                    var first = from + fromAxis * (distance * handleScale);
                    var last = to - toAxis * (distance * handleScale);
                    int samples = Mathf.Max(2, Mathf.CeilToInt((Vector3.Distance(from, first) +
                        Vector3.Distance(first, last) + Vector3.Distance(last, to)) / 4f));
                    if (distance * 35 >= bestCost) continue;
                    yield return null;
                    var curve = new Vector3[samples + 1];
                    double cost = distance * 35;
                    Vector3 backward = fromAxis;
                    for (int i = 0; i <= samples; i++)
                    {
                        float t = i / (float)samples, u = 1f - t;
                        var p = from * (u * u * u) + first * (3f * u * u * t) + last * (3f * u * t * t) + to * (t * t * t);
                        curve[i] = p;
                        if (i == 0) continue;
                        var at = new Vector2(p.x, p.z);
                        var heading = (p - curve[i - 1]).normalized;
                        float turn = Vector3.Angle(backward, heading);
                        backward = heading;
                        float ground = Height(at);
                        float cover = Mathf.Max(0f, ground - p.y - 8f);
                        cost += turn * turn * 25f + cover * cover * 0.25f;
                        if (!RailAvoidsYards(at, 105f) || IsInRockPassBore(at, out _)) cost += 10000000f;
                        if (ground < SeaLevel + 4f && !InRiver(at)) cost += 30000f;
                        // The first meters at the switch intentionally share the ring.
                        // Beyond them prefer curves that keep away from the outer track.
                        float onSwitch = joiningRing ? 1f - t : t;
                        if (onSwitch > 0.12f && TryRailCircuit(at, out float railDistance, out float elevation) &&
                            railDistance < 8f && Mathf.Abs(p.y - elevation) < 6f) cost += 15000f;
                        // All remaining penalties are non-negative.
                        if (cost >= bestCost) break;
                    }
                    if (cost >= bestCost) continue;
                    bestCost = cost;
                    best = curve;
                    ringIndex = index;
                }
            }
            complete(best, ringIndex);

            static float PlanSqr(Vector3 p) => p.x * p.x + p.z * p.z;
        }
    }
}
