using UnityEditor;
using UnityEngine;

namespace JunkRace.EditorTools
{
    /// <summary>
    /// Проверка IslandLayout: версии генератора и сиды (в т.ч. старый 1124591290).
    /// Не трогает сохранения — только конструирует Layout в памяти.
    /// </summary>
    public static class IslandLayoutValidate
    {
        const int OldSeed = 1124591290;

        [MenuItem("JunkRace/Открытый мир/Проверить версии и сиды")]
        public static void Validate()
        {
            // 1. SupportsVersion
            Debug.Log($"[IslandLayout] Version={IslandLayout.Version} " +
                      $"Supports(5)={IslandLayout.SupportsVersion(5)} " +
                      $"Supports(6)={IslandLayout.SupportsVersion(6)} " +
                      $"Supports(1)={IslandLayout.SupportsVersion(1)}");

            // 2. Старый сид на v5 — рельеф должен идти по старой логике (без BiomeRelief).
            var oldV5 = new IslandLayout(OldSeed, IslandLayout.BiomesV5Version);
            // 3. Тот же сид на v6 — новые биомы.
            var newV6 = new IslandLayout(OldSeed, IslandLayout.Version);
            // 4. Два новых сида на v6.
            var seedA = new IslandLayout(12001, IslandLayout.Version);
            var seedB = new IslandLayout(987654, IslandLayout.Version);

            // Пробы высот в центрах биомов и у свалки.
            Vector2[] probes =
            {
                Vector2.zero,                          // свалка
                new Vector2(350, -50),                 // «лесный» овал
                new Vector2(265, 800),                 // «пустынный»
                new Vector2(-790, 155),                // «горный»
                new Vector2(110, -975),                // «снежный»
                new Vector2(0, 400),                   // у реки
            };

            void Report(string label, IslandLayout layout)
            {
                var sb = new System.Text.StringBuilder();
                sb.Append($"[IslandLayout] {label}: ");
                foreach (var p in probes)
                {
                    float h = layout.Height(p);
                    RaceBiome b = layout.Biome(p);
                    sb.Append($"({p.x:0},{p.y:0})→h={h:0.0}/{b}  ");
                }
                Debug.Log(sb.ToString());
            }

            Report("v5 old-seed", oldV5);
            Report($"v{IslandLayout.Version} old-seed", newV6);
            Report($"v{IslandLayout.Version} seed 12001", seedA);
            Report($"v{IslandLayout.Version} seed 987654", seedB);

            foreach (var (seed, layout) in new[] { (OldSeed, newV6), (12001, seedA), (987654, seedB) })
            {
                if (layout.Rivers.Count < 3)
                    Debug.LogError($"[IslandLayout] {seed}: нет основного русла с двумя притоками.");
                for (int r = 0; r < layout.Rivers.Count; r++)
                {
                    var channel = layout.Rivers[r];
                    int end = channel.Path.Length - 1;
                    if (r == 0 && channel.SurfaceY[end] > IslandLayout.SeaLevel)
                        Debug.LogError($"[IslandLayout] {seed}: устье выше моря.");
                    if (r > 0)
                    {
                        var main = layout.Rivers[0];
                        int join = System.Array.IndexOf(main.Path, channel.Path[end]);
                        if (join < 0 || Mathf.Abs(main.SurfaceY[join] - channel.SurfaceY[end]) > 0.01f)
                            Debug.LogError($"[IslandLayout] {seed}: нет стыка притока {r}.");
                    }
                    for (int i = 1; i <= end; i++)
                    {
                        if (channel.SurfaceY[i] <= channel.SurfaceY[i - 1] && layout.WaterDepth(channel.Path[i]) > 0) continue;
                        Debug.LogError($"[IslandLayout] {seed}: подъём или сухое русло у {channel.Path[i]}.");
                        break;
                    }
                }
            }

            // 5. Проезд: вдоль каждой региональной дороги высота конечна, уклон не бездна.
            foreach (var layout in new[] { seedA, seedB })
            {
                int bad = 0;
                int roads = layout.Roads.Count;
                for (int r = 0; r < roads; r++)
                {
                    var road = layout.Roads[r];
                    for (int i = 1; i < road.Length; i += 8)
                    {
                        float h0 = layout.Height(road[i - 1]);
                        float h1 = layout.Height(road[i]);
                        float run = Vector2.Distance(road[i - 1], road[i]);
                        if (float.IsNaN(h0) || float.IsNaN(h1) || run < 0.01f) { bad++; continue; }
                        // После flatten дороги уклон должен быть пологим; >40% — подозрение.
                        if (Mathf.Abs(h1 - h0) / run > 0.45f) bad++;
                    }
                }
                Debug.Log(bad == 0
                    ? $"[IslandLayout] Дороги ({roads} шт.): уклоны в норме."
                    : $"[IslandLayout] Дороги: {bad} подозрительных участков (см. геометрию).");
            }

            // 6. Все 4 биома есть на суше (v6, оба сида).
            // RaceBiome: Random=0, Forest=1, Desert=2, Mountains=3, Snow=4 — индекс массива = enum-1.
            foreach (var (name, layout) in new[] { ("12001", seedA), ("987654", seedB) })
            {
                int[] counts = new int[4];
                for (float x = -900f; x <= 900f; x += 80f)
                for (float z = -900f; z <= 900f; z += 80f)
                {
                    var p = new Vector2(x, z);
                    if (layout.Height(p) <= IslandLayout.SeaLevel + 1f) continue;
                    if (layout.InRiver(p)) continue;
                    int bi = (int)layout.Biome(p) - 1;
                    if (bi >= 0 && bi < counts.Length) counts[bi]++;
                }
                Debug.Log($"[IslandLayout] Сид {name}: лес={counts[0]} пуст={counts[1]} горы={counts[2]} снег={counts[3]}");
                bool all = counts[0] > 0 && counts[1] > 0 && counts[2] > 0 && counts[3] > 0;
                if (!all) Debug.LogWarning($"[IslandLayout] Сид {name}: не все биомы представлены на суше!");
            }

            // 7. Дорожные петли и ж/д-ветки (v6).
            foreach (var (name, layout) in new[] { ("12001", seedA), ("987654", seedB) })
            {
                int roads = layout.Roads.Count;
                // v6: основная петля + развилки свалок + верхний объезд + нижняя у реки ≥ 7.
                Debug.Log($"[IslandLayout] Сид {name}: дорог {roads} (нужно ≥7 на v6), ж/д-веток {layout.RailBranches.Count} (нужно 2).");
                if (roads < 7) Debug.LogWarning($"[IslandLayout] Сид {name}: мало дорог — не хватает петель?");
                if (layout.RailBranches.Count != 2)
                    Debug.LogWarning($"[IslandLayout] Сид {name}: ожидалось 2 ж/д-ветки, есть {layout.RailBranches.Count}.");

                for (int b = 0; b < layout.RailBranches.Count; b++)
                {
                    var br = layout.RailBranches[b];
                    if (br.Points == null || br.Points.Length < 2 || br.Length < 50f)
                    {
                        Debug.LogWarning($"[IslandLayout] Сид {name}: ж/д-ветка {b} пустая/короткая.");
                        continue;
                    }
                    int water = 0, high = 0;
                    foreach (var p in br.Points)
                    {
                        if (layout.InRiver(p) && !layout.IsFord(p)) water++;
                        float h = layout.Height(p);
                        float road = layout.RoadHeight(p);
                        // Ветка не должна лезть в гору выше полотна кольца существенно.
                        if (h > IslandLayout.RoadElevation(IslandLayout.RailRadius) + 25f) high++;
                    }
                    Debug.Log($"[IslandLayout] Сид {name} ж/д[{b}]: точек={br.Points.Length} длина={br.Length:0} ввод={br.EnterDist:0} вывод={br.ExitDist:0} вода={water} высок={high}");
                    if (water > br.Points.Length / 4)
                        Debug.LogWarning($"[IslandLayout] Сид {name}: ж/д-ветка {b} largely in river!");
                    if (Mathf.Abs(br.EnterDist - br.ExitDist) < 80f)
                        Debug.LogWarning($"[IslandLayout] Сид {name}: ж/д-ветка {b} почти петля на одном месте (ввод≈вывод).");
                }

                // Нижняя дорога у реки: хотя бы одна ветка дороги длиннее 400 м, кроме кольца.
                int loops = 0, longBranches = 0;
                foreach (var road in layout.Roads)
                {
                    float len = 0f;
                    for (int i = 1; i < road.Length; i++) len += Vector2.Distance(road[i - 1], road[i]);
                    if (len > 900f) loops++;
                    else if (len > 350f) longBranches++;
                }
                Debug.Log($"[IslandLayout] Сид {name}: больших петель={loops} длинных веток={longBranches}");
                if (longBranches < 2)
                    Debug.LogWarning($"[IslandLayout] Сид {name}: ожидалось ≥2 длинных дорожных веток (петель), есть {longBranches}.");

                // 8. Серпантин v7: профиль высот, уклон, набор высоты.
                int switchbacks = layout.RoadProfiles.Count;
                Debug.Log($"[IslandLayout] Сид {name}: серпантинов с профилем={switchbacks} (нужно ≥1 на v7).");
                if (IslandLayout.Version >= 7 && switchbacks < 1)
                    Debug.LogWarning($"[IslandLayout] Сид {name}: нет дороги-серпантина с профилем высот.");

                foreach (var pair in layout.RoadProfiles)
                {
                    int roadIndex = pair.Key;
                    var profile = pair.Value;
                    var road = layout.Roads[roadIndex];
                    if (profile == null || profile.Length != road.Length)
                    {
                        Debug.LogWarning($"[IslandLayout] Сид {name}: профиль дороги {roadIndex} не совпадает с сэмплами.");
                        continue;
                    }
                    float rise = profile[^1] - profile[0];
                    float maxGrade = 0f;
                    float maxKink = 0f;
                    for (int i = 1; i < road.Length; i++)
                    {
                        float run = Vector2.Distance(road[i - 1], road[i]);
                        if (run < 0.05f) continue;
                        float grade = Mathf.Abs(profile[i] - profile[i - 1]) / run;
                        if (grade > maxGrade) maxGrade = grade;
                        if (i + 1 < road.Length)
                        {
                            float run2 = Vector2.Distance(road[i], road[i + 1]);
                            if (run2 > 0.05f)
                            {
                                float g1 = (profile[i] - profile[i - 1]) / run;
                                float g2 = (profile[i + 1] - profile[i]) / run2;
                                float kink = Mathf.Abs(g2 - g1);
                                if (kink > maxKink) maxKink = kink;
                            }
                        }
                    }
                    Debug.Log($"[IslandLayout] Сид {name} серпантин[{roadIndex}]: точек={road.Length} " +
                              $"набор={rise:0.0} м макс.уклон={maxGrade * 100f:0.0}% макс.перегиб={maxKink * 100f:0.0}%/м");
                    if (rise < 8f)
                        Debug.LogWarning($"[IslandLayout] Сид {name}: серпантин {roadIndex} почти без набора высоты.");
                    if (maxGrade > 0.10f)
                        Debug.LogWarning($"[IslandLayout] Сид {name}: серпантин {roadIndex} крутой (уклон {maxGrade * 100f:0.0}%) — машина может не тронуться.");
                    if (maxKink > 0.045f)
                        Debug.LogWarning($"[IslandLayout] Сид {name}: серпантин {roadIndex} резкий перегиб профиля.");

                    // Вода/рельса: без моста/переезда не должна лежать трасса целиком.
                    int wet = 0, railClose = 0;
                    for (int i = 0; i < road.Length; i++)
                    {
                        if (layout.WaterDepth(road[i]) > 0.4f && !layout.IsFord(road[i])) wet++;
                        if (layout.RailClearance(road[i]) < 10f) railClose++;
                    }
                    Debug.Log($"[IslandLayout] Сид {name} серпантин[{roadIndex}]: вода={wet} рельса<10м={railClose}");
                    if (wet > road.Length / 8)
                        Debug.LogWarning($"[IslandLayout] Сид {name}: серпантин {roadIndex} largely in river — нужен мост/обход.");
                }

                // 9. Зелёный биом: точки с мягкой сушей — кандидаты на траву (правило генерации).
                int forestLand = 0, forestSoft = 0;
                for (float x = -1000f; x <= 1000f; x += 70f)
                for (float z = -1000f; z <= 1000f; z += 70f)
                {
                    var p = new Vector2(x, z);
                    if (layout.Biome(p) != RaceBiome.Forest) continue;
                    if (layout.Height(p) <= IslandLayout.SeaLevel + 2f) continue;
                    if (layout.InRiver(p) && !layout.IsFord(p)) continue;
                    forestLand++;
                    // Мягкий склон / берег — здесь трава по правилу (плотность пятнами, не сплошняком).
                    float river = layout.RiverDistance(p);
                    if (river < 50f || layout.Height(p) < 80f) forestSoft++;
                }
                Debug.Log($"[IslandLayout] Сид {name}: лесная суша={forestLand} мягких/береговых={forestSoft}");
                if (forestLand < 20)
                    Debug.LogWarning($"[IslandLayout] Сид {name}: мало зелёного биома для проверки травы.");
                if (forestSoft < 5)
                    Debug.LogWarning($"[IslandLayout] Сид {name}: почти нет мягких участков леса (поляны/склоны/берега).");

                // 10. Скальные проезды v7: нижний, верхняя ветка-тоннель, опциональный мост.
                int lower = 0, upper = 0, bridges = layout.MountainBridges.Count;
                foreach (var pass in layout.RockPasses)
                {
                    if (pass.UpperFork) upper++;
                    else lower++;
                    if (pass.Path == null || pass.Path.Length < 4 || pass.Heights == null ||
                        pass.Heights.Length != pass.Path.Length)
                    {
                        Debug.LogWarning($"[IslandLayout] Сид {name}: проезд без корректного пути/высот.");
                        continue;
                    }
                    float len = 0f, maxGrade = 0f;
                    for (int i = 1; i < pass.Path.Length; i++)
                    {
                        float run = Vector2.Distance(pass.Path[i - 1], pass.Path[i]);
                        len += run;
                        if (run > 0.05f)
                            maxGrade = Mathf.Max(maxGrade, Mathf.Abs(pass.Heights[i] - pass.Heights[i - 1]) / run);
                    }
                    // Скала по бокам (грубо): высота вокруг портала выше полотна.
                    float wall = layout.Height(pass.Enter + new Vector2(20f, 0f)) - pass.Heights[0];
                    Debug.Log($"[IslandLayout] Сид {name} проезд{(pass.UpperFork ? "↑" : "↓")}: " +
                              $"точек={pass.Path.Length} длина={len:0} м макс.уклон={maxGrade * 100f:0.0}% " +
                              $"борт≈{wall:0} м возврат={pass.UpperFork}");
                    if (len < 20f || len > 320f)
                        Debug.LogWarning($"[IslandLayout] Сид {name}: подозрительная длина проезда {len:0} м.");
                    if (maxGrade > 0.10f)
                        Debug.LogWarning($"[IslandLayout] Сид {name}: крутой проезд ({maxGrade * 100f:0.0}%).");
                }
                Debug.Log($"[IslandLayout] Сид {name}: нижних проездов={lower} верхних веток={upper} горных мостов={bridges}");
                if (IslandLayout.Version >= 7 && lower < 1)
                    Debug.LogWarning($"[IslandLayout] Сид {name}: нет нижнего проезда через скалу.");
                if (IslandLayout.Version >= 7 && upper < 1)
                    Debug.LogWarning($"[IslandLayout] Сид {name}: нет верхней ветки-тоннеля (серпантин мог не пройти проверки).");
                foreach (var br in layout.MountainBridges)
                {
                    float run = Vector2.Distance(br.A, br.B);
                    float grade = run > 0.1f ? Mathf.Abs(br.HeightB - br.HeightA) / run : 1f;
                    Debug.Log($"[IslandLayout] Сид {name} мост: {run:0} м уклон={grade * 100f:0.0}% " +
                              $"A=({br.A.x:0},{br.A.y:0}) B=({br.B.x:0},{br.B.y:0})");
                    if (grade > 0.06f)
                        Debug.LogWarning($"[IslandLayout] Сид {name}: ступенька/перелом на мосту.");
                }

                // Тоннель либо соединяет дороги (верхняя ветка есть и join валиден), либо не создан.
                if (upper == 0)
                    Debug.Log($"[IslandLayout] Сид {name}: тоннель развилки не создан — основной серпантин остаётся проезжаемым.");
            }

            Debug.Log("[IslandLayout] Проверка завершена.");
        }
    }
}
