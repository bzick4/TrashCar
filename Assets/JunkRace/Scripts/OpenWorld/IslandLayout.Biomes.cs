using UnityEngine;

namespace JunkRace
{
    /// <summary>
    /// Рельеф четырёх биомов для IslandLayout v6+ (только новые миры).
    /// Крупные связные формы: не квадранты, не мозаика, не один шум с разной высотой.
    /// Стыки — плавное смешивание по весам BiomeScores; дороги/реки/рельеф-пол базы
    /// остаются общими (см. IslandLayout.Height).
    /// </summary>
    public sealed partial class IslandLayout
    {
        /// <summary>
        /// Сумма рельефа четырёх биомов. Веса — обратные скоры областей (низкий скор = больше вес),
        /// поэтому на границах формы смешиваются, а не режутся квадрантом.
        /// </summary>
        float BiomeRelief(Vector2 point)
        {
            Vector4 s = BiomeScores(point) + _BiomeBias;
            if (HasBenchmarkValley || HasRiverNetwork)
            {
                // Biases may push a score below zero. Shift the common origin
                // before taking reciprocals so the weighted relief stays bounded.
                float minimum = Mathf.Min(Mathf.Min(s.x, s.y), Mathf.Min(s.z, s.w));
                if (minimum < 0f) s -= Vector4.one * minimum;
            }
            const float eps = 0.03f;
            float fi = 1f / (s.x + eps);
            float di = 1f / (s.y + eps);
            float mi = 1f / (s.z + eps);
            float si = 1f / (s.w + eps);
            float sum = fi + di + mi + si;
            return (fi * ForestRelief(point) + di * DesertRelief(point)
                  + mi * MountainRelief(point) + si * SnowRelief(point)) / sum;
        }

        static float SoftBand(float dist, float width)
        {
            float t = Mathf.Clamp01(1f - Mathf.Abs(dist) / Mathf.Max(1f, width));
            return t * t * (3f - 2f * t);
        }

        /// <summary>Острый гребень: линейный срез, не гладкий шум — читается как скала.</summary>
        static float SharpRidge(float dist, float width, float height)
        {
            float t = Mathf.Clamp01(1f - Mathf.Abs(dist) / Mathf.Max(1f, width));
            return t * height;
        }

        /// <summary>Клиновидный выступ: гребень шире у основания, острый нос.</summary>
        static float Wedge(float dist, float width, float height)
        {
            float t = Mathf.Clamp01(1f - Mathf.Abs(dist) / Mathf.Max(1f, width));
            return t * t * height;
        }

