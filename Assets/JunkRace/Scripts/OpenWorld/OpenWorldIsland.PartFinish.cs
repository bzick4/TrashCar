using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        // Values 1 and 2 are already used by characters and trains.
        enum Finish { Original, Enamel = 3, Tire, Steel, Oxide, Paint, Edge, Fabric }

        internal void DressParts(Part[] parts)
        {
            if (!_Art || !_Art.SurfaceShader || !_grain) return;
            var cache = new Dictionary<(Color, Texture, Mesh, Finish), Material>();
            foreach (var part in parts)
            {
                bool tub = part.DisplayName == "Ванна";
                foreach (var renderer in part.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!renderer.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) continue;
                    var slots = renderer.sharedMaterials;
                    bool changed = false;
                    for (int i = 0; i < slots.Length; i++)
                    {
                        Material source = slots[i];
                        if (!source || source.shader != _Art.SurfaceShader || source.GetFloat("_ObjectFinish") >= 3) continue;
                        var finish = Classify(source.name.ToLowerInvariant(), tub, part);
                        if (finish == Finish.Original) continue;
                        // Only the curved paint and tires require mesh-specific projection.
                        Mesh shape = finish is Finish.Enamel or Finish.Tire ? filter.sharedMesh : null;
                        var key = (source.color, source.mainTexture, shape, finish);
                        if (!cache.TryGetValue(key, out var mat))
                        {
                            mat = Own(new Material(source) { name = "JunkRace · " + finish + " · " + source.name });
                            mat.SetFloat("_ObjectFinish", (float)finish);
                            mat.SetTexture("_PartGrain", _grain);
                            mat.SetFloat("_RampSoftness", .48f);
                            mat.SetFloat("_AmbientStrength", .52f);
                            mat.SetFloat("_SpecStrength", finish == Finish.Steel ? .105f : finish == Finish.Enamel ? .065f : .009f);
                            mat.SetFloat("_RimStrength", finish == Finish.Tire ? .012f : .045f);
                            mat.SetColor("_ShadowColor", new Color(.32f,.335f,.42f));
                            if (shape) SetProjection(mat, shape.bounds);
                            if (finish == Finish.Enamel) mat.color = new Color(.96f,.862f,.715f);
                            if (finish == Finish.Tire) mat.color = new Color(.197f,.183f,.172f);
                            if (finish == Finish.Oxide) mat.color = new Color(.485f,.278f,.15f);
                            if (finish == Finish.Edge) mat.color = new Color(.585f,.479f,.373f);
#if UNITY_EDITOR
                            if (System.IO.File.Exists("Temp/CarCheck.request")) CarCheck.original[mat] = source;
#endif
                            cache.Add(key, mat);
                        }
                        slots[i] = mat;
                        changed = true;
                    }
                    if (changed) renderer.sharedMaterials = slots;
                }
            }
        }

        static Finish Classify(string label, bool tub, Part part)
        {
            if (tub && (label.Contains("mint") || label.Contains("cream"))) return Finish.Enamel;
            if (label.Contains("oxide")) return Finish.Oxide;
            if (label.Contains("exposed edge") || label.Contains("rubbed finish")) return Finish.Edge;
            if (label.Contains("rubber")) return part is WheelPart ? Finish.Tire : Finish.Fabric;
            if (label.Contains("steel") || label.Contains("alloy") || label.Contains("silver")) return Finish.Steel;
            if (part is SeatPart && (label.Contains("navy") || label.Contains("foam") || label.Contains("blue"))) return Finish.Fabric;
            if (part is ChassisFrame or EnginePart or WheelPart && label.StartsWith("jr ")) return Finish.Paint;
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
