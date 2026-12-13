using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        // Keep these IDs in sync with PartFinish.hlsl.
        enum Finish
        {
            Original, Enamel = 3, Tire, Steel, Oxide, Paint, Edge, Fabric, Hub, Frame,
            Timber = 12, PaintedWood, Vinyl, Glass, Iron, Upholstery, Lacquer, Ochre, ClothWear, GlassWear, VinylWear, WoodWear
        }

        internal void DressParts(Part[] parts)
        {
            if (!_Art || !_Art.SurfaceShader || !_grain) return;
            DressParts(parts, _Art, _grain, _OwnedAssets);
            FitHardware(parts);
        }

        internal static void DressParts(Part[] parts, OpenWorldLandscapeArt art, Texture2D grain, List<Object> owned)
        {
            if (!art || !art.SurfaceShader || !grain) return;
            var cache = new Dictionary<(Color, Texture, Mesh, Finish, int), Material>();
            foreach (var part in parts)
            {
                foreach (var renderer in part.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!renderer.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) continue;
                    var slots = renderer.sharedMaterials;
                    bool changed = false;
                    for (int i = 0; i < slots.Length; i++)
                    {
                        Material source = slots[i];
                        if (!source || source.shader != art.SurfaceShader || source.GetFloat("_PartFinish") >= 3) continue;
                        var finish = Classify(source.name.ToLowerInvariant(), part);
                        if (finish == Finish.Original) continue;
                        // Only the curved paint and tires require mesh-specific projection.
                        Mesh shape = finish is Finish.Enamel or Finish.Tire ? filter.sharedMesh : null;
                        // Imported parts use both centimetres and metres.
                        int units = !shape && Mathf.Abs(renderer.transform.lossyScale.x) > 10f ? 100 : 1;
                        var key = (source.color, source.mainTexture, shape, finish, units);
                        if (!cache.TryGetValue(key, out var mat))
                        {
                            mat = new Material(source) { name = "JunkRace · " + finish + " · " + source.name };
                            owned.Add(mat);
                            mat.SetFloat("_PartFinish", (float)finish);
                            mat.SetTexture("_PartGrain", grain);
                            mat.SetFloat("_RampSoftness", .48f);
                            mat.SetFloat("_AmbientStrength", .52f);
                            mat.SetFloat("_SpecStrength", finish switch
                            {
                                Finish.Glass => .32f,
                                Finish.Steel or Finish.Hub => .105f,
                                Finish.Enamel or Finish.Lacquer or Finish.Vinyl => .065f,
                                _ => .009f
                            });
                            mat.SetFloat("_RimStrength", finish == Finish.Tire ? .012f : .045f);
                            mat.SetColor("_ShadowColor", new Color(.32f,.335f,.42f));
                            if (shape) SetProjection(mat, shape.bounds);
                            else mat.SetVector("_PartScale", new Vector4(units, units, units, 0));
                            mat.color = FinishColor(finish, source.color);
                            cache.Add(key, mat);
                        }
                        slots[i] = mat;
                        changed = true;
                    }
                    if (changed) renderer.sharedMaterials = slots;
                }
            }
        }

        static Color FinishColor(Finish finish, Color source)
        {
            Color tint = finish switch
            {
                Finish.Hub => new Color(.468f,.342f,.249f),
                Finish.Frame => new Color(.346f,.256f,.215f),
                Finish.Enamel => new Color(.96f,.862f,.715f),
                Finish.Tire => new Color(.197f,.183f,.172f),
                Finish.Oxide => new Color(.485f,.278f,.15f),
                Finish.Edge => new Color(.585f,.479f,.373f),
                Finish.Glass => new Color(.32f,.575f,.72f),
                Finish.GlassWear => new Color(.35f,.59f,.72f),
                Finish.ClothWear => new Color(.81f,.43f,.32f),
                Finish.VinylWear => Color.Lerp(source, new Color(.95f,.77f,.62f), .27f),
                Finish.WoodWear => new Color(.65f,.45f,.285f),
                Finish.Ochre => new Color(.81f,.586f,.29f),
                Finish.Iron => new Color(.31f,.31f,.32f),
                Finish.Timber => Color.Lerp(source, new Color(.545f,.39f,.265f), .78f),
                Finish.Upholstery => Color.Lerp(source, new Color(.57f,.225f,.15f), .46f),
                _ => source
            };
            tint.a = source.a;
            return tint;
        }

        static Finish Classify(string label, Part part)
        {
            if (part.DisplayName == "Ванна" && (label.Contains("mint") || label.Contains("cream"))) return Finish.Enamel;
            if (part is ChassisFrame && (label.Contains("mint") || label.Contains("steel"))) return Finish.Frame;
            if (part is WheelPart && label.Contains("yellow")) return Finish.Hub;
            if (label.Contains("oxide")) return Finish.Oxide;
            if (label.Contains("exposed edge") || label.Contains("rubbed finish"))
                return part.DisplayName switch
                {
                    "Диван" => Finish.ClothWear,
                    "Иллюминатор" when label.Contains("rubbed") => Finish.GlassWear,
                    "Надувной фламинго" or "Спасательный круг" or "Доска для сёрфинга" => Finish.VinylWear,
                    "Шкаф" or "Стол" or "Паллет" or "Колесо от телеги" => Finish.WoodWear,
                    _ => Finish.Edge
                };
            if (label.Contains("rubber")) return part is WheelPart ? Finish.Tire : Finish.Fabric;
            // The same palette slot can represent different surfaces on different models.
            if (part is WheelPart || part.Category == PartCategory.Hull)
            {
                if (label.Contains("wood") || label.Contains("timber"))
                    return label.Contains("sea-green") ? Finish.PaintedWood : Finish.Timber;
                if (label.Contains("yellow") && part.DisplayName is "Паллет" or "Шкаф") return Finish.Ochre;
                if (label.Contains("brass") || label.Contains("brackets")) return Finish.Hub;
                if (label.Contains("crossmembers") || label.Contains("faded teal")) return Finish.Paint;
                if (label.Contains("steel") || label.Contains("silver") || label.Contains("alloy")) return Finish.Steel;
                return part.DisplayName switch
                {
                    "Диван" => Finish.Upholstery,
                    "Стол" or "Шкаф" => Finish.PaintedWood,
                    "Надувной фламинго" or "Спасательный круг" => Finish.Vinyl,
                    "Доска для сёрфинга" => Finish.Lacquer,
                    "Иллюминатор" when label.Contains("blue") => Finish.Glass,
                    "Люк" => Finish.Iron,
                    _ => Finish.Paint
                };
            }
            if (label.Contains("steel") || label.Contains("alloy") || label.Contains("silver")) return Finish.Steel;
            if (part is SeatPart && (label.Contains("navy") || label.Contains("foam") || label.Contains("blue"))) return Finish.Fabric;
            if (part is EnginePart && label.StartsWith("jr ")) return Finish.Paint;
            return Finish.Original;
        }

        static void SetProjection(Material mat, Bounds bounds)
        {
            // FBX axes differ. The short axis is the tub height or the wheel axle.
            Vector3 e = bounds.extents;
            int axis = e.x < e.y ? 0 : 1;
            if (e.z < e[axis]) axis = 2;
            Vector3 c = bounds.center;
            mat.SetVector("_PartCenter", new Vector4(c.x,c.y,c.z,axis));
            mat.SetVector("_PartScale", new Vector4(1f / Mathf.Max(.001f,e.x), 1f / Mathf.Max(.001f,e.y),
                1f / Mathf.Max(.001f,e.z), 0));
        }
    }
}
