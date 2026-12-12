using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    /// <summary>
    /// v7: скальные проезды — выбор точек ДО построения скалы и дороги.
    /// 1) Нижний проезд: короткий тоннель через отрог на долинной дороге, два портала, виден выход.
    /// 2) Верхняя развилка: ветка в тоннель сквозь массив, выход на другой стороне, возврат в сеть.
    /// 3) Горный мост: только если у выхода есть нормальные подъезды с обеих сторон.
    /// Основной серпантин не трогаем; при сбое тоннеля развилка просто не добавляется.
    /// </summary>
    public sealed partial class IslandLayout
    {
        public struct RockPass
        {
            public Vector2 Enter;
            public Vector2 Exit;
            public Vector2[] Path;
            public float[] Heights;
            public float HalfWidth;
            /// <summary>Сегменты дороги (roadIndex → first/last), которые нужно узко процарапать в Height.</summary>
            public int RoadIndex;
            public int First;
            public int Last;
            public bool UpperFork;
        }

        public struct MountainBridge
        {
            public Vector2 A;
            public Vector2 B;
            public float HeightA;
            public float HeightB;
            public Vector2[] Path;
            public float[] Heights;
            public float HalfWidth;
        }

        readonly List<RockPass> _RockPasses = new();
        readonly List<MountainBridge> _MountainBridges = new();
        public IReadOnlyList<RockPass> RockPasses => _RockPasses;
        public IReadOnlyList<MountainBridge> MountainBridges => _MountainBridges;

        void BuildRockPasses()
        {
            if (_Version < RockPassVersion) return;
            BuildLowerRockPass();
            BuildUpperTunnelFork();
        }

        /// <summary>
        /// Точка в коридоре проезда. lateral — расстояние до оси; reach — радиус полной процарапки.
        /// Осевое продление: чуть за порталами вход/выход не «зарастает» рельефом.
        /// </summary>
        public bool IsInRockPassBore(Vector2 point, out float roadHeight, out float lateral, out float reach)
        {
            roadHeight = 0f;
            lateral = 0f;
            reach = 0f;
            foreach (var pass in _RockPasses)
            {
                if (pass.Path == null || pass.Path.Length < 2) continue;
                float best = float.PositiveInfinity;
                int bestI = 0;
                bool beyondStart = false, beyondEnd = false;
                for (int i = 1; i < pass.Path.Length; i++)
                {
                    Vector2 a = pass.Path[i - 1], b = pass.Path[i];
                    Vector2 delta = b - a;
                    float len2 = delta.sqrMagnitude;
                    float t = len2 > 1e-6f
                        ? Mathf.Clamp01(Vector2.Dot(point - a, delta) / len2)
                        : 0f;
                    Vector2 sample = a + delta * t;
                    float d = (point - sample).sqrMagnitude;
                    if (d < best)
                    {
                        best = d;
                        bestI = i;
                        beyondStart = false;
                        beyondEnd = false;
                    }
                }
                // Продление за порталы (апрон): проецируем на концы пути.
                Vector2 p0 = pass.Path[0];
                Vector2 p1 = pass.Path[^1];
                Vector2 d0 = point - p0;
                Vector2 axis0 = (p1 - p0).sqrMagnitude > 1e-6f ? (p1 - p0).normalized : Vector2.right;
                float along0 = Vector2.Dot(d0, axis0);
                if (along0 < 0f)
                {
                    float dEnd = RevisedCorridors ? d0.sqrMagnitude : d0.magnitude;
                    if (dEnd < best)
                    {
                        best = dEnd;
                        bestI = 1;
                        beyondStart = true;
                        beyondEnd = false;
                    }
                }
                else
                {
                    Vector2 d1 = point - p1;
                    float along1 = Vector2.Dot(d1, axis0);
                    if (along1 > 0f)
                    {
                    float dEnd = RevisedCorridors ? d1.sqrMagnitude : d1.magnitude;
                        if (dEnd < best)
                        {
                            best = dEnd;
                            bestI = pass.Path.Length - 1;
                            beyondStart = false;
                            beyondEnd = true;
                        }
                    }
                }

                lateral = Mathf.Sqrt(best);
                // Полное срезание полотна + обочина; дальше — плавно к скале.
                reach = pass.HalfWidth + (RevisedCorridors ? 18f : 9f);
                float carve = pass.HalfWidth + (RevisedCorridors ? 13f : 2.2f);
                if (lateral > reach) continue;

                float h0, h1;
                Vector2 a2, b2;
                if (beyondStart)
                {
                    h0 = h1 = PassHeight(pass, 0);
                    a2 = b2 = p0;
                }
                else if (beyondEnd)
                {
                    h0 = h1 = PassHeight(pass, pass.Path.Length - 1);
                    a2 = b2 = p1;
                }
                else
                {
                    h0 = PassHeight(pass, bestI - 1);
                    h1 = PassHeight(pass, bestI);
                    a2 = pass.Path[bestI - 1];
                    b2 = pass.Path[bestI];
                }
                float seg = Vector2.Distance(a2, b2);
                float t2 = seg > 1e-4f ? Mathf.Clamp01((RevisedCorridors ? Vector2.Dot(point - a2, (b2 - a2) / seg) : Vector2.Distance(point, a2)) / seg) : 0f;
                float axisH = Mathf.Lerp(h0, h1, t2);
                // У оси — жёстко отметка полотна; к краю коридора — к рельефу.
                roadHeight = Mathf.Lerp(axisH, RoadHeight(point),
                    Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(carve, reach, lateral)));
                return true;
            }
            return false;
        }

        public bool IsInRockPassBore(Vector2 point, out float roadHeight) =>
            IsInRockPassBore(point, out roadHeight, out _, out _);

        static float PassHeight(in RockPass pass, int index)
        {
            if (pass.Heights != null && index >= 0 && index < pass.Heights.Length)
                return pass.Heights[index];
            return pass.Path != null && index >= 0 && index < pass.Path.Length
                ? RoadElevation(pass.Path[index].magnitude)
                : 0f;
        }

        bool OnRockPassRoad(int roadIndex, int segmentIndex)
        {
            foreach (var pass in _RockPasses)
                if (pass.RoadIndex == roadIndex && segmentIndex >= pass.First && segmentIndex < pass.Last)
                    return true;
            return false;
        }

        /// <summary>Нижний проезд: короткое окно на долинной дороге со скальными бортами.</summary>
        void BuildLowerRockPass()
        {
            // Кандидаты: основная петля и нижняя дорога у реки (не серпантин).
            var candidates = new List<int>();
            for (int r = 0; r < _Roads.Count; r++)
            {
                if (_RoadProfiles.ContainsKey(r)) continue;
                if (_Roads[r].Length < 40) continue;
                // Петля (index 1) и «длинные» долинные ветки.
                if (r == 1 || PathLength(_Roads[r]) > 500f) candidates.Add(r);
            }

            RockPass best = default;
            bool found = false;
            float bestScore = float.NegativeInfinity;

            foreach (int r in candidates)
            {
                var road = _Roads[r];
                for (int first = 6; first < road.Length - 16; first++)
                {
                    // Окно28–68 м: короткий проезд, выход виден.
                    int last = first + 1;
                    float length = 0f;
                    float minLength = RevisedCorridors ? 90f : 28f;
                    float maxLength = RevisedCorridors ? 130f : 68f;
                    while (last < road.Length - 2 && length < maxLength)
                    {
                        length += Vector2.Distance(road[last - 1], road[last]);
                        if (length >= minLength && length <= maxLength) break;
                        last++;
                    }
                    if (length < minLength || length > maxLength) continue;

                    Vector2 enter = road[first], exit = road[last];
                    Vector2 axis = exit - enter;
                    if (axis.magnitude < 24f) continue;
                    Vector2 side = new Vector2(axis.y, -axis.x).normalized;

                    float surface = RoadSurfaceHeight(enter, 0.16f);
                    float rockL = 0f, rockR = 0f;
                    bool valid = true;
                    int samples = 0;
                    for (int i = first; i <= last && valid; i++)
                    {
                        Vector2 p = road[i];
                        float surf = RoadSurfaceHeight(p, 0.16f);
                        // Скальный отрог: бока заметно выше полотна.
                        float hl = Height(p + side * 24f);
                        float hr = Height(p - side * 24f);
                        rockL += hl - surf;
                        rockR += hr - surf;
                        samples++;
                        if (WaterDepth(p) > 0.3f && !IsFord(p)) valid = false;
                        if (RailClearance(p) < 40f) valid = false;
                        if (MainYard != Vector2.zero && MainYardDistance(p) < 140f) valid = false;
                        for (int y = 0; y < 4; y++)
                            if (Vector2.Distance(p, RegionalYard(y)) < 120f) valid = false;
                        if ((p - Quarry).sqrMagnitude < 130f * 130f) valid = false;
                        if (Vector2.Distance(p, LakeCenter) < 150f) valid = false;
                    }
                    if (!valid || samples < 3) continue;
                    rockL /= samples;
                    rockR /= samples;
                    // Оба бока — скала; выход «пробивается».
                    if (rockL < 11f || rockR < 11f) continue;
                    // Не слишком высокая стена (иначе проезд не читается как короткий).
                    if (Mathf.Max(rockL, rockR) > 55f && length < 40f) continue;

                    // Не пересекать уже выбранные проезды.
                    bool clash = false;
                    foreach (var other in _RockPasses)
                        if (Vector2.Distance(other.Enter, enter) < 50f || Vector2.Distance(other.Exit, exit) < 50f)
                            clash = true;
                    if (clash) continue;

                    int n = last - first + 1;
                    var path = new Vector2[n];
                    var heights = new float[n];
                    for (int i = 0; i < n; i++)
                    {
                        path[i] = road[first + i];
                        heights[i] = RoadSurfaceHeight(path[i], 0.16f);
                    }

                    // Короткий + высокие бока + по центру долины (не на краю карты).
                    float score = Mathf.Min(rockL, rockR) * 2f - length * 0.08f
                        + (r == 1 ? 4f : 0f);
                    if (score <= bestScore) continue;
                    bestScore = score;
                    best = new RockPass
                    {
                        Enter = enter,
                        Exit = exit,
                        Path = path,
                        Heights = heights,
                        HalfWidth = RoadHalfWidth(r == 1),
                        RoadIndex = r,
                        First = first,
                        Last = last,
                        UpperFork = false,
                    };
                    found = true;
                }
            }

            if (found) _RockPasses.Add(best);
        }

        /// <summary>
        /// Верхняя развилка на серпантине: сначала fork + оба портала + точка возврата в сеть,
        /// затем дорога-ветка и скала. Без валидного тоннеля — ничего не добавляем.
        /// </summary>
        void BuildUpperTunnelFork()
        {
            int swIndex = -1;
            for (int r = 0; r < _Roads.Count; r++)
                if (_RoadProfiles.ContainsKey(r)) { swIndex = r; break; }
            if (swIndex < 0) return;

            var sw = _Roads[swIndex];
            var profile = _RoadProfiles[swIndex];
            if (sw.Length < 24 || profile.Length != sw.Length) return;

            // Развилка ~45% подъёма: выше — вдоль скалы, ветка — в тоннель.
            int forkI = Mathf.Clamp(sw.Length * 45 / 100, 8, sw.Length - 10);
            Vector2 fork = sw[forkI];
            float forkH = profile[forkI];

            var core = new Vector2(-790f, 155f);
            Vector2 through = core - fork;
            if (through.sqrMagnitude < 1f) return;
            float distCore = through.magnitude;
            through /= distCore;

            // Портал входа — чуть вглубь массива от развилки; выход — на другой стороне ядра.
            float boreLen = Mathf.Clamp(distCore * 1.55f, 130f, 320f);
            Vector2 enterPortal = fork + through * 18f;
            Vector2 exitPortal = fork + through * boreLen;

            if (!IsTunnelPortalOk(enterPortal, forkH) || !IsTunnelPortalOk(exitPortal, forkH + 18f))
                return;
            // Между порталами — скала (не вода/рельса/свалка).
            if (!IsBoreThroughRock(enterPortal, exitPortal)) return;

            // Точка возврата в сеть: ближайший сэмпл чужой дороги, чтобы не тупик.
            if (!TryFindNetworkJoin(exitPortal, forkH, swIndex, out Vector2 join, out int joinRoad, out int joinSeg))
                return;

            // Сначала решаем: мост через овраг ИЛИ дорога по склону к join.
            Vector2 forward = (join - exitPortal).normalized;
            if (forward.sqrMagnitude < 0.1f) forward = through;
            bool useBridge = TryFindMountainBridge(exitPortal, forkH, forward, join,
                out Vector2 bridgeA, out Vector2 bridgeB, out float bridgeHa, out float bridgeHb);

            // Трасса ветки: развилка → вход → выход → (мост | склон) → join.
            var branchKnots = new List<Vector2> { fork, enterPortal, exitPortal };
            if (useBridge)
            {
                branchKnots.Add(bridgeA);
                branchKnots.Add(bridgeB);
            }
            else
            {
                Vector2 toJoin = join - exitPortal;
                float joinDist = toJoin.magnitude;
                if (joinDist > 40f)
                {
                    Vector2 jdir = toJoin / joinDist;
                    int mids = Mathf.Clamp(Mathf.CeilToInt(joinDist / 70f), 1, 4);
                    for (int m = 1; m < mids; m++)
                    {
                        float t = m / (float)mids;
                        Vector2 side = new Vector2(-jdir.y, jdir.x);
                        float bow = Mathf.Sin(t * Mathf.PI) * Mathf.Min(40f, joinDist * 0.12f);
                        Vector2 p = exitPortal + toJoin * t + side * bow;
                        if (IsTunnelPortalOk(p, forkH)) branchKnots.Add(p);
                    }
                }
            }
            branchKnots.Add(join);

            var branchXZ = SampleCatmullXZ(branchKnots.ToArray(), 5f);
            if (branchXZ == null || branchXZ.Length < 10) return;
            if (!IsSwitchbackPathClear(branchXZ)) return;

            // Высоты: от развилки до join, уклон ≤7%, без ступеньки на входе/выходе тоннеля и моста.
            float endH = RoadHeightNear(join, joinRoad, joinSeg);
            float branchLen = PathLength(branchXZ);
            const float maxGrade = 0.07f;
            if (Mathf.Abs(endH - forkH) > maxGrade * 0.95f * branchLen)
                endH = forkH + Mathf.Sign(endH - forkH) * maxGrade * 0.9f * branchLen;

            // На мосту высоты краёв фиксируем к профилю подходов (без ступеньки).
            var branchProfile = BuildRoadProfile(branchXZ, forkH, endH, maxGrade);
            if (branchProfile == null) return;
            if (useBridge)
            {
                int ia = IndexNearest(branchXZ, bridgeA);
                int ib = IndexNearest(branchXZ, bridgeB);
                // Сначала подтягиваем профиль к высотам подъездов, затем сглаживаем перелом.
                if (ia > 0 && ia < branchProfile.Length) branchProfile[ia] = bridgeHa;
                if (ib > 0 && ib < branchProfile.Length) branchProfile[ib] = bridgeHb;
                for (int i = Mathf.Max(1, ia); i < Mathf.Min(branchProfile.Length - 1, ib); i++)
                {
                    float t = ib > ia ? (i - ia) / (float)(ib - ia) : 0.5f;
                    branchProfile[i] = Mathf.Lerp(bridgeHa, bridgeHb, t);
                }
            }

            int enterI = IndexNearest(branchXZ, enterPortal);
            int exitI = IndexNearest(branchXZ, exitPortal);
            if (enterI < 1 || exitI <= enterI + 2) return;

            _Roads.Add(branchXZ);
            int branchIndex = _Roads.Count - 1;
            _RoadProfiles[branchIndex] = branchProfile;

            var passPath = new Vector2[exitI - enterI + 1];
            var passHeights = new float[passPath.Length];
            for (int i = 0; i < passPath.Length; i++)
            {
                passPath[i] = branchXZ[enterI + i];
                passHeights[i] = branchProfile[enterI + i];
            }
            _RockPasses.Add(new RockPass
            {
                Enter = passPath[0],
                Exit = passPath[^1],
                Path = passPath,
                Heights = passHeights,
                HalfWidth = RoadHalfWidth(false),
                RoadIndex = branchIndex,
                First = enterI,
                Last = exitI,
                UpperFork = true,
            });

            if (useBridge)
            {
                // Полотно моста — уже лента ветки (MakeStrip). Здесь только опоры/перила.
                int ba = IndexNearest(branchXZ, bridgeA);
                int bb = IndexNearest(branchXZ, bridgeB);
                if (bb <= ba) { ba = 0; bb = branchXZ.Length - 1; }
                var bPath = new Vector2[bb - ba + 1];
                var bH = new float[bPath.Length];
                for (int i = 0; i < bPath.Length; i++)
                {
                    bPath[i] = branchXZ[ba + i];
                    bH[i] = branchProfile[ba + i];
                }
                _MountainBridges.Add(new MountainBridge
                {
                    A = bPath[0],
                    B = bPath[^1],
                    HeightA = bH[0],
                    HeightB = bH[^1],
                    Path = bPath,
                    Heights = bH,
                    HalfWidth = RoadHalfWidth(false),
                });
            }
        }

        static int IndexNearest(Vector2[] path, Vector2 point)
        {
            int best = 0;
            float bestD = float.PositiveInfinity;
            for (int i = 0; i < path.Length; i++)
            {
                float d = (path[i] - point).sqrMagnitude;
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        bool IsTunnelPortalOk(Vector2 p, float expectHeight)
        {
            if (Mathf.Abs(p.x) > 1750f || Mathf.Abs(p.y) > 1750f) return false;
            if (WaterDepth(p) > 0.25f && !IsFord(p)) return false;
            if (InRiver(p) && !IsFord(p)) return false;
            if (RailClearance(p) < 36f) return false;
            if (MainYard != Vector2.zero && MainYardDistance(p) < 130f) return false;
            for (int i = 0; i < 4; i++)
                if (Vector2.Distance(p, RegionalYard(i)) < 130f) return false;
            if ((p - Quarry).sqrMagnitude < 140f * 140f) return false;
            if (Vector2.Distance(p, LakeCenter) < 160f) return false;
            // Портал — в скале/склоне, не на ровной болотистой низине.
            float natural = Height(p);
            return natural > SeaLevel + 10f && natural > RoadElevation(p.magnitude) + 4f;
        }

        bool IsBoreThroughRock(Vector2 enter, Vector2 exit)
        {
            int rock = 0, bad = 0;
            int n = Mathf.Max(6, Mathf.CeilToInt(Vector2.Distance(enter, exit) / 12f));
            for (int i = 0; i <= n; i++)
            {
                Vector2 p = Vector2.Lerp(enter, exit, i / (float)n);
                if (WaterDepth(p) > 0.4f && !IsFord(p)) { bad++; continue; }
                if (RailClearance(p) < 28f) bad++;
                Vector2 axis = exit - enter;
                Vector2 side = axis.sqrMagnitude > 1f
                    ? new Vector2(axis.y, -axis.x).normalized : Vector2.right;
                float surf = RoadHeight(p);
                float wall = Mathf.Max(Height(p + side * 20f), Height(p - side * 20f)) - surf;
                if (wall > 8f) rock++;
            }
            return bad <= 1 && rock >= n / 2;
        }

        bool TryFindNetworkJoin(Vector2 exit, float exitH, int excludeRoad, out Vector2 join, out int joinRoad, out int joinSeg)
        {
            join = default;
            joinRoad = -1;
            joinSeg = -1;
            float best = float.PositiveInfinity;
            for (int r = 0; r < _Roads.Count; r++)
            {
                if (r == excludeRoad) continue;
                var road = _Roads[r];
                for (int i = 0; i < road.Length; i += 2)
                {
                    float d = Vector2.Distance(road[i], exit);
                    if (d > 320f || d >= best) continue;
                    float h = _RoadProfiles.TryGetValue(r, out var prof) && i < prof.Length
                        ? prof[i] : RoadHeight(road[i]);
                    if (Mathf.Abs(h - exitH) > 55f) continue;
                    if (WaterDepth(road[i]) > 0.3f && !IsFord(road[i])) continue;
                    best = d;
                    join = road[i];
                    joinRoad = r;
                    joinSeg = Mathf.Max(0, i - 1);
                }
            }
            return joinRoad >= 0;
        }

        /// <summary>
        /// Полка через овраг: мост только при провале рельефа и нормальных подъездах с обеих сторон.
        /// Иначе false — ветка идёт по склону.
        /// </summary>
        bool TryFindMountainBridge(Vector2 exit, float exitH, Vector2 forward, Vector2 join,
            out Vector2 bridgeA, out Vector2 bridgeB, out float heightA, out float heightB)
        {
            bridgeA = default;
            bridgeB = default;
            heightA = exitH;
            heightB = exitH;
            Vector2 side = new Vector2(-forward.y, forward.x);

            for (int span = 30; span <= 72; span += 8)
            {
                Vector2 a = exit + forward * (span * 0.3f);
                float bestDrop = 0f;
                Vector2 bestB = default;
                for (int k = -4; k <= 4; k++)
                {
                    if (k == 0) continue;
                    Vector2 cand = exit + forward * span + side * (k * 10f);
                    // Не уводим мост вдаль от продолжения к join.
                    if (Vector2.Distance(cand, join) > Vector2.Distance(exit, join) + 40f) continue;
                    if (WaterDepth(cand) > 0.5f && !IsFord(cand)) continue;
                    if (RailClearance(cand) < 30f) continue;
                    float shelf = Height(cand);
                    if (shelf < exitH - 22f || shelf > exitH + 18f) continue;
                    Vector2 mid = (exit + cand) * 0.5f;
                    float midDrop = exitH - Height(mid);
                    if (midDrop < 7f || midDrop <= bestDrop) continue;
                    bestDrop = midDrop;
                    bestB = cand;
                }
                if (bestDrop < 7f || bestB == default) continue;
                if (!BridgeApproachOk(a) || !BridgeApproachOk(bestB)) continue;

                float ha = RoadHeight(a);
                float hb = RoadHeight(bestB);
                float run = Vector2.Distance(a, bestB);
                if (run < 22f) continue;
                // Без ступеньки: пологий перелом между подъездами.
                if (Mathf.Abs(hb - ha) / run > 0.05f) continue;

                bridgeA = a;
                bridgeB = bestB;
                heightA = ha;
                heightB = hb;
                return true;
            }
            return false;
        }

        /// <summary>Подъезд моста: не в воде, окрестность ±12 м без открытой воды.</summary>
        bool BridgeApproachOk(Vector2 p)
        {
            if (WaterDepth(p) > 0.35f && !IsFord(p)) return false;
            for (int k = 0; k < 4; k++)
            {
                float ang = k * Mathf.PI * 0.5f;
                var n = p + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 12f;
                if (WaterDepth(n) > 0.35f && !IsFord(n)) return false;
            }
            return true;
        }
    }
}
