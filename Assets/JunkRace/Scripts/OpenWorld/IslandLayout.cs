using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    /// <summary>Чистые данные острова. Координаты отсчитываются от центральной свалки.</summary>
    public sealed partial class IslandLayout
    {
        public enum SurfaceKind { Dirt, Sand, Snow, Rock, Mud, Ice, ShallowWater, Ford }

        /// <summary>Текущая версия генератора (новые миры). Старые сида строятся по своей версии.</summary>
        public const int Version = 10;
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
        public Vector2 LakeCenter { get; }
        public Vector2 MainYard { get; private set; }
        public float MainYardHeight { get; private set; }
        internal Vector3 MainYardOrigin => new Vector3(MainYard.x, MainYardHeight, MainYard.y);
        internal float MainYardDistance(Vector2 point)
        {
            var local = point - MainYard;
            return Mathf.Max(Mathf.Abs(local.x), Mathf.Abs(local.y + 5f));
        }

        public static bool SupportsVersion(int version) => version >= LegacyVersion && version <= Version;

        public IslandLayout(int seed, int version = Version)
        {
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
                BuildNaturalLayout();
                if (version >= BalancedVersion)
                {
                    BalanceBiomes();
                    PlaceMainYard(seed);
                }
                if (version >= LocalRoadVersion) BuildLocalRoadNetwork(seed);
            }
            else
                for (int i = 0; i < _RegionalYardPositions.Length; i++)
                    _RegionalYardPositions[i] = Axis(i) * RegionalYardDistance;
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
        public List<(Vector2 at, Vector2 dir, string name)> StuntSites()
        {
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
            float surface;
            float radius = point.magnitude;
            if (!Natural && radius > 1700f) surface = SeaLevel;
            else if (Vector2.Distance(point, LakeCenter) < 100f) surface = LakeLevel;
            else if (Natural ? InRiver(point) : Mathf.Abs(point.y - RiverZ(point.x)) < 28f && Mathf.Abs(point.x) < 1500f) surface = RiverLevel;
            else if (Natural) surface = SeaLevel;
            else return 0f;
            float ground = Height(point);
            float depth = surface - ground;
            return depth > 0.05f ? depth : 0f;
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
            float riverDist = Mathf.Abs(point.y - RiverZ(point.x));
            float lakeDist = Vector2.Distance(point, LakeCenter);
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
            if (Natural) return NaturalBiome(point);
            Vector2 distorted = point + new Vector2(Noise(point, 0.0014f) - 0.5f, Noise(point, 0.0011f) - 0.5f) * 170f;
            if (Mathf.Abs(distorted.x) >= Mathf.Abs(distorted.y))
                return distorted.x >= 0f ? RaceBiome.Forest : RaceBiome.Mountains;
            return distorted.y >= 0f ? RaceBiome.Desert : RaceBiome.Snow;
        }

        public float Height(Vector2 point) => Height(point, gradeRoadBanks: false);

        internal float TerrainHeight(Vector2 point) => Height(point, gradeRoadBanks: RevisedCorridors);

        float Height(Vector2 point, bool gradeRoadBanks)
        {
            float radius = point.magnitude;
            Vector2 coastPoint = point - _CoastCenter;
            coastPoint = new Vector2(coastPoint.x / _CoastScale.x, coastPoint.y / _CoastScale.y);
            float angle = Mathf.Atan2(coastPoint.y, coastPoint.x);
            float coast = 1550f + 150f * Mathf.Sin(angle * 3f + _CoastPhase)
                + 100f * Mathf.Cos(angle * 5f - _CoastPhase);
            if (_Varied)
                coast += 175f * Mathf.Cos(angle * 2f + _CoastDetailPhase)
                    + _ShoreBays * Mathf.Sin(angle * 4f + _CoastPhase + _CoastDetailPhase);
            float land = 21f + 44f * Noise(point, 0.0017f) + 10f * Noise(point, 0.008f);
            if (_Version >= BiomesV6Version)
            {
                // Новые миры (v6+): рельеф по четырём биомам (IslandLayout.Biomes.cs).
                land += BiomeRelief(point) * _ReliefScale;
            }
            else
            {
                // Старая логика (≤ v5): оси гор/снега — не трогать для старых сидов.
                float west = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(180f, 1050f, Vector2.Dot(point, _MountainAxis)));
                float south = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(220f, 1100f, Vector2.Dot(point, _SnowAxis)));
                land += (west * (35f + 140f * Noise(point, 0.0012f)) + south * 47f) * _ReliefScale;
            }
            float coastBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(coast - 180f, coast + 190f, coastPoint.magnitude));
            float height = Mathf.Lerp(land, SeaLevel - 22f, coastBlend);

            float yardDistance = MainYardDistance(point);
            if (yardDistance <= 69f) return MainYardHeight;
            height = Mathf.Lerp(MainYardHeight, height, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(69f, 160f, yardDistance)));

            float roadDistanceForCut = float.PositiveInfinity;
            if (Natural)
            {
                for (int i = 0; i < 4; i++)
                {
                    Vector2 yard = RegionalYard(i);
                    height = Mathf.Lerp(RoadElevation(yard.magnitude), height,
                        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(24f, 60f, Vector2.Distance(point, yard))));
                }
                float roadDistance = RoadDistance(point, out var nearest, out int roadIndex, out int segmentIndex);
                roadDistanceForCut = roadDistance;
                // Обычные дороги — широкая подсадка полотна; серпантин —22 м;
                // проезд в скале — узкий коридор, скальные боки не выравниваем.
                float corridor = roadIndex >= 0 && _RoadProfiles.ContainsKey(roadIndex) ? 22f : 72f;
                if (roadIndex >= 0 && OnRockPassRoad(roadIndex, segmentIndex))
                    corridor = 12f;
                if (RevisedCorridors && roadIndex >= 0) corridor = Mathf.Min(corridor, 25f);
                if (roadDistance < corridor)
                {
                    float desired = RoadHeightNear(nearest, roadIndex, segmentIndex) - (RevisedCorridors ? 0.03f : 0.48f);
                    float blend = Mathf.SmoothStep(0f, 1f,
                        Mathf.InverseLerp(corridor * 0.18f, corridor, roadDistance));
                    height = Mathf.Lerp(desired, height, blend);
                }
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
            height = Mathf.Lerp(RoadElevation(RailRadius), height,
                Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(9f, 36f, railDistance)));

            float riverDist = Mathf.Abs(point.y - RiverZ(point.x));
            float riverBottom = Mathf.Lerp(RiverLevel - 4f, SeaLevel - 8f, coastBlend);
            // Брод: дно поднято почти до поверхности воды — проезжаемо.
            float ford = FordBlend(point);
            if (ford > 0f) riverBottom = Mathf.Lerp(riverBottom, RiverLevel - FordDepth, ford);
            height = Mathf.Lerp(riverBottom, height,
                Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(6f, 28f, riverDist)));
            Vector2 quarry = point - Quarry;
            float quarryEdge = Mathf.Max(Mathf.Abs(quarry.x) / 42f, Mathf.Abs(quarry.y + 16f) / 115f);
            float approach = QuarryFloor + 28f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-24f, -96f, quarry.y));
            height = Mathf.Lerp(approach, height, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.64f, 1f, quarryEdge)));
            float lakeDist = Vector2.Distance(point, LakeCenter);
            height = Mathf.Lerp(LakeLevel - 5f, height,
                Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(60f, 100f, lakeDist)));

            if (RevisedCorridors)
            {
                // The 7.8 m Terrain grid can interpolate across its 11 m cell diagonal.
                // Include that diagonal plus the train's lateral envelope in the flat corridor.
                float clearance = RailClearance(point);
                float blend = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(14f, 29f, clearance));
                float railBed = RoadElevation(RailRadius) - 0.10f;
                if (InRiver(point)) railBed = Mathf.Min(height, railBed);
                height = Mathf.Lerp(height, railBed, blend);
            }

            // Пол тоннеля — ПОСЛЕ реки/карьера/озера/рельса: иначе рельеф снова закрывает проход.
            if (Natural && _RockPasses.Count > 0 &&
                IsInRockPassBore(point, out float boreH, out float boreLat, out float boreReach))
            {
                float carve = 0f;
                // Внутри ~полотна+обочина — жёстко отметка дороги; дальше плавно к скале.
                // Даже на грубой сетке heightmap проём остаётся открытым.
                float hard = RevisedCorridors ? boreReach - 5f : Mathf.Max(4.5f, (boreReach - 2f) * 0.35f);
                carve = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(boreReach, hard, boreLat));
                height = Mathf.Lerp(height, boreH - 0.08f, carve);
            }

            if (gradeRoadBanks && roadDistanceForCut < 26f)
            {
                // Four metres of pavement plus the diagonal of a 7.8 m heightmap cell.
                // Keep high corners out of the pavement even when Terrain interpolates the grid.
                float floor = RoadSurfaceHeight(point, 0.16f) - 0.12f;
                float bank = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(16f, 26f, roadDistanceForCut));
                height = Mathf.Lerp(Mathf.Min(height, floor), height, bank);
            }
            return height;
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
