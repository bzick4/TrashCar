using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace JunkRace
{
    /// <summary>
    /// Каждый заезд кучи и лежащие детали раскладываются по свалке заново — по сиду трассы,
    /// так что у хоста и клиентов одинаково. Кучи не ставим на коридор старта (решётка), на место
    /// появления игроков и друг на друга; корпуса — тоже не на старт.
    /// Координаты — от арки старта (выезд из свалки), свалка позади неё: x ±21, z от -40 до 0.
    /// </summary>
    public static class YardShuffle
    {
        /// <summary>Размер свалки: полуширина и глубина (м). Единый источник — по нему строят сцену и трассу.</summary>
        public const float YardHalf = 29.5f, YardDepth = 56f;   // было 21 × 40, увеличено на 40%
        const float PileRadius = 4.5f;        // модель кучи ~7.6 м + запас
        const float PileGap = 12f;            // между центрами куч (было 9.5 — объекты сидели друг на друге)
        const float CorridorHalf = 7.5f;      // решётка ±3.5 м + полкорпуса + запас
        const float CorridorDepth = 26f;      // от арки назад: два ряда решётки и разгон
        const float PileReach = 5.3f;         // как у кучи (PileWidth / 2 + 1.5)

        // Место появления игроков (x от 0 до 7.5 при z = -32) и руль с креслом у старта.
        static readonly Rect Spawn = new Rect(-4f, -37f, 15f, 11f);

        /// <summary>
        /// Раскладка свалки на заезд: лишние для этого числа игроков детали выключаем, кучи ставим по-новому,
        /// детали — в кучи или рядом с ними. Всё по сиду — у хоста и клиентов одинаково.
        /// </summary>
        public static void Apply(int seed, Vector3 gate, int players)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (GameSession.IsDevRoom) { DevLayout(seed, gate); return; }
#endif
            // 1. Сколько деталей: сцена собрана на четверых, лишнее выключаем.
            foreach (var ps in Object.FindObjectsByType<PlayerScaled>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                ps.gameObject.SetActive(ps.MinPlayers <= players);

            var piles = Sorted(Object.FindObjectsByType<JunkPile>(FindObjectsSortMode.None));
            // Неактивные тоже — чтобы номера (и случайность каждой детали) не зависели от числа игроков.
            var parts = Sorted(Object.FindObjectsByType<Part>(FindObjectsInactive.Include, FindObjectsSortMode.None));

            // 2. Кучи.
            var rng = new System.Random(seed ^ 0x51ED);
            var placed = new List<Vector2>();
            foreach (var pile in piles)
            {
                Vector2 p = PickPileSpot(rng, placed);
                placed.Add(p);
                var t = pile.transform;
                t.position = new Vector3(gate.x + p.x, t.position.y, gate.z + p.y);
                pile.ClearStash();
            }

            // 2б. Декорации: мелкие внутри (мимо куч, старта и спавна), крупные — за забором.
            obstacles.Clear();
            foreach (var p in placed) obstacles.Add((p, PileRadius));
            var props = Sorted(Object.FindObjectsByType<YardProp>(FindObjectsSortMode.None));
            var propRng = new System.Random(seed ^ 0x9A0F);
            foreach (var prop in props)
            {
                float r = Mathf.Max(0.3f, prop.Radius);
                Vector2 spot = prop.Big ? PickOutside(propRng, r) : PickInside(propRng, r);
                obstacles.Add((spot, r));
                var t = prop.transform;
                t.SetPositionAndRotation(new Vector3(gate.x + spot.x, t.position.y, gate.z + spot.y),
                                         Quaternion.Euler(0f, (float)propRng.NextDouble() * 360f, 0f));
            }

            // 3. Корпуса: на виду — по одному на игрока (но не меньше двух), остальные спрятаны в кучах.
            // Рамы (ChassisFrame) — не корпуса: всегда на виду, не прячем.
            var hulls = new List<Part>();
            foreach (var part in parts)
                if (part.gameObject.activeInHierarchy && !(part is ChassisFrame)
                    && part.GetComponent<Vehicle>() != null && IsLoose(part)) hulls.Add(part);
            var hullRng = new System.Random(seed ^ 0x4011);
            for (int i = hulls.Count - 1; i > 0; i--)
            {
                int j = hullRng.Next(i + 1);
                (hulls[i], hulls[j]) = (hulls[j], hulls[i]);
            }
            var shownHulls = new HashSet<Part>();
            for (int i = 0; i < hulls.Count && i < Mathf.Max(2, players); i++) shownHulls.Add(hulls[i]);

            // 4. Детали. У каждой свой генератор (сид + номер): если у клиента какую-то пропустим, остальные не собьются.
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                if (!part.gameObject.activeInHierarchy || !IsLoose(part)) continue;
                Vector2 local = new Vector2(part.transform.position.x - gate.x, part.transform.position.z - gate.z);
                if (Spawn.Contains(local)) continue;   // руль и кресло у старта — для быстрой сборки

                var r = new System.Random(seed * 31 + i * 7919);
                bool isFrame = part is ChassisFrame;
                bool hull = !isFrame && part.GetComponent<Vehicle>() != null;
                // Раму не прячем — она нужна для сборки; расставляем как корпус, чтобы была на виду.
                bool hide = !isFrame && piles.Count > 0 && (hull ? !shownHulls.Contains(part) : r.NextDouble() < 0.5);
                if (hide)
                {
                    piles[r.Next(piles.Count)].Stash(part);
                    continue;
                }
                Vector2 spot = (hull || isFrame) ? PickHullSpot(r, placed) : PickNearPile(r, placed);
                var pos = new Vector3(gate.x + spot.x, part.transform.position.y + 0.3f, gate.z + spot.y);
                var rot = Quaternion.Euler(0f, (float)r.NextDouble() * 360f, 0f);
                part.transform.SetPositionAndRotation(pos, rot);
                if (part.TryGetComponent(out Rigidbody rb))
                {
                    rb.position = pos;
                    rb.rotation = rot;
                    if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                }
            }
            Physics.SyncTransforms();
        }

        // ============================ Тест-комната ============================
        // Только в редакторе и Development Build — в обычную сборку игры этот код не попадает.
#if UNITY_EDITOR || DEVELOPMENT_BUILD

        const int DevCopies = 4;   // мелких деталей каждого вида: хватит, чтобы собрать машину

        /// <summary>
        /// Тест-комната: кучи и декорации — за забор, корпуса (по одному каждого вида) — двумя колоннами слева
        /// от коридора старта, остальное — по видам столбиками справа и сзади, до DevCopies штук каждого.
        /// </summary>
        static void DevLayout(int seed, Vector3 gate)
        {
            foreach (var ps in Object.FindObjectsByType<PlayerScaled>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                ps.gameObject.SetActive(true);

            obstacles.Clear();
            var rng = new System.Random(seed ^ 0x51ED);
            foreach (var pile in Sorted(Object.FindObjectsByType<JunkPile>(FindObjectsSortMode.None)))
            {
                Vector2 p = PickOutside(rng, PileRadius);
                obstacles.Add((p, PileRadius));
                pile.transform.position = new Vector3(gate.x + p.x, pile.transform.position.y, gate.z + p.y);
                pile.ClearStash();
            }
            foreach (var prop in Sorted(Object.FindObjectsByType<YardProp>(FindObjectsSortMode.None)))
            {
                float r = Mathf.Max(0.3f, prop.Radius);
                Vector2 p = PickOutside(rng, r);
                obstacles.Add((p, r));
                prop.transform.position = new Vector3(gate.x + p.x, prop.transform.position.y, gate.z + p.y);
            }

            BuildDevCar(gate, new Vector2(-4f, -19f), "Доска для сёрфинга", "Велосипедное колесо");
            BuildDevCar(gate, new Vector2(4f, -19f), "Строительный ковш", "Колесо квадроцикла");

            // Виды деталей по порядку категорий, внутри — по имени.
            var kinds = new SortedDictionary<string, List<Part>>(System.StringComparer.Ordinal);
            foreach (var part in Sorted(Object.FindObjectsByType<Part>(FindObjectsSortMode.None)))
            {
                if (!IsLoose(part)) continue;
                string key = (part is ChassisFrame ? -1 : part.GetComponent<Vehicle>() != null ? 0 : 1 + (int)part.Category) + "|" + part.DisplayName;
                if (!kinds.TryGetValue(key, out var list)) kinds[key] = list = new List<Part>();
                list.Add(part);
            }

            // Корпуса: колонны x = -17 и -10.5, шаг 5 м вдоль z.
            int hullSlot = 0;
            // Рамы — две колонки у входа (x = 8.5 и 11), по три вдоль z. Мелочь — правее (x ≥ 13.5).
            int frameSlot = 0;
            // Мелочь: столбики шагом 2.2 м по x, внутри — 1.6 м по z. Справа от коридора, потом сзади (за местом появления).
            int cellsPerKind = DevCopies;
            var columns = new List<List<Vector2>>();
            for (float x = 13.5f; x <= 20f; x += 2.2f)
            {
                var col = new List<Vector2>();
                for (float z = -2f; z >= -21f; z -= 1.6f) col.Add(new Vector2(x, z));
                columns.Add(col);
            }
            for (float x = -20f; x <= -5.5f; x += 2.2f)
            {
                var col = new List<Vector2>();
                for (float z = -24f; z >= -39f; z -= 1.6f) col.Add(new Vector2(x, z));
                columns.Add(col);
            }
            int colIndex = 0, rowIndex = 0;

            foreach (var pair in kinds)
            {
                var list = pair.Value;
                bool isFrame = list[0] is ChassisFrame;
                bool hull = !isFrame && list[0].GetComponent<Vehicle>() != null;
                if (isFrame)
                {
                    // Рамы — все (их немного), в две колонки у входа в коридор.
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (frameSlot >= 6) { list[i].gameObject.SetActive(false); continue; }
                        Put(list[i], gate, new Vector2(8.5f + (frameSlot / 3) * 2.5f, -3f - 2.2f * (frameSlot % 3)));
                        frameSlot++;
                    }
                    continue;
                }
                if (hull)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (i > 0) { list[i].gameObject.SetActive(false); continue; }   // корпусов — по одному каждого вида
                        var spot = new Vector2(hullSlot % 2 == 0 ? -17f : -10.5f, -3f - 5f * (hullSlot / 2));
                        hullSlot++;
                        Put(list[i], gate, spot);
                    }
                    continue;
                }
                int n = Mathf.Min(list.Count, cellsPerKind);
                if (colIndex < columns.Count && rowIndex + n > columns[colIndex].Count) { colIndex++; rowIndex = 0; }
                for (int i = 0; i < list.Count; i++)
                {
                    if (i >= n || colIndex >= columns.Count) { list[i].gameObject.SetActive(false); continue; }
                    Put(list[i], gate, columns[colIndex][rowIndex + i]);
                }
                rowIndex += n + 1;   // пустая клетка между видами
            }
            Physics.SyncTransforms();
            if (Object.FindFirstObjectByType<DevRoomLabels>() == null)
                new GameObject("Тест-комната: подписи").AddComponent<DevRoomLabels>();
        }

        static void BuildDevCar(Vector3 gate, Vector2 spot, string hullName, string wheelName)
        {
            var loose = Sorted(Object.FindObjectsByType<Part>(FindObjectsSortMode.None)).Where(IsLoose).ToArray();
            var hull = loose.FirstOrDefault(part => part.DisplayName == hullName);
            var frame = loose.OfType<ChassisFrame>().FirstOrDefault(candidate => candidate.CanInstall(hull));
            var wheels = loose.OfType<WheelPart>().Where(wheel => wheel.DisplayName == wheelName).Take(4).ToArray();
            var steering = loose.FirstOrDefault(part => part.NativeSlot == SlotType.Steering && part.DisplayName == "Руль");
            var engine = loose.OfType<EnginePart>().FirstOrDefault(part => part.DisplayName == "Мотор газонокосилки");
            if (frame == null || wheels.Length != 4 || steering == null || engine == null)
            {
                Debug.LogWarning($"[JunkRace] Тест-комната: не хватает деталей для сборки «{hullName}».");
                return;
            }

            Put(hull, gate, spot);
            var car = frame.GetComponent<Vehicle>();
            if (!frame.TryInstall(hull, car) || frame.InstalledBody != hull) return;

            var wheelPoints = frame.GetComponentsInChildren<AttachPoint>()
                .Where(point => point.Owner == frame && point.Slot == SlotType.Wheel &&
                                !ChassisConfig.Bare(point.name).StartsWith("Wheel_Middle", System.StringComparison.Ordinal))
                .ToArray();
            var hullPoints = hull.GetComponentsInChildren<AttachPoint>();
            if (wheelPoints.Length != wheels.Length)
            {
                Debug.LogWarning($"[JunkRace] Тест-комната: у «{hullName}» ожидалось четыре крайних крепления колёс.");
                return;
            }
            for (int i = 0; i < wheels.Length; i++)
                car.Attach(wheels[i], wheelPoints[i]);
            car.Attach(steering, hullPoints.FirstOrDefault(point => point.Slot == SlotType.Steering));
            car.Attach(engine, hullPoints.FirstOrDefault(point => point.Slot == SlotType.Engine));
#if UNITY_EDITOR
            car.MakeevTrial = new MakeevArcadePhysics();
#endif
        }

        static void Put(Part part, Vector3 gate, Vector2 spot)
        {
            var pos = new Vector3(gate.x + spot.x, gate.y + 1.2f, gate.z + spot.y);
            // Колёса кладём плашмя, иначе укатятся.
            var rot = part is WheelPart ? Quaternion.Euler(0f, 0f, 90f) : Quaternion.identity;
            part.transform.SetPositionAndRotation(pos, rot);
            if (part.TryGetComponent(out Rigidbody rb))
            {
                rb.position = pos;
                rb.rotation = rot;
                if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            }
        }
