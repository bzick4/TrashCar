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
        static bool currentGreen;
        static Renderer[] renderers;

        /// <summary>Подсветить деталь (null — снять). green — цель установки рамы (зелёный).</summary>
        public static void Set(Part part, bool green = false)
        {
            if (part == current && green == currentGreen) return;
            Clear();
            if (part == null) return;
            current = part;
            currentGreen = green;
            renderers = part.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                if (r == null) continue;
                Block.Clear();
                if (green)
                {
                    // Цель установки рамы: зелёный ободок и зеленоватое осветление всех частей.
                    Block.SetColor(RimColorId, new Color(0.35f, 1.4f, 0.45f));
                    Block.SetFloat(RimStrengthId, 1f);
                    Block.SetFloat(RimPowerId, 2.2f);
                    Block.SetVector(RimThresholdsId, new Vector4(0.45f, 0.75f, 0f, 0f));
                }
                else
                {
                    Block.SetColor(RimColorId, new Color(1.35f, 1.12f, 0.72f));
                    Block.SetFloat(RimStrengthId, 0.9f);
                    Block.SetFloat(RimPowerId, 2.6f);
                    Block.SetVector(RimThresholdsId, new Vector4(0.55f, 0.7f, 0f, 0f));
                }
                var mat = r.sharedMaterial;
                if (mat != null && mat.HasProperty(BaseColorId))
                {
                    var c = mat.GetColor(BaseColorId);
                    if (green)
                    {
                        // Весь корпус читается зелёным, но не теряет форму полностью.
                        Block.SetColor(BaseColorId, new Color(Mathf.Min(c.r * 0.55f + 0.08f, 1.2f),
                                                              Mathf.Min(c.g * 1.25f + 0.18f, 1.4f),
                                                              Mathf.Min(c.b * 0.55f + 0.08f, 1.2f), c.a));
                    }
                    else
                    {
                        Block.SetColor(BaseColorId, new Color(Mathf.Min(c.r * 1.2f + 0.05f, 1.4f),
                                                              Mathf.Min(c.g * 1.17f + 0.03f, 1.4f),
                                                              Mathf.Min(c.b * 1.12f, 1.4f), c.a));
                    }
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
            currentGreen = false;
            renderers = null;
            Block.Clear();
        }
    }
}
