using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    public sealed partial class IslandLayout
    {
        const int PerimeterRailVersion = 11;
        internal bool HasRailTurnouts => _Version >= 12;
        const float TrackSearchRadius = 26f;
        const float RailAtGradeTolerance = 5.5f;
        public bool HasPerimeterRail => _Version >= PerimeterRailVersion;
        internal IReadOnlyList<RailCircuit> RailCircuits => _RailCircuits;
        readonly List<RailCircuit> _RailCircuits = new(4);
        internal IReadOnlyList<(int route, float distance, Vector2 point)> CircuitRoadCrossings => _CircuitRoadCrossings;
        readonly List<(int route, float distance, Vector2 point)> _CircuitRoadCrossings = new();
        readonly List<(Vector2 point, float rail, float offset)> _CircuitRoadGrades = new();
        readonly Dictionary<Vector2Int, List<(Vector3 a, Vector3 b)>> _RailCircuitCells = new();

        internal sealed class RailCircuit
        {
            public readonly Vector3[] Points;
            public readonly bool Closed;
            public readonly int RingStart, RingEnd;
            public readonly int StartRingTrack, EndRingTrack;
            readonly float[] distances;
            public float Length => distances[^1];
            public float DistanceAtPoint(int index) => distances[index];

            public RailCircuit(Vector3[] points, bool closed = true, int ringStart = -1, int ringEnd = -1,
                int startRingTrack = 1, int endRingTrack = 1)
            {
                Points = points;
                Closed = closed;
                RingStart = ringStart;
                RingEnd = ringEnd;
                StartRingTrack = closed ? -1 : startRingTrack;
                EndRingTrack = closed ? -1 : endRingTrack;
                distances = new float[points.Length];
                for (int i = 1; i < points.Length; i++)
                    distances[i] = distances[i - 1] + Vector3.Distance(points[i - 1], points[i]);
            }

            public Vector3 Position(float meters)
            {
                float distance = Closed ? Mathf.Repeat(meters, Length) : Mathf.Clamp(meters, 0f, Length);
                int i = System.Array.BinarySearch(distances, distance);
                if (i >= 0) return Points[i];
                int end = ~i;
                return Vector3.Lerp(Points[end - 1], Points[end],
                    Mathf.InverseLerp(distances[end - 1], distances[end], distance));
            }
        }

        IEnumerable<object> BuildPerimeterRail()
        {
            // Follow the seeded shoreline in its own coordinate system. Filter
            // the radial samples so the track never inherits sharp coastal noise.
            const int steps = 720;
            var radii = new float[steps];
            for (int i = 0; i < steps; i++)
            {
                if (i % 32 == 0) yield return null;
                float angle = i * Mathf.PI * 2f / steps;
                float coast = CoastRadius(angle);
                float best = coast - 260f;
                float cost = float.PositiveInfinity;
                for (float inset = 210f; inset <= 435f; inset += 45f)
                {
                    var p = CoastAt(angle, coast - inset);
                    float candidate = inset * 0.13f + Mathf.Max(0f, Height(p) - 78f);
                    if (!RailAvoidsYards(p, 110f)) candidate += 10000f;
                    if (candidate >= cost) continue;
                    cost = candidate;
                    best = coast - inset;
                }
                radii[i] = best;
            }

            var shore = new Vector2[steps];
            for (int i = 0; i < steps; i++)
            {
                float total = 0f, weights = 0f;
                for (int k = -22; k <= 22; k++)
                {
                    float weight = 23 - Mathf.Abs(k);
                    weights += weight;
                    total += radii[(i + k + steps) % steps] * weight;
                }
                shore[i] = CoastAt(i * Mathf.PI * 2f / steps, total / weights);
            }

            foreach (var step in AddCoastalTrack(shore, -5.5f, reverse: true)) yield return step;
            foreach (var step in AddCoastalTrack(shore, 5.5f, reverse: false)) yield return step;

            foreach (var step in AddCrossIslandTrack(Vector2.up, elevated: false)) yield return step;
            foreach (var step in AddCrossIslandTrack(Vector2.right, elevated: true)) yield return step;
            if (_Version >= 13) AddRingCrossovers();
            FindCircuitRoadCrossings();

            Vector2 CoastAt(float angle, float radius) => _CoastCenter +
                Vector2.Scale(_CoastScale, new Vector2(Mathf.Cos(angle), Mathf.Sin(angle))) * radius;
        }

        IEnumerable<object> AddCoastalTrack(Vector2[] coast, float offset, bool reverse)
        {
            // The first track changes Height(), so cache only within one track.
            var heights = new float[coast.Length];
            for (int i = 0; i < heights.Length; i++)
            {
                if (i % 128 == 0) yield return null;
                heights[i] = Height(coast[i]);
            }
            var points = new Vector3[coast.Length + 1];
            for (int i = 0; i < coast.Length; i++)
            {
                int at = reverse ? (coast.Length - i) % coast.Length : i;
                var tangent = (coast[(at + 1) % coast.Length] - coast[(at + coast.Length - 1) % coast.Length]).normalized;
                var p = coast[at] + Vector2.Perpendicular(tangent) * offset;
                float height = 44f;
                for (int k = -16; k <= 16; k += 4)
                    height += Mathf.Max(0f, heights[(at + k + coast.Length) % coast.Length] - 62f) / 12f;
                points[i] = new Vector3(p.x, height, p.y);
            }
            points[^1] = points[0];
            AddRailCircuit(points);
        }

        IEnumerable<object> AddCrossIslandTrack(Vector2 axis, bool elevated)
        {
            const int samples = 280;
            const int capSteps = 24;
            const float halfSpacing = 17f;
            Vector2 lateral = Vector2.Perpendicular(axis);
            Vector2[] best = null;
            double bestCost = double.PositiveInfinity;
            foreach (float shift in new[] { -450f, -330f, -210f, 210f, 330f, 450f, -570f, 570f, 0f })
            foreach (float bend in new[] { -170f, 0f, 170f })
            {
                yield return null;
                var candidate = new Vector2[samples + 1];
                double cost = 0;
                float extent = 840f;
                for (int i = 0; i <= samples; i++)
                {
                    if (cost >= bestCost) break;
                    float t = i / (float)samples;
                    var p = axis * Mathf.Lerp(-extent, extent, t) +
                        lateral * (shift + Mathf.Sin(t * Mathf.PI * 2f) * bend);
                    candidate[i] = p;
                    float ground = Height(p);
                    float cover = Mathf.Max(0f, ground - (elevated ? 52f : 35f));
                    cost += cover * cover + Mathf.Abs(shift) * 0.12f;
                    if (!RailAvoidsYards(p, 103f) || IsInRockPassBore(p, out _)) cost += 100000000;
                    if (ground < SeaLevel + 8f && !InRiver(p)) cost += 200000;
                    if (TryRailCircuit(p, out float distance, out _) && distance < 45f) cost += 1000000;
                }
                if (cost >= bestCost) continue;
                best = candidate;
                bestCost = cost;
            }

            if (HasRailTurnouts)
            {
                foreach (var step in AddTurnoutLanes(best, elevated ? 52f : 34f, halfSpacing)) yield return step;
                yield break;
            }

            var points = new List<Vector3>((samples + capSteps) * 2 + 1);
            float level = elevated ? 52f : 34f;
            Vector2 Tangent(int i) =>
                (best[Mathf.Min(samples, i + 1)] - best[Mathf.Max(0, i - 1)]).normalized;
            void Append(Vector2 p) => points.Add(new Vector3(p.x, level, p.y));
            void Turn(int i, Vector2 forward)
            {
                var side = Vector2.Perpendicular(forward);
                for (int k = 1; k < capSteps; k++)
                {
                    float angle = Mathf.PI * k / capSteps;
                    Append(best[i] + (side * Mathf.Cos(angle) + forward * Mathf.Sin(angle)) * halfSpacing);
                }
            }

            for (int i = 0; i <= samples; i++) Append(best[i] + Vector2.Perpendicular(Tangent(i)) * halfSpacing);
            Turn(samples, Tangent(samples));
            for (int i = samples; i >= 0; i--) Append(best[i] - Vector2.Perpendicular(Tangent(i)) * halfSpacing);
            Turn(0, -Tangent(0));
            points.Add(points[0]);
            AddRailCircuit(points.ToArray());
        }

        bool RailAvoidsYards(Vector2 p, float clearance)
        {
            if (MainYardDistance(p) < clearance || RailCrossesBenchmarkView(p)) return false;
            for (int i = 0; i < 4; i++)
                if ((p - RegionalYard(i)).sqrMagnitude < 70f * 70f) return false;
            return true;
        }

        void AddRailCircuit(Vector3[] points, bool closed = true, int ringStart = -1, int ringEnd = -1,
            int startRingTrack = 1, int endRingTrack = 1)
        {
            _RailCircuits.Add(new RailCircuit(points, closed, ringStart, ringEnd, startRingTrack, endRingTrack));
            for (int i = 1; i < points.Length; i++)
            {
                var a = new Vector2(points[i - 1].x, points[i - 1].z);
                var b = new Vector2(points[i].x, points[i].z);
                var min = RoadCell(Vector2.Min(a, b) - Vector2.one * TrackSearchRadius);
                var max = RoadCell(Vector2.Max(a, b) + Vector2.one * TrackSearchRadius);
                for (int x = min.x; x <= max.x; x++)
                for (int z = min.y; z <= max.y; z++)
                {
                    var cell = new Vector2Int(x, z);
                    if (!_RailCircuitCells.TryGetValue(cell, out var segments))
                        _RailCircuitCells.Add(cell, segments = new());
                    segments.Add((points[i - 1], points[i]));
                }
            }
        }

        bool TryRailCircuit(Vector2 p, out float distance, out float height)
        {
            distance = float.PositiveInfinity;
            height = 0f;
            if (!_RailCircuitCells.TryGetValue(RoadCell(p), out var segments)) return false;
            float best = TrackSearchRadius * TrackSearchRadius;
            foreach (var (a, b) in segments)
            {
                Vector2 start = new(a.x, a.z), delta = new(b.x - a.x, b.z - a.z);
                float t = Mathf.Clamp01(Vector2.Dot(p - start, delta) / Mathf.Max(0.001f, delta.sqrMagnitude));
                float d = (start + delta * t - p).sqrMagnitude;
                if (d >= best) continue;
                best = d;
                height = Mathf.Lerp(a.y, b.y, t);
            }
            if (best >= TrackSearchRadius * TrackSearchRadius) return false;
            distance = Mathf.Sqrt(best);
            return true;
        }

        void FindCircuitRoadCrossings()
        {
            for (int route = 0; route < _RailCircuits.Count; route++)
            {
                var track = _RailCircuits[route].Points;
                float distance = 0f;
                for (int i = 1; i < track.Length; i++)
                {
                    var from = track[i - 1];
                    var to = track[i];
                    Vector2 a = new(from.x, from.z), delta = new(to.x - from.x, to.z - from.z);
                    float length = Vector3.Distance(from, to);
                    if (_RoadCells.TryGetValue(RoadCell(a), out var nearby) &&
                        RoadDistance(a + delta * 0.5f, out _) <= delta.magnitude * 0.5f + 1f)
                    {
                        // Road cells include a 72 m margin, wider than the 32 m test below.
                        foreach (var segment in nearby)
                        {
                            var offset = segment.a - a;
                            if (offset.sqrMagnitude > 32f * 32f) continue;
                            var direction = segment.b - segment.a;
                            float det = Cross(delta, direction);
                            if (Mathf.Abs(det) < 0.001f) continue;
                            float t = Cross(offset, direction) / det;
                            float u = Cross(offset, delta) / det;
                            if (t < 0f || t > 1f || u < 0f || u > 1f) continue;
                            Vector2 at = a + delta * t;
                            float rail = Mathf.Lerp(from.y, to.y, t);
                            float difference = RoadHeight(at) + 0.16f - rail;
                            if (Mathf.Abs(difference) >= 6.5f) continue;
                            bool atGrade = Mathf.Abs(difference) <= RailAtGradeTolerance;
                            _CircuitRoadGrades.Add((at, rail, atGrade ? 0.025f : Mathf.Sign(difference) * 6.5f));
                            if (atGrade && !_CircuitRoadCrossings.Exists(c => c.route == route && (c.point - at).sqrMagnitude < 81f))
                                _CircuitRoadCrossings.Add((route, distance + length * t, at));
                        }
                    }
                    distance += length;
                }
            }

            static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        }

        float GradeRoadAtCircuit(Vector2 point, float road)
        {
            if (!TryRailCircuit(point, out float distance, out float rail)) return road;
            const float approach = 30f;
            float best = approach * approach;
            float target = road;
            foreach (var grade in _CircuitRoadGrades)
            {
                if (Mathf.Abs(grade.rail - rail) > 3f) continue;
                float d = (grade.point - point).sqrMagnitude;
                if (d >= best) continue;
                best = d;
                target = rail + grade.offset;
            }
            float distanceFade = Mathf.InverseLerp(10f, 25f, distance);
            float crossingFade = 0f;
            if (best >= approach * approach)
            {
                // A wide road can touch the track even when its centerline
                // does not cross it. Preserve clearance at that outer edge.
                float difference = road - rail;
                if (Mathf.Abs(difference) >= 6.5f) return road;
                target = rail + (Mathf.Abs(difference) <= 2.5f ? 0.025f : Mathf.Sign(difference) * 6.5f);
            }
            else crossingFade = Mathf.InverseLerp(21f, approach, Mathf.Sqrt(best));
            float fade = Mathf.SmoothStep(0f, 1f, Mathf.Max(distanceFade, crossingFade));
            return Mathf.Lerp(target, road, fade);
        }

        internal bool RailSupportBlocked(Vector2 p, float upperHeight)
        {
            if (!_RailCircuitCells.TryGetValue(RoadCell(p), out var segments)) return false;
            foreach (var (a, b) in segments)
            {
                if (Mathf.Min(a.y, b.y) >= upperHeight - 4f) continue;
                Vector2 start = new(a.x, a.z), delta = new(b.x - a.x, b.z - a.z);
                float t = Mathf.Clamp01(Vector2.Dot(p - start, delta) / Mathf.Max(0.001f, delta.sqrMagnitude));
                if ((start + delta * t - p).sqrMagnitude < 7f * 7f) return true;
            }
            return false;
        }

        float CutForPerimeterRail(Vector2 p, float height)
        {
            // At a grade-separated crossing carve to the lower track.
            if (!_RailCircuitCells.TryGetValue(RoadCell(p), out var segments)) return height;
            float cap = height;
            foreach (var (a, b) in segments)
            {
                Vector2 start = new(a.x, a.z), delta = new(b.x - a.x, b.z - a.z);
                float t = Mathf.Clamp01(Vector2.Dot(p - start, delta) / Mathf.Max(0.001f, delta.sqrMagnitude));
                float sqrDistance = (start + delta * t - p).sqrMagnitude;
                if (sqrDistance >= TrackSearchRadius * TrackSearchRadius) continue;
                float blend = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(15f, TrackSearchRadius, Mathf.Sqrt(sqrDistance)));
                cap = Mathf.Min(cap, Mathf.Lerp(height, Mathf.Lerp(a.y, b.y, t) - 0.12f, blend));
            }
            return cap;
        }
    }
}