#endif

        /// <summary>Свободно лежит на свалке: не прикручена (и не стоит в сцене на другой детали), не в руках.</summary>
        internal static bool IsLoose(Part part)
        {
            if (part == null || part.IsCarried || part.MountedOn != null) return false;
            var parent = part.transform.parent;
            if (parent != null && parent.GetComponentInParent<Part>() != null) return false;   // колёсики тележки
            var v = part.GetComponent<Vehicle>();
            if (v != null && (v.PartCount > 1 || v.HasAnyone)) return false;   // уже строят — не трогаем
            if (v == null && part.Vehicle != null) return false;
            return true;
        }

        /// <summary>Что уже стоит на земле: кучи и декорации (центр, радиус).</summary>
        static readonly List<(Vector2 p, float r)> obstacles = new List<(Vector2, float)>();

        static bool HitsObstacle(Vector2 p, float radius, float gap = 0.5f)
        {
            foreach (var (c, r) in obstacles)
                if (Vector2.Distance(p, c) < r + radius + gap) return true;
            return false;
        }

        static Vector2 PickInside(System.Random rng, float r)
        {
            for (int tries = 0; tries < 150; tries++)
            {
                var p = RandomInYard(rng, r + 0.5f);
                if (BlocksStart(p, r) || HitsObstacle(p, r, 1f)) continue;
                return p;
            }
            return PickOutside(rng, r);   // внутри тесно — за забор
        }

        /// <summary>За забором: слева, справа или сзади свалки (впереди — дорога).</summary>
        static Vector2 PickOutside(System.Random rng, float r)
        {
            Vector2 p = default;
            for (int tries = 0; tries < 60; tries++)
            {
                float off = r + 1.5f + (float)rng.NextDouble() * 8f;
                switch (rng.Next(3))
                {
                    case 0: p = new Vector2(-YardHalf - off, Mathf.Lerp(-YardDepth - 6f, -4f, (float)rng.NextDouble())); break;
                    case 1: p = new Vector2(YardHalf + off, Mathf.Lerp(-YardDepth - 6f, -4f, (float)rng.NextDouble())); break;
                    default: p = new Vector2(Mathf.Lerp(-YardHalf - 8f, YardHalf + 8f, (float)rng.NextDouble()), -YardDepth - off); break;
                }
                if (!HitsObstacle(p, r, 1f)) return p;
            }
            return p;
        }

        static Vector2 PickPileSpot(System.Random rng, List<Vector2> placed)
        {
            Vector2 best = default;
            float bestScore = float.MinValue;
            for (int tries = 0; tries < 200; tries++)
            {
                var p = RandomInYard(rng, PileRadius);
                if (BlocksStart(p, PileRadius)) continue;
                float near = Nearest(p, placed);
                if (near >= PileGap) return p;
                if (near > bestScore) { bestScore = near; best = p; }   // тесно — хотя бы подальше от остальных
            }
            return bestScore > float.MinValue ? best : new Vector2(-YardHalf + PileRadius, -YardDepth + PileRadius);
        }

        static Vector2 PickHullSpot(System.Random rng, List<Vector2> piles)
        {
            for (int tries = 0; tries < 100; tries++)
            {
                var p = RandomInYard(rng, 2f);
                if (BlocksStart(p, 2f)) continue;
                if (Nearest(p, piles) < PileRadius + 3.5f || HitsObstacle(p, 2f, 1.2f)) continue;
                return p;
            }
            return PickYardSide(rng, 2f);
        }

        /// <summary>Мелочь — вокруг случайной кучи (как раньше), но не на старте.</summary>
        static Vector2 PickNearPile(System.Random rng, List<Vector2> piles)
        {
            for (int tries = 0; tries < 30; tries++)
            {
                Vector2 c = piles.Count > 0 ? piles[rng.Next(piles.Count)] : Vector2.zero;
                float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                float d = PileReach + 0.8f + (float)rng.NextDouble() * 2.2f;
                var p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d;
                if (!InYard(p, 1f) || BlocksStart(p, 0.5f) || HitsObstacle(p, 0.4f, 0.8f)) continue;
                return p;
            }
            return PickYardSide(rng, 1f);
        }

        static Vector2 PickYardSide(System.Random rng, float margin)
        {
            float side = rng.Next(2) == 0 ? -1f : 1f;
            float x = Mathf.Lerp(CorridorHalf + margin, YardHalf - margin, (float)rng.NextDouble());
            return new Vector2(side * x, Mathf.Lerp(-YardDepth + margin, -margin, (float)rng.NextDouble()));
        }

        /// <summary>Мешает старту: коридор решётки перед аркой или место появления игроков.</summary>
        static bool BlocksStart(Vector2 p, float radius)
        {
            if (Mathf.Abs(p.x) < CorridorHalf + radius && p.y > -CorridorDepth - radius) return true;
            var s = Spawn;
            return p.x > s.xMin - radius && p.x < s.xMax + radius && p.y > s.yMin - radius && p.y < s.yMax + radius;
        }

        static bool InYard(Vector2 p, float margin) =>
            Mathf.Abs(p.x) <= YardHalf - margin && p.y >= -YardDepth + margin && p.y <= -margin;

        static Vector2 RandomInYard(System.Random rng, float margin) => new Vector2(
            Mathf.Lerp(-YardHalf + margin, YardHalf - margin, (float)rng.NextDouble()),
            Mathf.Lerp(-YardDepth + margin, -margin, (float)rng.NextDouble()));

        static float Nearest(Vector2 p, List<Vector2> others)
        {
            float best = float.MaxValue;
            foreach (var o in others) best = Mathf.Min(best, Vector2.Distance(p, o));
            return best;
        }

        /// <summary>Порядок по иерархии — одинаковый у всех (сцена одна).</summary>
        static List<T> Sorted<T>(T[] items) where T : Component
        {
            var keyed = new List<(string key, T item)>(items.Length);
            foreach (var it in items) keyed.Add((JunkNet.HierarchyKey(it.transform), it));
            keyed.Sort((a, b) => string.CompareOrdinal(a.key, b.key));
            var list = new List<T>(keyed.Count);
            foreach (var (_, it) in keyed) list.Add(it);
            return list;
        }
    }
}
