using UnityEngine;

namespace JunkRace
{
    /// <summary>
    /// Подсветка детали под прицелом (Overcooked-читаемость): тёплый ободок и лёгкое
    /// осветление, чтобы было видно, что именно можно взять. Материалы деталей общие
    /// (попиксельный кэш цвета), поэтому подсветка — через MaterialPropertyBlock
    /// на рендерах конкретной детали; снимается снятием блока.
    /// </summary>
    public static class PartHighlight
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int RimColorId = Shader.PropertyToID("_RimColor");
        static readonly int RimStrengthId = Shader.PropertyToID("_RimStrength");
        static readonly int RimPowerId = Shader.PropertyToID("_RimPower");
        static readonly int RimThresholdsId = Shader.PropertyToID("_RimThresholds");
        static readonly MaterialPropertyBlock Block = new();

        static Part current;
        static Renderer[] renderers;

        /// <summary>Подсветить деталь (null — снять подсветку).</summary>
        public static void Set(Part part)
        {
            if (part == current) return;
            Clear();
            if (part == null) return;
            current = part;
            renderers = part.GetComponentsInChildren<Renderer>(true);
            // Ободок — общий для обоих toon-шейдеров проекта (у Pro нет _RimStrength,
            /// зато есть _RimThresholds; лишние свойства шейдер молча игнорирует).
            foreach (var r in renderers)
            {
                if (r == null) continue;
                Block.Clear();
                Block.SetColor(RimColorId, new Color(1.35f, 1.12f, 0.72f));
                Block.SetFloat(RimStrengthId, 0.9f);
                Block.SetFloat(RimPowerId, 2.6f);
                Block.SetVector(RimThresholdsId, new Vector4(0.55f, 0.7f, 0f, 0f));
                var mat = r.sharedMaterial;
                if (mat != null && mat.HasProperty(BaseColorId))
                {
                    // Чуть светлее и теплее: деталь читается на фоне такого же хлама.
                    var c = mat.GetColor(BaseColorId);
                    Block.SetColor(BaseColorId, new Color(Mathf.Min(c.r * 1.2f + 0.05f, 1.4f),
                                                          Mathf.Min(c.g * 1.17f + 0.03f, 1.4f),
                                                          Mathf.Min(c.b * 1.12f, 1.4f), c.a));
                }
                r.SetPropertyBlock(Block);
            }
        }

        /// <summary>Снять подсветку с текущей детали.</summary>
        public static void Clear()
        {
            if (renderers != null)
                foreach (var r in renderers)
                    if (r != null) r.SetPropertyBlock(null);
            current = null;
            renderers = null;
            Block.Clear();
        }
    }
}
