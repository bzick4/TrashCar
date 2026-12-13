using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    /// <summary>Чистые данные острова. Координаты отсчитываются от центральной свалки.</summary>
    public sealed partial class IslandLayout
    {
        public enum SurfaceKind { Dirt, Sand, Snow, Rock, Mud, Ice, ShallowWater, Ford }

        /// <summary>Текущая версия генератора (новые миры). Старые сида строятся по своей версии.</summary>
        const int MountainRangeVersion = 16;
        const int FoothillVersion = 17;
        const int GroveVersion = 18;
        const int LakeshoreVersion = 19;
        const int RampSiteVersion = 20;
        const int CircuitVersion = 21;
        const int CoastalVersion = 22;
        const int LakesVersion = 23;
        const int PairedSwitchVersion = 24;
        public const int Version = PairedSwitchVersion;
        internal bool PairedSwitches => _Version >= PairedSwitchVersion;
        internal float LakeScale => _Version >= LakesVersion ? 1.41421356f : 1f;
        readonly List<(Vector2 center, float level)> _lakes = new(3);
        public IReadOnlyList<(Vector2 center, float level)> Lakes => _lakes;

        internal Vector2 NearestLake(Vector2 p, out float level)
        {
            Vector2 center = LakeCenter;
            level = LakeSurface;
            for (int i = 1; i < _lakes.Count; i++)
            {
                var lake = _lakes[i];
                if ((p-lake.center).sqrMagnitude >= (p-center).sqrMagnitude) continue;
                center = lake.center;
                level = lake.level;
            }
            return center;
        }

        internal float LakeHeightAt(Vector2 p)
        {
            NearestLake(p, out float level);
            return level;
        }

        internal float LakeDistance(Vector2 p) => Vector2.Distance(p, NearestLake(p,out _)) / LakeScale;
        internal bool HasRoadCircuits => _Version >= CircuitVersion;
        internal bool RaisedLake => _Version >= LakeshoreVersion;
        public float LakeSurface { get; private set; } = LakeLevel;
        bool _lakeReady;
        internal bool HasSlopeGroves => _Version >= GroveVersion;
        internal bool HasFoothills => _Version >= FoothillVersion;
        internal bool HasMountainRanges => _Version >= MountainRangeVersion;
        internal const int BenchmarkValleyVersion = 14;
        internal bool HasBenchmarkValley => _Version == BenchmarkValleyVersion;
        const int RockPassVersion = 7;
        public bool RevisedCorridors => _Version >= 8;
        /// <summary>
        /// Порог старой раскладки/рельефа v5 (shuffle регионов, оси гор/снега).
        /// НЕ поднимать вместе с Version: сохранения с GeneratorVersion=5 обязаны
        /// проходить именно этот блок, иначе старая карта ломается.
        /// </summary>
        public const int BiomesV5Version = 5;
        /// <summary>Четыре биома и верхний/нижний объезды — с v6; не поднимать вместе с Version.</summary>
        public const int BiomesV6Version = 6;
        /// <summary>Дорожные петли v6 и ж/д-ветки; не поднимать вместе с Version.</summary>
        public const int RoadsV6Version = 6;
        const int BalancedVersion = 4;
        const int VariedVersion = 3;
        const int FirstNaturalVersion = 2;
        public const int LegacyVersion = 1;
        public const float HalfSize = 2000f;
        public const float SeaLevel = -24f;
        public const float RailRadius = 230f;
        public const float RoadRadius = 380f;
        /// <summary>Полуширина полотна относительно прежних 3.4 / 4.5 (+40%).</summary>
        public const float RoadWidthScale = 1.4f;
        /// <summary>Полуширина: mainLoop — кольцо/петля, иначе обычные и локальные дороги.</summary>
        public static float RoadHalfWidth(bool mainLoop) =>
            (mainLoop ? 4.5f : 3.4f) * RoadWidthScale;
        /// <summary>Макс. крутизна бока среза/насыпи у обычной дороги:30° (tan≈0.577).</summary>
        public const float MaxRoadSideSlope = 0.5774f;
        public const float RegionalYardDistance = 650f;
        public const float LakeLevel = 8f;
        public const float RiverLevel = 4f;
        public const float QuarryFloor = 43f;
        public static readonly Vector2 Quarry = new Vector2(-810f, -250f);

        /// <summary>Броды через реку (по x): дно поднято, глубина ≈ FordDepth — можно переезжать.</summary>
        public static readonly float[] FordX = { -680f, -120f, 320f, 760f };
        public const float FordHalfWidth = 26f;
        public const float FordDepth = 0.45f;

        readonly Vector2 _NoiseOrigin;
        readonly float _CoastPhase;
        readonly bool _Varied;
        readonly Vector2 _CoastCenter;
        readonly Vector2 _CoastScale;
        readonly float _CoastDetailPhase;
        readonly float _ReliefScale;
        readonly Vector2 _LayoutWave;
        readonly RaceBiome[] _RegionBiomes = { RaceBiome.Forest, RaceBiome.Desert, RaceBiome.Mountains, RaceBiome.Snow };
        readonly Vector2 _MountainAxis = Vector2.left, _SnowAxis = Vector2.down;
        readonly float _RiverShift, _ShoreBays;
        readonly float _RiverScale = 1f, _BiomeWarp = 420f;
        /// <summary>Версия, с которой построен этот экземпляр (для Height и дорог).</summary>
        readonly int _Version;
        public Vector2 LakeCenter { get; private set; }
        public Vector2 MainYard { get; private set; }
        public float MainYardHeight { get; private set; }
        internal Vector3 MainYardOrigin => new Vector3(MainYard.x, MainYardHeight, MainYard.y);
        internal float MainYardDistance(Vector2 point)
        {
            var local = point - MainYard;
            return Mathf.Max(Mathf.Abs(local.x), Mathf.Abs(local.y + 5f));
        }

        public static bool SupportsVersion(int version) => version >= LegacyVersion && (version <= Version || version == BenchmarkValleyVersion);

        readonly int _Seed;
        bool _Built;

        public IslandLayout(int seed, int version = Version)
            : this(seed, version, deferBuild: false)
        {
        }

        /// <summary>
        /// deferBuild=true — только инициализация; тяжёлые шаги через BuildSteps() (покадрово).
        /// false — как раньше, всё сразу (валидатор/редактор).
        /// </summary>
        public IslandLayout(int seed, int version, bool deferBuild)
        {
            _Seed = seed;
            _Version = version;
            Natural = version >= FirstNaturalVersion;
            _Varied = version >= VariedVersion;
            var random = new System.Random(seed);
            _NoiseOrigin = new Vector2(random.Next(200, 3000), random.Next(200, 3000));
            _CoastPhase = (float)random.NextDouble() * 2f * Mathf.PI;
            LakeCenter = new Vector2(random.Next(460, 520), random.Next(190, 245));
            _CoastCenter = Natural ? new Vector2(190f, -110f) : Vector2.zero;
            _CoastScale = Vector2.one;
            _ReliefScale = 1f;
            if (_Varied)
            {
                float Range(float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());
                _CoastCenter = new Vector2(Range(-145f, 180f), Range(-150f, 140f));
                _CoastScale = new Vector2(Range(0.87f, 1.12f), Range(0.87f, 1.12f));
                _CoastDetailPhase = Range(0f, 2f * Mathf.PI);
                _ReliefScale = Range(0.76f, 1.26f);
                _LayoutWave = new Vector2(Range(0f, 2f * Mathf.PI), Range(0f, 2f * Mathf.PI));
            }
            // Порог v5 (не Version!): старые сида с GeneratorVersion=5 обязаны попадать сюда.
            if (version >= BiomesV5Version)
            {
                for (int i = _RegionBiomes.Length - 1; i > 0; i--)
                {
                    int j = random.Next(i + 1);
                    (_RegionBiomes[i], _RegionBiomes[j]) = (_RegionBiomes[j], _RegionBiomes[i]);
                }
                _MountainAxis = Axis(YardIndexForBiome(RaceBiome.Mountains));
                _SnowAxis = Axis(YardIndexForBiome(RaceBiome.Snow));
                _BiomeWarp = 600f + 140f * (float)random.NextDouble();
                _ShoreBays = 60f + 80f * (float)random.NextDouble();
                _RiverShift = Mathf.Lerp(-65f, 65f, (float)random.NextDouble());
                _RiverScale = Mathf.Lerp(0.74f, 1.16f, (float)random.NextDouble());
            }
            if (Natural)
            {
                LakeCenter += new Vector2(360f, 185f);
                for (int i = 0; i < _RegionalYardPositions.Length; i++)
                    _RegionalYardPositions[i] = VaryLayoutPoint(Yards[i]);
                if (HasBenchmarkValley)
                    LakeCenter = BenchmarkValleyOrigin + new Vector2(-126f, 193f);
                if (!deferBuild) BuildNaturalWorld();
            }
            else
                for (int i = 0; i < _RegionalYardPositions.Length; i++)
                    _RegionalYardPositions[i] = Axis(i) * RegionalYardDistance;
        }

        /// <summary>Полная сборка разметки (синхронно) — для валидатора и редактора.</summary>
        void BuildNaturalWorld()
        {
            var steps = BuildSteps();
            while (steps.MoveNext()) { }
        }

        public System.Collections.IEnumerator BuildSteps()
        {
            if (_Built) yield break;
            if (!Natural)
            {
                _Built = true;
                yield break;
            }

            _Built = true; // не даём пересечься с синхронным BuildNaturalWorld
            BuildNaturalLayout();
            yield return null;

            if (_Version >= BalancedVersion)
            {
                BalanceBiomes();
                if (HasBenchmarkValley) InstallBenchmarkValley();
                else PlaceMainYard(_Seed);
            }
            yield return null;

            if (HasRoadCircuits)
                foreach (var step in BuildRoadCircuits()) yield return step;
            else if (_Version >= LocalRoadVersion) BuildLocalRoadNetwork(_Seed);
            yield return null;

            if (HasRiverNetwork)
            {
                foreach (var step in BuildRiverNetwork()) yield return step;
                IndexNaturalRoads();
            }
            yield return null;

            if (HasPerimeterRail)
                foreach (var step in BuildPerimeterRail()) yield return step;
            yield return null;
            FindGorgeStreams();
            if (RaisedLake)
            {
                if (_Version >= LakesVersion)
                {
                    foreach (var step in SelectBiomeLakes()) yield return step;
                    yield return null;
                    if (_lakes.Count > 0) (LakeCenter, LakeSurface) = _lakes[0];
                }
                else
                {
                    LakeCenter = SelectLakeSite();
                    _lakes.Add((LakeCenter, LakeSurface));
                }
                _lakeReady = _lakes.Count > 0;
                if (_Version >= RampSiteVersion) SelectRampSites();
            }
        }

        // Sample the completed landscape before carving. Keep the lake clear of
        // corridors, including tracks outside the narrow rail lookup grid.
        Vector2 SelectLakeSite()
        {
            Vector2 best = LakeCenter;
            float bestScore = float.PositiveInfinity;
            for (int ring = 0; ring <= 14; ring++)
            {
                int count = Mathf.Max(1, ring * 6);
                for (int i = 0; i < count; i++)
                {
                    float angle = i * 2f * Mathf.PI / count;
                    Vector2 p = LakeCenter + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (ring * 65);
                    if (p.magnitude > 1320 || MainYardDistance(p) < 205 || RiverDistance(p) < 170 ||
                        Vector2.Distance(p, Quarry) < 240 || !ClearLakeSite(p,0)) continue;
                    float low = float.PositiveInfinity, high = float.NegativeInfinity, sum = 0;
                    for (int k = 0; k < 16; k++)
                    {
                        float a = k * Mathf.PI / 8;
                        Vector2 bank = p + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 98;
                        float y = Height(bank);
                        low = Mathf.Min(low, y);
                        high = Mathf.Max(high, y);
                        sum += y;
                    }
                    if (low < 16 || Height(p) < 16) continue;
                    float score = high - low + ring * 3;
                    if (score >= bestScore) continue;
                    bestScore = score;
                    best = p;
                    LakeSurface = sum / 16 - 2.4f;
                }
                if (bestScore <= (ring + 1) * 3) break;
            }
            if (float.IsInfinity(bestScore)) LakeSurface = Mathf.Max(12, Height(best) - 3);
            return best;

        }

        // Search the completed transport network. A shared scale preserves the
        // shoreline profile while doubling its horizontal area.
        IEnumerable<object> SelectBiomeLakes()
        {
            var candidates = new List<(float score, Vector2 p, float level, RaceBiome biome)>();
            for (int x = -1840; x <= 1840; x += 24)
            for (int z = -1840; z <= 1840; z += 24)
            {
                if (z == -1840) yield return null;
                Vector2 p = new(x,z);
                var biome = Biome(p);
                if (biome != RaceBiome.Forest && biome != RaceBiome.Desert) continue;
                if (MainYardDistance(p) < 198 || (p-Quarry).sqrMagnitude < 244*244 ||
                    ReliefOnly(p) < 0 || RoadDistance(p,out _) < 122) continue;
                float low = float.PositiveInfinity, high = float.NegativeInfinity, sum = 0;
                int outside = 0;
                for (int k = 0; k < 16; k++)
                {
                    float a = k * Mathf.PI / 8;
                    Vector2 ray = new(Mathf.Cos(a),Mathf.Sin(a));
                    if (Biome(p + ray * 100) != biome) outside++;
                    float y = ReliefOnly(p + ray * 113);
                    low = Mathf.Min(low,y);
                    high = Mathf.Max(high,y);
                    sum += y;
                }
                if (low < SeaLevel + 6) continue;
                candidates.Add((high-low + outside*25 + Mathf.Max(0,12-low)*2,p,sum/16-2.4f,biome));
            }
            candidates.Sort((a,b) => a.score.CompareTo(b.score));
            foreach (var biome in new[]{RaceBiome.Desert,RaceBiome.Forest,RaceBiome.Forest})
            {
                int before = _lakes.Count;
                foreach (float margin in new[]{32f, -13f})
                {
                    if (_lakes.Count > before) break;
                    int examined = 0;
                    foreach (var candidate in candidates)
                    {
                        if (++examined % 16 == 0) yield return null;
                        if (candidate.biome != biome) continue;
                        var p = candidate.p;
                        if (_lakes.Exists(l => (p-l.center).sqrMagnitude < 320*320) ||
                            !ClearLakeSite(p,margin)) continue;
                        _lakes.Add((p,candidate.level));
                        break;
                    }
                }
            }
            if (_lakes.Count != 3) Debug.LogWarning($"Only {_lakes.Count} safe lake sites found.");
        }

        bool ClearLakeSite(Vector2 p, float extra)
        {
            for (int j = 0; j < 4; j++)
                if ((RegionalYard(j) - p).sqrMagnitude < (170+extra)*(170+extra)) return false;
            foreach (var river in _Rivers)
                if (NearPath(river.Path, 175)) return false;
            foreach (var stream in _GorgeStreams)
                if (NearPath(stream.Path, 130)) return false;
            foreach (var path in Roads)
                if (NearPath(path, 135)) return false;
            foreach (var route in RailCircuits)
                foreach (var q in route.Points)
                    if ((new Vector2(q.x, q.z) - p).sqrMagnitude < (135+extra)*(135+extra)) return false;
            return true;

            bool NearPath(Vector2[] path, float radius)
            {
                radius += extra;
                if (path == null) return false;
                for (int k = 1; k < path.Length; k++)
                {
                    var a = path[k - 1];
                    var b = path[k];
                    if (p.x < Mathf.Min(a.x,b.x) - radius || p.x > Mathf.Max(a.x,b.x) + radius ||
                        p.y < Mathf.Min(a.y,b.y) - radius || p.y > Mathf.Max(a.y,b.y) + radius) continue;
                    Vector2 d = b - a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, d) / Mathf.Max(0.001f, d.sqrMagnitude));
                    if ((a + t * d - p).sqrMagnitude < radius * radius) return true;
                }
                return false;
            }
        }

        public float RiverZ(float x) => Natural
            ? 300f + _RiverShift + _RiverScale * (71f * Mathf.Sin(x * 0.0037f + _CoastPhase) + 46f * Mathf.Sin(x * 0.007f - 0.8f))
            : 141f + 19f * Mathf.Sin(x * 0.007f + _CoastPhase);
        readonly Vector2[] _RegionalYardPositions = new Vector2[4];
        public Vector2 RegionalYard(int index) => _RegionalYardPositions[index];
        public int YardIndexForBiome(RaceBiome biome) => System.Array.IndexOf(_RegionBiomes, biome);

        /// <summary>
        /// Каскадёрские площадки по биомам: точка вылета и направление прыжка.
        /// Испытательный трамплин — на открытом участке вдали от центральной свалки, остальные — в лесу, пустыне,
        /// горах, снегу и у причала (у озера, его центр зависит от seed).
        /// </summary>
        public Vector2 QuarryLip { get; private set; } = Quarry + Vector2.up;
        readonly List<(Vector2 at, Vector2 dir, string name)> _stunts = new();
        bool _sitesSelected;
        readonly List<float> _rampBases = new();

        void SelectRampSites()
        {
            // The road cut can reach the southern half of the quarry.
            float leastVariation = float.PositiveInfinity;
            for (int z = 18; z >= -6; z -= 4)
            for (int x = -10; x <= 10; x += 5)
            {
                var lip = Quarry + new Vector2(x, z);
                float variation = Mathf.Abs(x) * 0.01f;
                for (int j = -20; j <= 8; j += 4)
                for (int k = -8; k <= 8; k += 4)
                {
                    var sample = lip + new Vector2(k, j);
                    variation += Mathf.Abs(TerrainHeight(sample) - QuarryFloor);
                    if (RoadDistance(sample, out _) < 10 || RailClearance(sample) < 8) variation += 100;
                }
                if (variation >= leastVariation) continue;
                leastVariation = variation;
                QuarryLip = lip;
            }
            var targets = StuntSites();
            _sitesSelected = true;
            foreach (var target in targets)
            {
                float best = float.PositiveInfinity;
                Vector2 chosen = target.at;
                for (int i = 0; i < 140; i++)
                {
                    float angle = i * 2.399963f;
                    var at = target.at + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (14f * Mathf.Sqrt(i));
                    if (MainYardDistance(at) < 140 || LakeDistance(at) < 110 ||
                        (at - Quarry).sqrMagnitude < 100*100 || _stunts.Exists(s => (at-s.at).sqrMagnitude < 100*100)) continue;
                    bool clear = true;
                    for (int y = 0; y < 4; y++)
                        if ((at - RegionalYard(y)).sqrMagnitude < 105*105) clear = false;
                    float low = float.PositiveInfinity, high = float.NegativeInfinity;
                    for (int z = -32; clear && z <= 40; z += 8)
                    for (int x = -10; clear && x <= 10; x += 10)
                    {
                        Vector2 p = at + target.dir * z + Vector2.Perpendicular(target.dir) * x;
                        if (RoadDistance(p, out _) < 23 || RailClearance(p) < 20 ||
                            RiverDistance(p) < 32 || TryGorgeWater(p, out _) || InLake(p))
                        { clear = false; break; }
                        float h = Height(p);
                        low = Mathf.Min(low, h);
                        high = Mathf.Max(high, h);
                    }
                    float score = high - low + Mathf.Sqrt(i) * 0.35f;
                    if (!clear || low < SeaLevel + 2 || high - low > 12 || score >= best) continue;
                    chosen = at;
                    best = score;
                    if (score < 2) break;
                }
                if (float.IsInfinity(best)) continue;
                _rampBases.Add(Height(chosen - target.dir * 5.5f));
                _stunts.Add((chosen, target.dir, target.name));
            }
        }

        public List<(Vector2 at, Vector2 dir, string name)> StuntSites()
        {
            if (_sitesSelected) return new(_stunts);
            var sites = new List<(Vector2, Vector2, string)>
            {
                (new Vector2(700f, -115f), Vector2.right, "Испытательный трамплин"),
                (new Vector2(720f, 140f), new Vector2(0f, 1f), "Лесной овраг"),
                (new Vector2(260f, 720f), new Vector2(1f, 0f), "Пустынный каньон"),
                (new Vector2(-720f, -120f), new Vector2(-1f, 0f), "Горный обрыв"),
                (new Vector2(-140f, -720f), new Vector2(0f, -1f), "Снежный спуск"),
                (LakeCenter + new Vector2(0f, 115f), Vector2.up, "Причал"),
            };
            return sites;
        }

        /// <summary>0..1 — насколько точка на броде (вблизи одного из FordX и в русле реки).</summary>
        public float FordBlend(Vector2 point)
        {
            if (HasRiverNetwork)
            {
                return 0f;
            }
            float riverDist = Mathf.Abs(point.y - RiverZ(point.x));
            if (riverDist > FordHalfWidth * 1.4f) return 0f;
            float along = 0f;
            foreach (float x in FordX)
            {
                float t = Mathf.InverseLerp(FordHalfWidth * 1.4f, 0f, Mathf.Abs(point.x - x));
                if (t > along) along = t;
            }
            return Mathf.SmoothStep(0f, 1f, along) * Mathf.SmoothStep(0f, 1f, 1f - riverDist / (FordHalfWidth * 1.4f));
        }

        /// <summary>Точка на броде — глубина меньше FordDepth, переезжаемо.</summary>
        public bool IsFord(Vector2 point) => FordBlend(point) > 0.5f;

        /// <summary>Глубина воды над точкой (учитывая поднятые броды); 0 — вне воды.</summary>
        public float WaterDepth(Vector2 point)
        {
            // Река/ручей в ущелье (не главное русло) — мелкая.
            if (TryGorgeWater(point, out float gorgeSurface))
            {
                float gorgeDepth = gorgeSurface - Height(point);
                return gorgeDepth > 0.05f ? gorgeDepth : 0f;
            }

            float surface;
            float radius = point.magnitude;
            if (!Natural && radius > 1700f) surface = SeaLevel;
            else if (InLake(point)) surface = LakeHeightAt(point);
            else if (Natural ? InRiver(point) : Mathf.Abs(point.y - RiverZ(point.x)) < 28f && Mathf.Abs(point.x) < 1500f)
                surface = HasRiverNetwork ? RiverSurfaceNear(point) : RiverLevel;
            else if (Natural) surface = SeaLevel;
            else return 0f;
            float ground = Height(point);
            float depth = surface - ground;
            return depth > 0.05f ? depth : 0f;
        }

        /// <summary>Поверхность воды в ложбине ущелья; false — не ручей.</summary>
        public bool TryGorgeWater(Vector2 point, out float surfaceY)
        {
            surfaceY = 0f;
            if (_GorgeStreams == null || _GorgeStreams.Count == 0) return false;
            const float reach = 6.5f;
            float best = reach * reach;
            float surface = 0f;
            bool found = false;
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
                    surface = g.WaterY;
                    found = true;
                }
            }
            if (!found) return false;
            surfaceY = surface;
            return true;
        }

        /// <summary>
        /// Тип покрытия под колесом. height — высота точки (из рейкаста),
        /// depth — глубина воды там же (0 вне воды).
        /// </summary>
        public SurfaceKind SurfaceAt(Vector2 point, float height, float depth)
        {
            if (depth > 0f)
            {
                if (IsFord(point)) return SurfaceKind.Ford;
                return SurfaceKind.ShallowWater;
            }
            // Мокрый грунт у воды: грязь на берегах реки и озера.
            float riverDist = RiverDistance(point);
            float lakeDist = LakeDistance(point);
            bool wetShore = (riverDist < 34f || lakeDist < 118f) && height > SeaLevel + 0.5f;

            switch (Biome(point))
            {
                case RaceBiome.Desert:
                    return SurfaceKind.Sand;
                case RaceBiome.Snow:
                    // Лёд: снег у воды (замёрзшее мелководье) — скользко, зато почти без сопротивления.
                    return wetShore ? SurfaceKind.Ice : SurfaceKind.Snow;
                case RaceBiome.Mountains:
                    return wetShore ? SurfaceKind.Mud : SurfaceKind.Rock;
                default:
                    return wetShore ? SurfaceKind.Mud : SurfaceKind.Dirt;
            }
        }

        public static Vector2 Axis(int index) => index switch
        {
            0 => Vector2.right,
            1 => Vector2.up,
            2 => Vector2.left,
            _ => Vector2.down,
        };

        public RaceBiome Biome(Vector2 point)
        {
            // У каждой региональной свалки свой биом, даже когда граница проходит через её окрестности.
            for (int i = 0; i < _RegionalYardPositions.Length; i++)
                if ((point - _RegionalYardPositions[i]).sqrMagnitude <= 33f * 33f)
                    return _RegionBiomes[i];
            if (InBenchmarkValley(point)) return RaceBiome.Forest;
            if (Natural) return NaturalBiome(point);
            Vector2 distorted = point + new Vector2(Noise(point, 0.0014f) - 0.5f, Noise(point, 0.0011f) - 0.5f) * 170f;
            if (Mathf.Abs(distorted.x) >= Mathf.Abs(distorted.y))
                return distorted.x >= 0f ? RaceBiome.Forest : RaceBiome.Mountains;
            return distorted.y >= 0f ? RaceBiome.Desert : RaceBiome.Snow;
        }

        public float Height(Vector2 point) => Height(point, gradeRoadBanks: false);

        internal float TerrainHeight(Vector2 point) => Height(point, gradeRoadBanks: RevisedCorridors);

        /// <summary>
        /// Рельеф без подсадки дорог/рельса/реки/озера — «натуральное» дно ущелья
        /// для поиска мест, где полотно перекрывает ложбину (будущая река + мост).
        /// </summary>
        float ReliefOnly(Vector2 point)
        {
            float radius = point.magnitude;
            Vector2 coastPoint = point - _CoastCenter;
            coastPoint = new Vector2(coastPoint.x / _CoastScale.x, coastPoint.y / _CoastScale.y);
            float angle = Mathf.Atan2(coastPoint.y, coastPoint.x);
            float coast = CoastRadius(angle);
            float land = 21f + 44f * Noise(point, 0.0017f) + 10f * Noise(point, 0.008f);
            if (_Version >= BiomesV6Version)
                land += BiomeRelief(point) * _ReliefScale;
            else
            {
                float west = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(180f, 1050f, Vector2.Dot(point, _MountainAxis)));
                float south = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(220f, 1100f, Vector2.Dot(point, _SnowAxis)));
                land += (west * (35f + 140f * Noise(point, 0.0012f)) + south * 47f) * _ReliefScale;
            }
            float coastBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(coast - 180f, coast + 190f, coastPoint.magnitude));
            float height = Mathf.Lerp(land, SeaLevel - 22f, coastBlend);
            if (HasBenchmarkValley) height = BlendBenchmarkValley(point, height);
            float yardDistance = MainYardDistance(point);
            if (yardDistance <= 69f) return MainYardHeight;
            height = Mathf.Lerp(MainYardHeight, height, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(69f, 160f, yardDistance)));
            if (Natural)
            {
                for (int i = 0; i < 4; i++)
                {
                    Vector2 yard = RegionalYard(i);
                    height = Mathf.Lerp(RoadElevation(yard.magnitude), height,
                        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(24f, 60f, Vector2.Distance(point, yard))));
                }
            }
            else if (radius < 710f)
            {
                float spoke = Mathf.Min(Mathf.Abs(point.x), Mathf.Abs(point.y));
                float road = Mathf.Min(Mathf.Abs(radius - RoadRadius), spoke);
                float desired = RoadElevation(radius);
                height = Mathf.Lerp(desired, height, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(12f, 42f, road)));
            }
            return height;
        }

        float Height(Vector2 point, bool gradeRoadBanks)
        {
            float height = ReliefOnly(point);
            float radius = point.magnitude;

            float roadDistanceForCut = float.PositiveInfinity;
            if (Natural)
            {
                float roadDistance = RoadDistance(point, out var nearest, out int roadIndex, out int segmentIndex);
                roadDistanceForCut = roadDistance;
                bool onRockPass = roadIndex >= 0 && OnRockPassRoad(roadIndex, segmentIndex);
                float corridor = roadIndex >= 0 && _RoadProfiles.ContainsKey(roadIndex) ? 22f : 72f;
                if (onRockPass) corridor = 12f;
                else if (RevisedCorridors && roadIndex >= 0) corridor = Mathf.Min(corridor, 25f);

                float desired = RoadHeightNear(nearest, roadIndex, segmentIndex) - (RevisedCorridors ? 0.03f : 0.48f);
                // Ущелье/срез: бок не круче MaxRoadSideSlope (30°), не обрыв ~60°.
                if (!onRockPass)
                {
                    float heightDiff = Mathf.Abs(height - desired);
                    if (heightDiff > 1.5f)
                        corridor = Mathf.Max(corridor, heightDiff / MaxRoadSideSlope + 16f);
                }
                if (roadDistance < corridor)
                {
                    float blend = Mathf.SmoothStep(0f, 1f,
                        Mathf.InverseLerp(corridor * 0.18f, corridor, roadDistance));
                    height = Mathf.Lerp(desired, height, blend);
                }
                // Ложбина под полотном (будущая река): не засыпать — мост перекрывает воду.
                if (_GorgeStreams.Count > 0 && roadDistance < RoadHalfWidth(roadIndex == 1) + 4f)
                    ApplyGorgeChannel(point, roadDistance, ref height);
            }
            else if (radius < 710f)
            {
                float spoke = Mathf.Min(Mathf.Abs(point.x), Mathf.Abs(point.y));
                float road = Mathf.Min(Mathf.Abs(radius - RoadRadius), spoke);
                float desired = RoadElevation(radius);
                height = Mathf.Lerp(desired, height, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(12f, 42f, road)));
                for (int i = 0; i < 4; i++)
                {
                    float distance = Vector2.Distance(point, RegionalYard(i));
                    height = Mathf.Lerp(RoadElevation(RegionalYardDistance), height,
                        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(22f, 52f, distance)));
                }
            }

            float railDistance = RevisedCorridors ? MainRailClearance(point) : RailClearance(point);
            if (!HasPerimeterRail) height = Mathf.Lerp(RoadElevation(RailRadius), height,
                Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(9f, 36f, railDistance)));

            float riverDist = RiverDistance(point);

            // Карьер/озеро/рельс — до русла.
            Vector2 quarry = point - Quarry;
            float quarryEdge = Mathf.Max(Mathf.Abs(quarry.x) / 42f, Mathf.Abs(quarry.y + 16f) / 115f);
            float approach = QuarryFloor + 28f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-24f, -96f, quarry.y));
            height = Mathf.Lerp(approach, height, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.64f, 1f, quarryEdge)));
            Vector2 delta = point - NearestLake(point, out float level);
            float lakeDist = delta.magnitude / LakeScale;
            if (_lakeReady && lakeDist < 112f)
            {
                float angle = Mathf.Atan2(delta.y, delta.x);
                float inlet = 9f * Mathf.Sin(3 * angle + _CoastPhase) + 5f * Mathf.Cos(5 * angle - _CoastPhase);
                float shore = Mathf.Max(lakeDist, lakeDist + inlet + 3f);
                float bank = level + Mathf.Lerp(-4f, 1.5f, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(34, 73, shore)));
                height = Mathf.Lerp(bank, height, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(76, _Version >= LakesVersion ? 84 : 112, lakeDist)));
            }
            else if (!RaisedLake && !HasBenchmarkValley)
                height = Mathf.Lerp(LakeLevel - 5f, height,
                    Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(60f, 100f, lakeDist)));

            if (RevisedCorridors && !HasPerimeterRail)
            {
                float clearance = RailClearance(point);
                float blend = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(14f, 29f, clearance));
                float railBed = RoadElevation(RailRadius) - 0.10f;
                if (InRiver(point)) railBed = Mathf.Min(height, railBed);
                height = Mathf.Lerp(height, railBed, blend);
            }

            if (!HasRiverNetwork)
            {
                Vector2 coastPt = point - _CoastCenter;
                coastPt = new Vector2(coastPt.x / _CoastScale.x, coastPt.y / _CoastScale.y);
                float coastR = CoastRadius(Mathf.Atan2(coastPt.y, coastPt.x));
                float coastBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(coastR - 180f, coastR + 190f, coastPt.magnitude));
                float riverBottom = Mathf.Lerp(RiverLevel - 4f, SeaLevel - 8f, coastBlend);
                float ford = FordBlend(point);
                if (ford > 0f) riverBottom = Mathf.Lerp(riverBottom, RiverLevel - FordDepth, ford);
                height = Mathf.Lerp(riverBottom, height,
                    Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(6f, 28f, riverDist)));
            }

            // Пол тоннеля…
            if (Natural && _RockPasses.Count > 0 &&
                IsInRockPassBore(point, out float boreH, out float boreLat, out float boreReach))
            {
                float carve = 0f;
                float hard = RevisedCorridors ? boreReach - 5f : Mathf.Max(4.5f, (boreReach - 2f) * 0.35f);
                carve = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(boreReach, hard, boreLat));
                height = Mathf.Lerp(height, boreH - 0.08f, carve);
            }

            if (gradeRoadBanks && roadDistanceForCut < 26f)
            {
                float floor = RoadSurfaceHeight(point, 0.16f) - 0.12f;
                float bank = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(16f, 26f, roadDistanceForCut));
                height = Mathf.Lerp(Mathf.Min(height, floor), height, bank);
            }

            // Канавка реки — САМЫЙ ПОСЛЕДНИЙ шаг: дно ниже воды, вода видна в русле.
            if (HasRiverNetwork && _Rivers.Count > 0)
            {
                float width = RiverNetworkHalfWidth;
                if (riverDist < 96f)
                {
                    float water = RiverSurfaceNear(point);
                    float bank = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(width - 6, width + 4, riverDist));
                    float channel = water + Mathf.Lerp(-1.6f, 1.6f, bank);
                    float blend = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(width + 5, 96, riverDist));
                    if (roadDistanceForCut < 26)
                        blend = Mathf.Max(blend, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(width, width + 9, riverDist)));
                    height = Mathf.Lerp(channel, height, blend);
                }
            }

            // Grade the terrain itself beneath the FBX, leaving the run-up and landing unpaved.
            for (int i = 0; i < _stunts.Count; i++)
            {
                var site = _stunts[i];
                Vector2 offset = point - site.at;
                if (offset.sqrMagnitude > 42 * 42) continue;
                float along = Vector2.Dot(offset, site.dir);
                float lateral = Mathf.Abs(Vector2.Dot(offset, Vector2.Perpendicular(site.dir)));
                float edge = Mathf.Max(lateral - 13, Mathf.Abs(along + 5.5f) - 14f);
                height = Mathf.Lerp(_rampBases[i], height, Mathf.SmoothStep(0, 1, Mathf.Clamp01(edge / 12)));
            }
            return HasPerimeterRail ? CutForPerimeterRail(point, height) : height;
        }

        float CoastRadius(float angle)
        {
            float coast = 1550f + 150f * Mathf.Sin(angle * 3f + _CoastPhase)
                + 100f * Mathf.Cos(angle * 5f - _CoastPhase);
            if (_Varied)
                coast += 175f * Mathf.Cos(angle * 2f + _CoastDetailPhase)
                    + _ShoreBays * Mathf.Sin(angle * 4f + _CoastPhase + _CoastDetailPhase);
            return coast;
        }

        public static float RoadElevation(float radius)
        {
            // Площадки, кольцо и переезды лежат на пологом профиле.
            return 22f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(66f, 205f, radius))
                + 12f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(435f, 620f, radius));
        }

        float Noise(Vector2 point, float scale) =>
            Mathf.PerlinNoise(_NoiseOrigin.x + point.x * scale, _NoiseOrigin.y + point.y * scale);
    }
}
