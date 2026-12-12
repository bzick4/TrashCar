using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    public sealed partial class IslandLayout
    {
        const float RoadCellSize = 64f;
        readonly Dictionary<Vector2Int, List<(Vector2 a, Vector2 b, int road, int seg)>> _RoadCells = new();
        readonly List<Vector2[]> _Roads = new();
        readonly Dictionary<int, float[]> _RoadProfiles = new();
        readonly List<(Vector2 point, Vector2 direction, float length, float halfWidth)> _Bridges = new();
        readonly List<float> _RailCrossings = new();
        float[] _RailLengths;
        public bool Natural { get; }
        public IReadOnlyList<Vector2[]> Roads => _Roads;
        /// <summary>Профили высот дорог (индекс в Roads → высота каждого сэмпла). Серпантин v7.</summary>
        public IReadOnlyDictionary<int, float[]> RoadProfiles => _RoadProfiles;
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
            // v6+: верхний объезд гор — петля выше нижней дороги, возврат к горной свалке
            // (альтернатива, не тупик; нижняя дорога остаётся).
            if (_Version >= RoadsV6Version)
            {
                AddRoad(false,
                    new Vector2(-400, -229),
                    new Vector2(-560, -355),
                    new Vector2(-780, -320),
                    new Vector2(-910, -140),
                    new Vector2(-870, 45),
                    Yards[2]);
                // Both mountain alternatives share the same final driveway and gate.
                if (HasRoadCircuits)
                {
                    var lower = _Roads[4];
                    int join = lower.Length-1;
                    while (join > 1 && (lower[join]-RegionalYard(2)).sqrMagnitude < 100*100) join--;
                    var upper = _Roads[6];
                    int cut = upper.Length-1;
                    while (cut > 1 && (upper[cut]-RegionalYard(2)).sqrMagnitude < 123*123) cut--;
                    var merge = SampleLocalRoad(upper[cut], lower[join], 0);
                    var route = new List<Vector2>(upper[..cut]);
                    route.AddRange(merge);
                    route[^1] = lower[join];
                    _Roads[6] = route.ToArray();
                }
                // Нижняя дорога вдоль реки/сухого русла: уходит с петли у (610,398),
                // возвращается в другой точке у (-387,172) — другой вид, не параллель копия.
                AddRoad(false,
                    new Vector2(610, 398),
                    new Vector2(520, 345),
                    new Vector2(380, 315),
                    new Vector2(200, 305),
                    new Vector2(0, 325),
                    new Vector2(-180, 345),
                    new Vector2(-320, 305),
                    new Vector2(-387, 172));
            }

            // v7+: серпантин по склону — высота задана по маршруту, без ручной правки сида.
            if (_Version >= RockPassVersion)
            {
                BuildSwitchbackClimb();
                // Порядок: сначала fork/порталы/возврат в сеть, потом скала и дороги (в BuildRockPasses).
                BuildRockPasses();
            }

            _RailLengths = new float[RailSteps + 1];
            for (int i = 1; i <= RailSteps; i++)
                _RailLengths[i] = _RailLengths[i - 1] + Vector2.Distance(RailPoint(i - 1), RailPoint(i));


            // Сначала индексация колец (сбрасывает мосты), потом ветки ж/д — их мосты не теряются.
            IndexNaturalRoads();
            if (_Version >= RoadsV6Version && !HasPerimeterRail)
                BuildRailBranches();
        }

        /// <summary>Ветка ж/д: выход с основного кольца, свой путь, возврат в другой точке.</summary>
        public struct RailBranch
        {
            public float EnterDist;   // дистанция на основном кольце (вход)
            public float ExitDist;    // дистанция на кольце (выход)
            public Vector2[] Points;  // XZ ветки
            public float[] CumDist;   // накопленная длина вдоль ветки
            public float Length;
        }

        readonly List<RailBranch> _RailBranches = new();
        public IReadOnlyList<RailBranch> RailBranches => _RailBranches;

        /// <summary>
        /// Две реальные развилки ж/д (v6): по долине и вокруг горного отрога.
        /// Третьей пока нет. Колёса/кузов идут по Points без скачка на стрелке.
        /// </summary>
        void BuildRailBranches()
        {
            _RailBranches.Clear();

            // Ветка 1 — по долине (южнее основной дуги, ближе к руслу).
            var valley = new[]
            {
                RingPoint(0.12f * Mathf.PI),
                new Vector2(220f, 160f),
                new Vector2(80f, 195f),
                new Vector2(-90f, 185f),
                new Vector2(-240f, 140f),
                RingPoint(0.48f * Mathf.PI),
            };
            // Ветка 2 — огибает горный отрог (западнее кольца).
            var mountain = new[]
            {
                RingPoint(0.58f * Mathf.PI),
                new Vector2(-180f, -40f),
                new Vector2(-340f, -90f),
                new Vector2(-480f, -30f),
                new Vector2(-520f, 90f),
                new Vector2(-380f, 150f),
                RingPoint(0.95f * Mathf.PI),
            };

            if (RevisedCorridors)
            {
                AddRailBranch(FindValleyRail(0.12f, 0.48f));
                AddRailBranch(FindValleyRail(0.58f, 0.95f));
                return;
            }

            AddRailBranch(valley);
            AddRailBranch(mountain);
        }

        Vector2[] FindValleyRail(float enter, float exit)
        {
            Vector2[] best = null;
            float bestScore = float.PositiveInfinity;
            foreach (float offset in new[] { -75f, -55f, -35f, 35f, 55f, 75f })
            {
                var knots = new Vector2[15];
                float score = 0f;
                for (int i = 0; i < knots.Length; i++)
                {
                    float t = i / (knots.Length - 1f);
                    float angle = Mathf.Lerp(enter, exit, t) * Mathf.PI;
                    var radial = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle) * 0.79f);
                    knots[i] = RingPoint(angle) + radial * (offset * Mathf.Pow(Mathf.Sin(Mathf.PI * t), 2f));
                    if (i == 0) continue;
                    for (int k = 1; k <= 6; k++)
                    {
                        var p = Vector2.Lerp(knots[i - 1], knots[i], k / 6f);
                        float cover = 0f;
                        for (int side = -1; side <= 1; side++)
                            cover = Mathf.Max(cover, Height(p + radial * (side * 5f)) - RoadElevation(RailRadius));
                        score += cover * cover;
                        if (MainYardDistance(p) < 94f || IsInRockPassBore(p, out _)) score += 100000f;
                    }
                }
                if (score >= bestScore) continue;
                bestScore = score;
                best = knots;
            }
            return best;
        }

        Vector2 RingPoint(float angle)
        {
            float radius = RailShape(angle);
            return new Vector2(35f + radius * Mathf.Cos(angle), 0.79f * radius * Mathf.Sin(angle));
        }

        void AddRailBranch(Vector2[] knots)
        {
            if (knots.Length < 2) return;
            var samples = new List<Vector2>();
            int last = knots.Length - 1;
            for (int i = 0; i < last; i++)
            {
                Vector2 a = knots[Mathf.Max(0, i - 1)];
                Vector2 b = knots[i];
                Vector2 c = knots[i + 1];
                Vector2 d = knots[Mathf.Min(last, i + 2)];
                int steps = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(b, c) / 6f));
                for (int j = 0; j < steps; j++)
                {
                    float t = (float)j / steps;
                    samples.Add(Catmull(a, b, c, d, t));
                }
            }
            samples.Add(knots[last]);

            float enter = ClosestRailDist(samples[0]);
            float exit = ClosestRailDist(samples[^1]);
            if (RevisedCorridors)
            {
                samples[0] = RailPosition(enter);
                samples[^1] = RailPosition(exit);
            }
            var cum = new float[samples.Count];
            for (int i = 1; i < samples.Count; i++)
                cum[i] = cum[i - 1] + Vector2.Distance(samples[i - 1], samples[i]);

            _RailBranches.Add(new RailBranch
            {
                EnterDist = enter,
                ExitDist = exit,
                Points = samples.ToArray(),
                CumDist = cum,
                Length = cum[^1],
            });

            if (RevisedCorridors)
                for (int i = 1; i < samples.Count; i++) IndexRailSegment(samples[i - 1], samples[i]);

            // Мосты ветки — тот же список, что у основного кольца (настил/опоры по одной траектории).
            for (int i = 1; i < samples.Count; i++)
                AddBridge(samples[i - 1], samples[i], 1.7f);
        }

        static Vector2 Catmull(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t) =>
            0.5f * (2f * b + (c - a) * t
                + (2f * a - 5f * b + 4f * c - d) * (t * t)
                + (3f * b - a - 3f * c + d) * (t * t * t));

        float ClosestRailDist(Vector2 point)
        {
            float best = float.MaxValue;
            int bestI = 0;
            for (int i = 0; i < RailSteps; i++)
            {
                float d = (RailPoint(i) - point).sqrMagnitude;
                if (d < best) { best = d; bestI = i; }
            }
            float angle = bestI * (2f * Mathf.PI / RailSteps);
            return RailDistanceAt(angle);
        }

        /// <summary>Точка ветки на дистанции branchDist от входа (для поезда на ветке).</summary>
        public bool RailBranchPose(in RailBranch branch, float branchDist, out Vector2 point, out Vector2 tangent)
        {
            point = default;
            tangent = Vector2.right;
            if (branch.Points == null || branch.Points.Length < 2 || branch.Length <= 0f) return false;
            float d = Mathf.Clamp(branchDist, 0f, branch.Length);
            int lo = 0, hi = branch.CumDist.Length - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (branch.CumDist[mid] <= d) lo = mid; else hi = mid;
            }
            float span = branch.CumDist[hi] - branch.CumDist[lo];
            float t = span > 1e-5f ? (d - branch.CumDist[lo]) / span : 0f;
            point = Vector2.Lerp(branch.Points[lo], branch.Points[hi], t);
            tangent = (branch.Points[hi] - branch.Points[lo]).normalized;
            if (tangent.sqrMagnitude < 1e-6f) tangent = Vector2.right;
            return true;
        }

        void IndexNaturalRoads()
        {
            _RoadCells.Clear();
            _Bridges.Clear();
            _RailCrossings.Clear();
            for (int roadIndex = 0; roadIndex < _Roads.Count; roadIndex++)
            {
                var road = _Roads[roadIndex];
                float halfWidth = RoadHalfWidth(roadIndex == 1);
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
                            _RoadCells.Add(cell, segments = new List<(Vector2, Vector2, int, int)>());
                        segments.Add((a, b, roadIndex, i - 1));
                    }
                    if (!HasRiverNetwork) AddBridge(a, b, halfWidth);

                    float from = RailOffset(a), to = RailOffset(b);
                    if ((from < 0f) == (to < 0f)) continue;
                    Vector2 point = Vector2.Lerp(a, b, from / (from - to));
                    float angle = Mathf.Repeat(RailAngle(point), 2f * Mathf.PI);
                    float distance = RailDistanceAt(angle);
                    if (!_RailCrossings.Exists(other => Mathf.Abs(other - distance) < 10f))
                        _RailCrossings.Add(distance);
                }
            }
            if (HasRiverNetwork && _Rivers.Count > 0) AddBridgesOverRiverNetwork();
            if (!HasPerimeterRail)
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
            if (HasRiverNetwork)
                return RiverDistance(point) <= RiverNetworkHalfWidth;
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

        /// <summary>Мосты там, где уже построенные дороги/рельсы пересекают сеть рек.</summary>
        void AddBridgesOverRiverNetwork()
        {
            // One continuous deck between dry banks, including oblique crossings.
            for (int r = 0; r < _Roads.Count; r++)
            {
                var road = _Roads[r];
                float width = RoadHalfWidth(r == 1);
                int start = -1;
                for (int i = 0; i < road.Length; i++)
                {
                    bool wet = RiverDistance(road[i]) < RiverNetworkHalfWidth + width + 4;
                    if (wet && start < 0) start = Mathf.Max(0, i - 1);
                    if (start < 0 || wet && i < road.Length - 1) continue;
                    Vector2 delta = road[i] - road[start];
                    if (delta.magnitude > 1)
                        _Bridges.Add(((road[start] + road[i]) * 0.5f, delta.normalized, delta.magnitude, width));
                    start = -1;
                }
            }
        }

        /// <summary>Мелкая река в ложбине ущелья, которую перекрывает дорога (мост).</summary>
        public struct GorgeStream
        {
            public Vector2[] Path;
            public float BedY;
            public float WaterY;
            public float HalfWidth;
        }

        readonly List<GorgeStream> _GorgeStreams = new();
        public IReadOnlyList<GorgeStream> GorgeStreams => _GorgeStreams;

        /// <summary>
        /// Где полотно перекрывает ложбину ( ReliefOnly ≪ RoadSurface ): дно — под воду,
        /// в _Bridges — мост. Вызывать после индексации всех дорог.
        /// </summary>
        void FindGorgeStreams()
        {
            _GorgeStreams.Clear();
            if (!Natural || _Roads.Count == 0) return;

            for (int r = 0; r < _Roads.Count; r++)
            {
                var road = _Roads[r];
                if (road == null || road.Length < 3) continue;
                float halfWidth = RoadHalfWidth(r == 1);
                for (int i = 2; i < road.Length; i += 3)
                {
                    Vector2 a = road[i - 2], b = road[i];
                    Vector2 mid = (a + b) * 0.5f;
                    Vector2 along = b - a;
                    if (along.sqrMagnitude < 1f) continue;
                    along.Normalize();
                    Vector2 flow = new Vector2(-along.y, along.x);

                    float roadH = RoadSurfaceHeight(mid, 0.16f);
                    float natural = ReliefOnly(mid);
                    // Дорога перекрывает ложбину: рельеф под полотном заметно ниже.
                    if (roadH - natural < 6f) continue;

                    // A long shore embankment isn't a series of transverse gullies.
                    // Only span depressions with land rising on both approaches.
                    if (_Version >= CoastalVersion &&
                        (ReliefOnly(mid - along * 35) < natural + 2 ||
                         ReliefOnly(mid + along * 35) < natural + 2)) continue;

                    float bed = natural;
                    for (float d = 5f; d <= 34f; d += 5f)
                    {
                        bed = Mathf.Min(bed, ReliefOnly(mid + flow * d));
                        bed = Mathf.Min(bed, ReliefOnly(mid - flow * d));
                    }
                    if (roadH - bed < 5f) continue;

                    // Уже есть ручей/река рядом — не дублируем.
                    bool nearExisting = false;
                    foreach (var g in _GorgeStreams)
                    {
                        if (g.Path == null || g.Path.Length == 0) continue;
                        if ((g.Path[g.Path.Length / 2] - mid).sqrMagnitude < 55f * 55f)
                        {
                            nearExisting = true;
                            break;
                        }
                    }
                    if (nearExisting) continue;
                    // Не поверх главной реки — там уже мост и вода.
                    if (HasRiverNetwork ? RiverDistance(mid) < 94f : Mathf.Abs(mid.y - RiverZ(mid.x)) < 24f) continue;

                    var path = new Vector2[9];
                    for (int k = 0; k < path.Length; k++)
                        path[k] = mid + flow * ((k - 4) * 6.5f);

                    _GorgeStreams.Add(new GorgeStream
                    {
                        Path = path,
                        BedY = bed,
                        WaterY = bed + 0.45f, // мелкая, не сточный колодец
                        HalfWidth = 6.5f,
                    });

                    // Мост: дорога поперёк русла.
                    _Bridges.Add((mid, along, Mathf.Min(42f, halfWidth * 3.5f + 16f), halfWidth));
                }
            }
        }

        /// <summary>Не засыпать ложбину под полотном — иначе реке негде течь, мост ни на чём.</summary>
        void ApplyGorgeChannel(Vector2 point, float roadDistance, ref float height)
        {
            float bed = float.PositiveInfinity;
            float best = float.PositiveInfinity;
            foreach (var g in _GorgeStreams)
            {
                if (g.Path == null || g.Path.Length < 2) continue;
                for (int i = 1; i < g.Path.Length; i++)
                {
                    Vector2 a = g.Path[i - 1], b = g.Path[i];
                    Vector2 delta = b - a;
                    float t = delta.sqrMagnitude > 1e-6f
                        ? Mathf.Clamp01(Vector2.Dot(point - a, delta) / delta.sqrMagnitude)
                        : 0f;
                    Vector2 s = a + delta * t;
                    float d = (point - s).sqrMagnitude;
                    if (d >= best) continue;
                    best = d;
                    bed = g.BedY;
                }
            }
            if (float.IsPositiveInfinity(best)) return;
            float lateral = Mathf.Sqrt(best);
            float reach = 7f;
            if (lateral > reach) return;
            float channel = bed + 0.15f;
            float keep = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(reach, 2.5f, lateral));
            height = Mathf.Lerp(height, Mathf.Min(height, channel), keep);
        }

        static Vector2Int RoadCell(Vector2 point) =>
            new Vector2Int(Mathf.FloorToInt(point.x / RoadCellSize), Mathf.FloorToInt(point.y / RoadCellSize));

        public float RoadDistance(Vector2 point, out Vector2 nearest) =>
            RoadDistance(point, out nearest, out _, out _);

        public float RoadDistance(Vector2 point, out Vector2 nearest, out int roadIndex, out int segmentIndex)
        {
            nearest = point;
            roadIndex = -1;
            segmentIndex = -1;
            float radius = point.magnitude;
            if (!Natural)
                return Mathf.Min(Mathf.Abs(radius - RoadRadius),
                    radius <= RegionalYardDistance ? Mathf.Min(Mathf.Abs(point.x), Mathf.Abs(point.y)) : float.PositiveInfinity);
            if (!_RoadCells.TryGetValue(RoadCell(point), out var segments)) return float.PositiveInfinity;
            float best = float.PositiveInfinity;
            foreach (var (a, b, r, seg) in segments)
            {
                Vector2 delta = b - a;
                Vector2 sample = a + delta * Mathf.Clamp01(Vector2.Dot(point - a, delta) / delta.sqrMagnitude);
                float distance = (point - sample).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                nearest = sample;
                roadIndex = r;
                segmentIndex = seg;
            }
            return Mathf.Sqrt(best);
        }

        float SampleRoadProfile(float[] profile, int segmentIndex, Vector2 nearest, int roadIndex)
        {
            if (profile == null || profile.Length == 0) return RoadElevation(nearest.magnitude);
            if (roadIndex < 0 || roadIndex >= _Roads.Count) return profile[0];
            var road = _Roads[roadIndex];
            if (segmentIndex < 0 || segmentIndex + 1 >= road.Length || segmentIndex + 1 >= profile.Length)
                return profile[profile.Length - 1];
            Vector2 a = road[segmentIndex], b = road[segmentIndex + 1];
            Vector2 delta = b - a;
            float t = delta.sqrMagnitude > 1e-6f
                ? Mathf.Clamp01(Vector2.Dot(nearest - a, delta) / delta.sqrMagnitude)
                : 0f;
            return Mathf.Lerp(profile[segmentIndex], profile[segmentIndex + 1], t);
        }

        /// <summary>Высота полотна в точке nearest без повторного поиска дороги.</summary>
        float RoadHeightNear(Vector2 nearest, int roadIndex, int segmentIndex)
        {
            float height = RoadElevation(nearest.magnitude);
            if (roadIndex >= 0 && _RoadProfiles.TryGetValue(roadIndex, out var profile))
                height = SampleRoadProfile(profile, segmentIndex, nearest, roadIndex);
            if (HasBenchmarkValley && roadIndex == 0) return height;
            return ApplyYardRoadBlends(height, nearest);
        }

        float ApplyYardRoadBlends(float height, Vector2 point)
        {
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

        public float RoadHeight(Vector2 point)
        {
            if (!Natural) return RoadElevation(point.magnitude);
            float legacy = ApplyYardRoadBlends(RoadElevation(point.magnitude), point);
            if (_RoadProfiles.Count == 0) return legacy;

            float distance = RoadDistance(point, out var nearest, out int roadIndex, out int segmentIndex);
            if (roadIndex < 0 || distance >= 56f || !_RoadProfiles.ContainsKey(roadIndex)) return legacy;
            float profileH = RoadHeightNear(nearest, roadIndex, segmentIndex);
            float weight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(56f, 5f, distance));
            return Mathf.Lerp(legacy, profileH, weight);
        }

        internal bool RailAtRoadLevel(Vector2 point, float roadHeight, float clearance)
        {
            if (!HasPerimeterRail) return RailClearance(point) < clearance;
            return TryRailCircuit(point, out float distance, out float height) &&
                distance < clearance && Mathf.Abs(height - roadHeight) < 2.5f;
        }

        internal float RoadSurfaceHeight(Vector2 point, float crown)
        {
            if (HasPerimeterRail) return GradeRoadAtCircuit(point, RoadHeight(point) + crown);
            float clearance = RailClearance(point);
            float approach = Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(RevisedCorridors ? 8f : 3f, RevisedCorridors ? 23f : 16f, clearance));
            // Keep the road collider continuous. The ballast and both rails are
            // visible above it, including on diagonal crossings and branch lines.
            float crossingLevel = RevisedCorridors ? 0.025f : 0.09f;
            return Mathf.Lerp(RoadElevation(RailRadius) + crossingLevel, RoadHeight(point) + crown, approach);
        }

        static float RailAngle(Vector2 point) => Mathf.Atan2(point.y / 0.79f, point.x - 35f);
        float RailShape(float angle) => 284f + 47f * Mathf.Sin(2f * angle + 0.7f) + 22f * Mathf.Cos(3f * angle);
        float RailOffset(Vector2 point) =>
            new Vector2(point.x - 35f, point.y / 0.79f).magnitude - RailShape(RailAngle(point));

        readonly Dictionary<Vector2Int, List<(Vector2 a, Vector2 b)>> _BranchCells = new();

        void IndexRailSegment(Vector2 a, Vector2 b)
        {
            var min = RoadCell(Vector2.Min(a, b) - Vector2.one * 80f);
            var max = RoadCell(Vector2.Max(a, b) + Vector2.one * 80f);
            for (int x = min.x; x <= max.x; x++)
            for (int z = min.y; z <= max.y; z++)
            {
                var key = new Vector2Int(x, z);
                if (!_BranchCells.TryGetValue(key, out var segments)) _BranchCells.Add(key, segments = new());
                segments.Add((a, b));
            }
        }

        public float RailClearance(Vector2 point)
        {
            if (HasPerimeterRail)
                return TryRailCircuit(point, out float distance, out _) ? distance : float.PositiveInfinity;
            float main = MainRailClearance(point);
            if (!RevisedCorridors || !_BranchCells.TryGetValue(RoadCell(point), out var segments)) return main;
            float best = main * main;
            foreach (var (a, b) in segments)
            {
                var axis = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(point - a, axis) / Mathf.Max(0.001f, axis.sqrMagnitude));
                best = Mathf.Min(best, (a + axis * t - point).sqrMagnitude);
            }
            return Mathf.Sqrt(best);
        }

        float MainRailClearance(Vector2 point) =>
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

        /// <summary>
        /// Правило v7: серпантин по склону. Участок вдоль контура → широкие петли набора высоты →
        /// полка. Высота и уклон задаются по всему маршруту (макс. уклон — чтобы тронуться на подъёме),
        /// геометрия XZ — только новые точки; готовые дороги не перекраиваем.
        /// </summary>
        void BuildSwitchbackClimb()
        {
            const float maxGrade = 0.07f;
            const float desiredRise = 40f;
            var core = new Vector2(-790f, 155f);
            var footSearch = core + new Vector2(250f, -230f);

            // Старт — ближайший сэмпл уже существующей дороги (не трогаем её геометрию).
            Vector2 start = default;
            int bestRoad = -1;
            float bestD = float.MaxValue;
            for (int r = 0; r < _Roads.Count; r++)
            {
                var road = _Roads[r];
                for (int i = 0; i < road.Length; i++)
                {
                    float d = Vector2.Distance(road[i], footSearch);
                    if (d >= bestD) continue;
                    bestD = d;
                    start = road[i];
                    bestRoad = r;
                }
            }
            if (bestRoad < 0 || bestD > 560f) return;

            Vector2 toward = core - start;
            if (toward.sqrMagnitude < 1f) toward = Vector2.left;
            toward.Normalize();
            // Чуть вбок от ядра: полка смотрит в долину, не в пик.
            Vector2 shelfDir = (toward + new Vector2(0.2f, -0.4f)).normalized;
            float startH = RoadHeightNear(start, -1, -1);

            // Цель: дальше в склон; длина маршрута даёт уклон ≤ maxGrade при нужном наборе высоты.
            float straight = Mathf.Clamp(desiredRise / (maxGrade * 0.82f), 280f, 520f);
            Vector2 end = start + shelfDir * straight;
            if (!IsSwitchbackEndpoint(end, startH + desiredRise)) return;

            var knots = BuildSerpentineKnots(start, end, bandHalf: 78f, alongSlope: 72f);
            if (knots == null || knots.Length < 6) return;

            var samples = SampleCatmullXZ(knots, step: 5f);
            if (samples == null || samples.Length < 12) return;
            if (!IsSwitchbackPathClear(samples)) return;

            float endH = Mathf.Min(startH + desiredRise, startH + maxGrade * 0.9f * PathLength(samples));
            var profile = BuildRoadProfile(samples, startH, endH, maxGrade);
            if (profile == null) return;

            _Roads.Add(samples);
            _RoadProfiles[_Roads.Count - 1] = profile;
        }

        bool IsSwitchbackEndpoint(Vector2 end, float minHeight)
        {
            if (Mathf.Abs(end.x) > 1680f || Mathf.Abs(end.y) > 1680f) return false;
            if (InRiver(end) && !IsFord(end)) return false;
            if (WaterDepth(end) > 0.2f) return false;
            if (RailClearance(end) < 48f) return false;
            if (Vector2.Distance(end, LakeCenter) < 170f) return false;
            if ((end - Quarry).sqrMagnitude < 150f * 150f) return false;
            for (int i = 0; i < 4; i++)
                if (Vector2.Distance(end, RegionalYard(i)) < 170f) return false;
            if (MainYard != Vector2.zero && MainYardDistance(end) < 200f) return false;
            // Полка выше стартовой отметки (набор высоты), но не «в облаках».
            float natural = Height(end);
            return minHeight > RoadElevation(end.magnitude) + 8f &&
                   natural > SeaLevel + 12f;
        }

        /// <summary>Вдоль склона, затем петли в бок, выход к end. Без VaryLayoutPoint — геометрия серпантина.</summary>
        static Vector2[] BuildSerpentineKnots(Vector2 start, Vector2 end, float bandHalf, float alongSlope)
        {
            Vector2 delta = end - start;
            float straight = delta.magnitude;
            if (straight < 80f) return null;
            Vector2 fwd = delta / straight;
            Vector2 side = new Vector2(-fwd.y, fwd.x);
            // Направление «вдоль склона» — противоположное боку петель, с небольшим наклоном к набору.
            Vector2 contour = (side * 0.85f + fwd * 0.25f).normalized;

            var knots = new List<Vector2>(16) { start };
            // 1) Участок вдоль склона (малый набор высоты).
            Vector2 alongPoint = start + contour * alongSlope;
            knots.Add(alongPoint);

            // 2) Набор высоты широкими петлями.
            int legs = Mathf.Clamp(Mathf.RoundToInt(straight / 95f), 4, 7);
            for (int i = 0; i < legs; i++)
            {
                float t = 0.18f + 0.7f * (i + 1f) / legs;
                float lateral = (i % 2 == 0 ? 1f : -1f) * bandHalf;
                if (i >= legs - 1) lateral *= 0.35f;
                Vector2 p = start + fwd * (straight * t) + side * lateral;
                p.x = Mathf.Clamp(p.x, -1750f, 1750f);
                p.y = Mathf.Clamp(p.y, -1750f, 1750f);
                knots.Add(p);
            }

            // 3) Выход на полку.
            knots.Add(end);
            return knots.ToArray();
        }

        static Vector2[] SampleCatmullXZ(Vector2[] knots, float step)
        {
            if (knots == null || knots.Length < 2) return null;
            var samples = new List<Vector2>(knots.Length * 8);
            int last = knots.Length - 1;
            for (int i = 0; i < last; i++)
            {
                Vector2 a = knots[Mathf.Max(0, i - 1)];
                Vector2 b = knots[i];
                Vector2 c = knots[i + 1];
                Vector2 d = knots[Mathf.Min(last, i + 2)];
                int steps = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(b, c) / step));
                for (int j = 0; j < steps; j++)
                {
                    float t = (float)j / steps;
                    samples.Add(0.5f * (2f * b + (c - a) * t
                        + (2f * a - 5f * b + 4f * c - d) * (t * t)
                        + (3f * b - a - 3f * c + d) * (t * t * t)));
                }
            }
            samples.Add(knots[last]);
            return samples.ToArray();
        }

        bool IsSwitchbackPathClear(Vector2[] samples)
        {
            int bad = 0;
            int railHits = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                Vector2 p = samples[i];
                if (Mathf.Abs(p.x) > 1780f || Mathf.Abs(p.y) > 1780f) return false;
                if (WaterDepth(p) > 0.35f && !IsFord(p)) bad++;
                if (RailClearance(p) < 14f) railHits++;
                for (int y = 0; y < 4; y++)
                    if (Vector2.Distance(p, RegionalYard(y)) < 70f) bad++;
                if (MainYard != Vector2.zero && MainYardDistance(p) < 90f) bad++;
                if ((p - Quarry).sqrMagnitude < 110f * 110f) bad++;
            }
            // Ж/д: короткий проход через переезд допустим (IndexNaturalRoads добавит crossing),
            // длинная трасса вдоль рельс — нет.
            if (railHits > samples.Length / 6) return false;
            return bad <= samples.Length / 20;
        }

        static float PathLength(Vector2[] samples)
        {
            float total = 0f;
            for (int i = 1; i < samples.Length; i++)
                total += Vector2.Distance(samples[i - 1], samples[i]);
            return total;
        }

        /// <summary>
        /// Плавный продольный профиль: старт и финиш сглажены (машина трогается на подъёме),
        /// уклон не выше maxGrade, вертикальные перегибы сняты скользящим средним.
        /// </summary>
        static float[] BuildRoadProfile(Vector2[] samples, float startH, float endH, float maxGrade)
        {
            int n = samples.Length;
            if (n < 2) return null;
            var cum = new float[n];
            for (int i = 1; i < n; i++)
                cum[i] = cum[i - 1] + Vector2.Distance(samples[i - 1], samples[i]);
            float total = cum[n - 1];
            if (total < 40f) return null;

            // Достигаемый набор: уклон вдоль маршрута ≤ maxGrade.
            float reachable = startH + maxGrade * 0.9f * total;
            float targetEnd = Mathf.Min(endH, reachable);
            if (targetEnd < startH + 4f) targetEnd = startH + Mathf.Min(6f, maxGrade * 0.5f * total);

            var h = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = cum[i] / total;
                // Мягкий старт/финиш, устойчивый серединный уклон.
                float s = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.05f) / 0.9f));
                h[i] = Mathf.Lerp(startH, targetEnd, s);
            }

            for (int pass = 0; pass < 10; pass++)
            {
                for (int i = 1; i < n; i++)
                {
                    float run = cum[i] - cum[i - 1];
                    if (run < 0.05f) continue;
                    float dh = h[i] - h[i - 1];
                    float maxDh = maxGrade * run;
                    if (Mathf.Abs(dh) <= maxDh) continue;
                    float excess = (Mathf.Abs(dh) - maxDh) * 0.5f * Mathf.Sign(dh);
                    h[i] -= excess;
                    h[i - 1] += excess * 0.35f;
                }
                h[0] = startH;
                h[n - 1] = targetEnd;
            }

            var smoothed = new float[n];
            smoothed[0] = startH;
            smoothed[n - 1] = targetEnd;
            for (int i = 1; i < n - 1; i++)
                smoothed[i] = (h[i - 1] + 2f * h[i] + h[i + 1]) * 0.25f;
            // Фиксируем края после сглаживания.
            smoothed[0] = startH;
            smoothed[1] = Mathf.Lerp(startH, smoothed[1], 0.5f);
            smoothed[n - 1] = targetEnd;
            smoothed[n - 2] = Mathf.Lerp(targetEnd, smoothed[n - 2], 0.5f);

            // Контроль уклона после сглаживания.
            for (int pass = 0; pass < 6; pass++)
            {
                bool ok = true;
                for (int i = 1; i < n; i++)
                {
                    float run = cum[i] - cum[i - 1];
                    if (run < 0.05f) continue;
                    if (Mathf.Abs(smoothed[i] - smoothed[i - 1]) <= maxGrade * run + 0.02f) continue;
                    ok = false;
                    float mid = (smoothed[i] + smoothed[i - 1]) * 0.5f;
                    float cap = maxGrade * run;
                    float dh = smoothed[i] - smoothed[i - 1];
                    if (Mathf.Abs(dh) > cap)
                    {
                        smoothed[i] = mid + Mathf.Sign(dh) * cap * 0.5f;
                        smoothed[i - 1] = mid - Mathf.Sign(dh) * cap * 0.5f;
                    }
                }
                smoothed[0] = startH;
                smoothed[n - 1] = targetEnd;
                if (ok) break;
            }

            return smoothed;
        }
    }
}
