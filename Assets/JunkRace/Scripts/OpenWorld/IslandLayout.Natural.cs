using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    public sealed partial class IslandLayout
    {
        const float RoadCellSize = 64f;
        readonly Dictionary<Vector2Int, List<(Vector2 a, Vector2 b)>> _RoadCells = new();
        readonly List<Vector2[]> _Roads = new();
        readonly List<(Vector2 point, Vector2 direction, float length, float halfWidth)> _Bridges = new();
        readonly List<float> _RailCrossings = new();
        float[] _RailLengths;
        public bool Natural { get; }
        public IReadOnlyList<Vector2[]> Roads => _Roads;
        public IReadOnlyList<(Vector2 point, Vector2 direction, float length, float halfWidth)> Bridges => _Bridges;
        public IReadOnlyList<float> RailCrossings => _RailCrossings;
        public float RailLength => Natural ? _RailLengths[_RailLengths.Length - 1] : 2f * Mathf.PI * RailRadius;
        public const int RailSteps = 720;

        static readonly Vector2[] Yards =
        {
            new Vector2(610, 80), new Vector2(360, 770),
            new Vector2(-730, 75), new Vector2(260, -740)
        };

        void BuildNaturalLayout()
        {
            var junction = new Vector2(158, 112);
            var westFork = new Vector2(-137, 33);
            var eastFork = new Vector2(438, 94);
            var desertFork = new Vector2(386, 545);
            var northFork = new Vector2(-237, -155);
            AddRoad(false, new Vector2(0, 44), new Vector2(0, 67), new Vector2(44, 97), junction);
            AddRoad(true, junction, eastFork, new Vector2(620, 215), new Vector2(610, 398),
                desertFork, new Vector2(110, 600), new Vector2(-203, 530), new Vector2(-425, 355),
                new Vector2(-387, 172), westFork, new Vector2(-112, 95),
                new Vector2(5, 126), new Vector2(88, 124));
            AddRoad(false, eastFork, new Vector2(519, 71), Yards[0]);
            AddRoad(false, desertFork, new Vector2(449, 650), Yards[1]);
            AddRoad(false, westFork, northFork, new Vector2(-400, -229), new Vector2(-607, -107), Yards[2]);
            AddRoad(false, northFork, new Vector2(-219, -366), new Vector2(-57, -519),
                new Vector2(124, -578), Yards[3]);

            _RailLengths = new float[RailSteps + 1];
            for (int i = 1; i <= RailSteps; i++)
                _RailLengths[i] = _RailLengths[i - 1] + Vector2.Distance(RailPoint(i - 1), RailPoint(i));

            IndexNaturalRoads();
        }

        void IndexNaturalRoads()
        {
            _RoadCells.Clear();
            _Bridges.Clear();
            _RailCrossings.Clear();
            for (int roadIndex = 0; roadIndex < _Roads.Count; roadIndex++)
            {
                var road = _Roads[roadIndex];
                float halfWidth = roadIndex == 1 ? 4.5f : 3.4f;
                for (int i = 1; i < road.Length; i++)
                {
                    Vector2 a = road[i - 1], b = road[i];
                    Vector2Int min = RoadCell(Vector2.Min(a, b) - Vector2.one * 72f);
                    Vector2Int max = RoadCell(Vector2.Max(a, b) + Vector2.one * 72f);
                    for (int x = min.x; x <= max.x; x++)
                    for (int z = min.y; z <= max.y; z++)
                    {
                        var cell = new Vector2Int(x, z);
                        if (!_RoadCells.TryGetValue(cell, out var segments))
                            _RoadCells.Add(cell, segments = new List<(Vector2, Vector2)>());
                        segments.Add((a, b));
                    }
                    AddBridge(a, b, halfWidth);

                    float from = RailOffset(a), to = RailOffset(b);
                    if ((from < 0f) == (to < 0f)) continue;
                    Vector2 point = Vector2.Lerp(a, b, from / (from - to));
                    float angle = Mathf.Repeat(RailAngle(point), 2f * Mathf.PI);
                    float distance = RailDistanceAt(angle);
                    if (!_RailCrossings.Exists(other => Mathf.Abs(other - distance) < 10f))
                        _RailCrossings.Add(distance);
                }
            }
            for (int i = 1; i <= RailSteps; i++) AddBridge(RailPoint(i - 1), RailPoint(i), 1.7f);
        }

        void PlaceMainYard(int seed)
        {
            var random = new System.Random(seed ^ 0x2a9c05);
            int region = random.Next(5) - 1;
            if (region < 0) return;

            Vector2 mini = RegionalYard(region);
            RaceBiome biome = Biome(mini);
            var road = _Roads[region + 2];
            int begin = Mathf.Max(0, road.Length - 45);
            for (int attempt = 0; attempt < 120; attempt++)
            {
                Vector2 join = road[random.Next(begin, road.Length)];
                Vector2 center = join + new Vector2(random.Next(-160, 161), -random.Next(140, 241));
                if (Biome(center) != biome || Vector2.Distance(center, mini) < 140f ||
                    RoadDistance(center, out _) < 103f || RailClearance(center) < 120f ||
                    Mathf.Abs(center.y - RiverZ(center.x)) < 115f ||
                    Vector2.Distance(center, LakeCenter) < 205f ||
                    Vector2.Distance(center, Quarry) < 190f ||
                    Height(center) < LakeLevel + 5f) continue;

                Vector2 gate = center + Vector2.up * 54f;
                Vector2 approach = center + Vector2.up * 90f;
                if (!KeepsAccessClear(approach, join, samples: 12)) continue;

                // Сохраняем высоту и положение уже выбранной свалки. Меняем только точку примыкания,
                // если подъезд заходит на территорию одной из мини-свалок.
                float yardHeight = RoadHeight(join);
                if (!SkirtsRegionalYards(gate, approach) ||
                    !TryFindYardRoadJoin(road, approach, join, out join)) continue;

                MainYard = center;
                MainYardHeight = yardHeight;
                var access = new List<Vector2> { gate - Vector2.up * 10f };
                void Extend(Vector2 end)
                {
                    Vector2 start = access[access.Count - 1];
                    int segments = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, end) / 4f));
                    for (int i = 1; i <= segments; i++)
                        access.Add(Vector2.Lerp(start, end, i / (float)segments));
                }
                Extend(approach);
                Extend(join);
                _Roads[0] = access.ToArray();
                IndexNaturalRoads();
                return;
            }
        }

        bool TryFindYardRoadJoin(Vector2[] road, Vector2 approach, Vector2 preferred, out Vector2 join)
        {
            join = preferred;
            if (SkirtsRegionalYards(approach, preferred)) return true;

            float bestDistance = float.PositiveInfinity;
            foreach (Vector2 candidate in road)
            {
                float distance = (candidate - preferred).sqrMagnitude;
                if (distance >= bestDistance || candidate.y < approach.y - 24f ||
                    !SkirtsRegionalYards(approach, candidate) || !KeepsAccessClear(approach, candidate)) continue;
                join = candidate;
                bestDistance = distance;
            }
            return !float.IsPositiveInfinity(bestDistance);
        }

        bool KeepsAccessClear(Vector2 start, Vector2 end, int samples = 0)
        {
            if (samples == 0) samples = Mathf.Max(12, Mathf.CeilToInt(Vector2.Distance(start, end) / 12f));
            for (int i = 0; i <= samples; i++)
            {
                Vector2 point = Vector2.Lerp(start, end, i / (float)samples);
                if (RailClearance(point) <= 22f || Mathf.Abs(point.y - RiverZ(point.x)) <= 44f ||
                    Vector2.Distance(point, LakeCenter) <= 122f) return false;
            }
            return true;
        }

        bool SkirtsRegionalYards(Vector2 start, Vector2 end)
        {
            // Огибающая 28-метрового забора плюс полотно и обочины.
            const float clearance = 30f;
            Vector2 segment = end - start;
            float lengthSquared = segment.sqrMagnitude;
            foreach (Vector2 center in _RegionalYardPositions)
            {
                float t = lengthSquared > 0f ? Mathf.Clamp01(Vector2.Dot(center - start, segment) / lengthSquared) : 0f;
                if ((center - (start + segment * t)).sqrMagnitude < clearance * clearance) return false;
            }
            return true;
        }

        void AddRoad(bool loop, params Vector2[] knots)
        {
            var samples = new List<Vector2>();
            int last = knots.Length - 1;
            for (int i = 0; i < (loop ? knots.Length : last); i++)
            {
                Vector2 a = knots[loop ? (i + last) % knots.Length : Mathf.Max(0, i - 1)];
                Vector2 b = knots[i];
                Vector2 c = knots[(i + 1) % knots.Length];
                Vector2 d = knots[loop ? (i + 2) % knots.Length : Mathf.Min(last, i + 2)];
                int steps = Mathf.CeilToInt(Vector2.Distance(b, c) / 5f);
                for (int j = 0; j < steps; j++)
                {
                    float t = (float)j / steps;
                    samples.Add(VaryLayoutPoint(0.5f * (2f * b + (c - a) * t
                        + (2f * a - 5f * b + 4f * c - d) * (t * t)
                        + (3f * b - a - 3f * c + d) * (t * t * t))));
                }
            }
            samples.Add(VaryLayoutPoint(loop ? knots[0] : knots[last]));
            _Roads.Add(samples.ToArray());
        }

        Vector2 VaryLayoutPoint(Vector2 point)
        {
            if (!_Varied) return point;
            // Центральный подъезд и переезды сохраняют профиль. За ними дороги и площадки
            // используют одно смещение, чтобы развилки и концы дорог оставались соединены.
            float weight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(340f, 590f, point.magnitude));
            weight *= Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(85f, 210f, Vector2.Distance(point, Quarry)));
            Vector2 shift = new Vector2(
                Mathf.Sin(point.y * 0.004f + _LayoutWave.x) * 122f,
                Mathf.Sin(point.x * 0.004f + _LayoutWave.y) * 104f);
            // Объезд озера и подъезды к мостам сохраняют свободный коридор.
            float lakeDistance = Vector2.Distance(point, LakeCenter);
            weight = Mathf.Min(weight, Mathf.Clamp01((lakeDistance - 118f) / 180f));
            float riverDistance = Mathf.Abs(point.y - RiverZ(point.x));
            weight = Mathf.Min(weight, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(50f, 235f, riverDistance)));
            return point + shift * weight;
        }

        public bool InRiver(Vector2 point)
        {
            float slope = (RiverZ(point.x + 1f) - RiverZ(point.x - 1f)) * 0.5f;
            return Mathf.Abs(point.x) < HalfSize &&
                Mathf.Abs(point.y - RiverZ(point.x)) <= 13f * Mathf.Sqrt(1f + slope * slope);
        }

        void AddBridge(Vector2 a, Vector2 b, float halfWidth)
        {
            float from = a.y - RiverZ(a.x), to = b.y - RiverZ(b.x);
            if ((from < 0f) == (to < 0f)) return;
            Vector2 point = Vector2.Lerp(a, b, from / (from - to));
            Vector2 direction = (b - a).normalized;
            float slope = (RiverZ(point.x + 1f) - RiverZ(point.x - 1f)) * 0.5f;
            float crossing = Mathf.Abs(direction.y - slope * direction.x);
            _Bridges.Add((point, direction, Mathf.Min(135f, 52f / Mathf.Max(0.25f, crossing)), halfWidth));
        }

        static Vector2Int RoadCell(Vector2 point) =>
            new Vector2Int(Mathf.FloorToInt(point.x / RoadCellSize), Mathf.FloorToInt(point.y / RoadCellSize));

        public float RoadDistance(Vector2 point, out Vector2 nearest)
        {
            nearest = point;
            float radius = point.magnitude;
            if (!Natural)
                return Mathf.Min(Mathf.Abs(radius - RoadRadius),
                    radius <= RegionalYardDistance ? Mathf.Min(Mathf.Abs(point.x), Mathf.Abs(point.y)) : float.PositiveInfinity);
            if (!_RoadCells.TryGetValue(RoadCell(point), out var segments)) return float.PositiveInfinity;
            float best = float.PositiveInfinity;
            foreach (var (a, b) in segments)
            {
                Vector2 delta = b - a;
                Vector2 sample = a + delta * Mathf.Clamp01(Vector2.Dot(point - a, delta) / delta.sqrMagnitude);
                float distance = (point - sample).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                nearest = sample;
            }
            return Mathf.Sqrt(best);
        }

        public float RoadHeight(Vector2 point)
        {
            float height = RoadElevation(point.magnitude);
            if (!Natural) return height;
            // Два сближающихся полотна у съезда со свалки используют общий продольный профиль.
            float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(48f, 78f, point.x))
                * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(200f, 162f, point.x))
                * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(70f, 91f, point.y))
                * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(155f, 130f, point.y));
            height = Mathf.Lerp(height, RoadElevation(new Vector2(point.x, 112f).magnitude), blend);
            if (MainYard != Vector2.zero)
                height = Mathf.Lerp(MainYardHeight, height,
                    Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(70f, 118f, MainYardDistance(point))));
            return height;
        }

        internal float RoadSurfaceHeight(Vector2 point, float crown)
        {
            float approach = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3f, 16f, RailClearance(point)));
            // Полотно переезда чуть выше балласта, головки рельсов остаются над дорогой.
            return Mathf.Lerp(RoadElevation(RailRadius) + 0.09f, RoadHeight(point) + crown, approach);
        }

        static float RailAngle(Vector2 point) => Mathf.Atan2(point.y / 0.79f, point.x - 35f);
        float RailShape(float angle) => 284f + 47f * Mathf.Sin(2f * angle + 0.7f) + 22f * Mathf.Cos(3f * angle);
        float RailOffset(Vector2 point) =>
            new Vector2(point.x - 35f, point.y / 0.79f).magnitude - RailShape(RailAngle(point));

        public float RailClearance(Vector2 point) =>
            Natural ? Mathf.Abs(RailOffset(point)) * 0.79f : Mathf.Abs(point.magnitude - RailRadius);

        public Vector2 RailPoint(int index)
        {
            float angle = index * (2f * Mathf.PI / RailSteps);
            if (!Natural) return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * RailRadius;
            float radius = RailShape(angle);
            return new Vector2(35f + radius * Mathf.Cos(angle), 0.79f * radius * Mathf.Sin(angle));
        }

        public float RailDistanceAt(float angle)
        {
            if (!Natural) return angle * RailRadius;
            float sample = Mathf.Repeat(angle, 2f * Mathf.PI) * (RailSteps / (2f * Mathf.PI));
            int i = Mathf.Min(RailSteps - 1, (int)sample);
            return Mathf.Lerp(_RailLengths[i], _RailLengths[i + 1], sample - i);
        }

        public Vector2 RailPosition(float distance)
        {
            if (!Natural) return new Vector2(Mathf.Cos(distance / RailRadius), Mathf.Sin(distance / RailRadius)) * RailRadius;
            distance = Mathf.Repeat(distance, RailLength);
            int index = System.Array.BinarySearch(_RailLengths, distance);
            if (index >= 0) return RailPoint(index);
            int next = ~index;
            return Vector2.Lerp(RailPoint(next - 1), RailPoint(next),
                Mathf.InverseLerp(_RailLengths[next - 1], _RailLengths[next], distance));
        }

        public Vector2 RailDirection(float distance) =>
            (RailPosition(distance + 1f) - RailPosition(distance - 1f)).normalized;

        Vector4 BiomeScores(Vector2 point)
        {
            Vector2 warped = point + new Vector2(
                Noise(point + new Vector2(317, -186), 0.0017f) - 0.5f,
                Noise(point + new Vector2(-169, 341), 0.0017f) - 0.5f) * _BiomeWarp;
            float forest = ((warped - new Vector2(350, -50)) / new Vector2(940, 410)).sqrMagnitude;
            float desert = ((warped - new Vector2(265, 800)) / new Vector2(920, 655)).sqrMagnitude;
            float mountains = ((warped - new Vector2(-790, 155)) / new Vector2(610, 950)).sqrMagnitude;
            float snow = ((warped - new Vector2(110, -975)) / new Vector2(990, 680)).sqrMagnitude;
            return new Vector4(forest, desert, mountains, snow);
        }

        Vector4 _BiomeBias;

        static int BestBiome(Vector4 score)
        {
            if (score.x <= Mathf.Min(score.y, score.z, score.w)) return 0;
            if (score.y <= Mathf.Min(score.z, score.w)) return 1;
            return score.z <= score.w ? 2 : 3;
        }

        RaceBiome NaturalBiome(Vector2 point) => _RegionBiomes[BestBiome(BiomeScores(point) + _BiomeBias)];

        void BalanceBiomes()
        {
            const float cell = 50f;
            var land = new List<Vector4>();
            for (float x = -HalfSize + cell * 0.5f; x < HalfSize; x += cell)
            for (float z = -HalfSize + cell * 0.5f; z < HalfSize; z += cell)
            {
                var point = new Vector2(x, z);
                if (Height(point) <= SeaLevel + 0.5f || InRiver(point) ||
                    (point - LakeCenter).sqrMagnitude < 100f * 100f) continue;
                land.Add(BiomeScores(point));
            }

            // Сдвигаем границы целых областей, сохраняя плавную форму, заданную шумом.
            var counts = new int[4];
            for (int pass = 0; pass < 128; pass++)
            {
                System.Array.Clear(counts, 0, counts.Length);
                foreach (var scores in land) counts[BestBiome(scores + _BiomeBias)]++;
                bool balanced = true;
                for (int i = 0; i < counts.Length; i++)
                {
                    float share = (float)counts[i] / land.Count;
                    balanced &= share >= 0.22f && share <= 0.28f;
                    _BiomeBias[i] += (share - 0.25f) * 1.8f;
                }
                if (balanced) return;
            }
        }

        public Vector3[] NaturalRace(int index)
        {
            if (index == 3)
            {
                var start = RegionalYard(2);
                Vector2[] waypoints = { start, new Vector2(-759, -58), new Vector2(-813, -151),
                    Quarry, new Vector2(-907, -258), new Vector2(-981, -260) };
                var course = new Vector3[waypoints.Length];
                for (int i = 0; i < course.Length; i++)
                {
                    Vector2 point = waypoints[i];
                    course[i] = new Vector3(point.x, Height(point), point.y);
                }
                return course;
            }

            var road = _Roads[index == 2 ? 5 : 1];
            int first = index == 1 ? road.Length / 5 : 0;
            int last = index == 0 ? road.Length / 2 : index == 1 ? first + road.Length - 1 : road.Length - 1;
            int count = index == 2 ? 2 : index == 1 ? 10 : 6;
            var points = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                int sample = first + (last - first) * i / (count - 1);
                Vector2 point = index == 1 ? road[sample % (road.Length - 1)] : road[sample];
                points[i] = new Vector3(point.x, RoadSurfaceHeight(point, 0.16f), point.y);
            }
            return points;
        }
    }
}