        /// <summary>Лес: пологие холмы, поляны, низины. Вода — из общей реки/озера.</summary>
        float ForestRelief(Vector2 p)
        {
            float hills = 5f + 16f * Noise(p, 0.003f) + 5f * Noise(p, 0.011f);
            // Поляна: меньше высоты, широкие просветы (не сплошной ковёр).
            float clearing = Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(0.40f, 0.26f, Noise(p + new Vector2(91f, -37f), 0.0045f)));
            float low = -6f * Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(0.50f, 0.70f, Noise(p + new Vector2(-50f, 120f), 0.002f)));
            return hills * (1f - clearing * 0.5f) + low;
        }

        /// <summary>
        /// Обычные горы: асимметричный массив, отроги разной длины, долины, скальная стена.
        /// Ядро — в «горном» овале BiomeScores (−790, 155), не зеркально снегу.
        /// </summary>
        float MountainRelief(Vector2 p)
        {
            Vector2 core = new Vector2(-790f, 155f);
            Vector2 local = p - core;
            // Ось массива чуть наклонена — асимметрия.
            float across = local.x * 0.88f + local.y * 0.22f;
            float along = local.y;

            float massif = SoftBand(across + 40f, 320f) * SoftBand(along - 60f, 420f);
            float height = massif * (72f + 55f * Noise(p, 0.0009f));

            // Отроги разной длины в разные стороны.
            float spurNear = SoftBand(across + 230f - 50f * Mathf.Sin(along * 0.004f), 70f)
                           * SoftBand(along - 40f, 200f) * 40f;
            float spurFar = SoftBand(across - 270f + 40f * Mathf.Sin(along * 0.003f + 1.2f), 80f)
                          * SoftBand(along + 130f, 250f) * 34f;

            // Долина между отрогами.
            float valley = -20f * SoftBand(across + 90f, 95f) * SoftBand(along, 300f);

            // Отвесная скальная стена (заслоняет обзор на повороте).
            float wall = 32f * SoftBand(across - 350f, 36f) * SoftBand(along - 180f, 160f);

            // Обломанные гребни и клиновидные выступы — крупные угловатые скалы, не мелкий шум.
            float broken = SharpRidge(across - 160f - 40f * Mathf.Sin(along * 0.005f), 42f, 28f)
                         * SoftBand(along - 80f, 220f);
            float wedge1 = Wedge(across - 40f, 28f, 22f) * SoftBand(along - 200f, 90f);
            float wedge2 = Wedge(across + 120f, 24f, 18f) * SoftBand(along + 40f, 70f);
            // Клиновидный нос у стены — острый выступ к долине.
            float nose = Wedge(across - 300f, 30f, 26f) * SoftBand(along - 160f, 55f);

            return height + spurNear + spurFar + valley + wall
                 + broken + wedge1 + wedge2 + nose
                 + 10f * Noise(p, 0.0018f);
        }

        /// <summary>
        /// Снежные горы: протяжённый ломаный хребет, широкие чаши, седловины (проезд).
        /// Не «горы в белом» — своя геометрия.
        /// </summary>
        float SnowRelief(Vector2 p)
        {
            Vector2 core = new Vector2(110f, -975f);
            Vector2 local = p - core;
            float along = local.y;
            float cross = local.x;

            // Ломаный хребет: три гребня со сдвигом по продольной.
            float r1 = SoftBand(cross - 30f - 45f * Mathf.Sin(along * 0.0035f), 55f);
            float r2 = SoftBand(cross + 150f - 55f * Mathf.Sin(along * 0.0028f + 0.9f), 65f);
            float r3 = SoftBand(cross - 250f + 35f * Mathf.Sin(along * 0.004f + 2f), 70f);
            float ridge = Mathf.Max(r1 * 58f, Mathf.Max(r2 * 48f, r3 * 42f));

            // Тёмные острые рёбра между гладкими чашами (геометрия, не текстура).
            float rib1 = SharpRidge(cross - 80f - 25f * Mathf.Sin(along * 0.006f), 16f, 24f)
                       * SoftBand(along - 60f, 260f);
            float rib2 = SharpRidge(cross - 200f + 20f * Mathf.Sin(along * 0.005f + 1f), 14f, 20f)
                       * SoftBand(along + 20f, 240f);
            float ribs = Mathf.Max(rib1, rib2);

            // Чаша у основания хребта.
            float bowl = -14f * SoftBand(cross - 100f, 120f) * (0.4f + 0.6f * Noise(p, 0.003f));

            // Седловина — проезд: провал между гребнями вдоль оси.
            float saddle = -10f * SoftBand(along - 20f, 90f) * SoftBand(cross, 110f);

            return ridge + ribs + bowl + saddle + 8f * Noise(p, 0.0022f);
        }

        /// <summary>
        /// Пустыня: ступенчатые плато (геометрия, не текстура), отвесные стены на краях ступеней,
        /// широкие сухие русла, открытые пространства между массивами.
        /// </summary>
        float DesertRelief(Vector2 p)
        {
            float baseH = 12f + 28f * Noise(p, 0.0011f) + 7f * Noise(p, 0.005f);

            // Плато: квантуем высоту, на границе ступени — отвесная стена (резче).
            const float quantum = 14f;
            float stepped = Mathf.Floor(baseH / quantum) * quantum;
            float frac = baseH - stepped;
            // Острый край ступени: почти вертикальный срез + слоистая полка.
            float cliff = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(quantum * 0.88f, quantum, frac)) * 11f;
            float layer = SharpRidge(frac - quantum * 0.55f, quantum * 0.12f, 3.5f);

            // Сухое русло: широкая впадина (не полоса на текстуре).
            float channel = Mathf.Abs(Noise(p, 0.0035f) - 0.5f);
            float wash = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.10f, 0.015f, channel)) * -14f;

            // Открытые проезды между массивами.
            float open = Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(0.55f, 0.75f, Noise(p + new Vector2(-300f, 80f), 0.0015f)));

            // Крупные клиновидные выступы на краях плато (у поворотов читаются).
            float buttress = Wedge(frac - quantum * 0.7f, quantum * 0.2f, 6f)
                           * SoftBand(Noise(p + new Vector2(77f, -33f), 0.004f) - 0.55f, 0.12f);

            return (stepped + cliff + layer + wash + buttress) * (1f - open * 0.45f);
        }
    }
}
