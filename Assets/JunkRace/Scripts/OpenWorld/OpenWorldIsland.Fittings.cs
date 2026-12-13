using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using static UnityEngine.Vector3;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        Material _fittingMaterial;
        readonly Dictionary<ChassisConfig, (Hash128 layout, Mesh mesh)> _railFittings = new();

        internal void FitRailHardware(Transform rails, ChassisConfig cfg)
        {
            if (!_fittingMaterial) return;
            // The inspector can move sockets while several vehicles share the same design.
            var layout = Hash128.Compute(cfg.chassisModel);
            layout.Append(ref cfg.extraPerSide);
            layout.Append(ref cfg.extraPerEnd);
            layout.Append(ref cfg.wheelFrontLeft);
            layout.Append(ref cfg.wheelFrontRight);
            layout.Append(ref cfg.wheelRearLeft);
            layout.Append(ref cfg.wheelRearRight);
            layout.Append(ref cfg.wheelMiddleLeft);
            layout.Append(ref cfg.wheelMiddleRight);
            _railFittings.TryGetValue(cfg, out var cached);
            var mesh = cached.mesh;
            if (layout != cached.layout)
            {
                if (!mesh) mesh = Own(new Mesh());
                new Fittings().Rails(cfg, mesh);
                _railFittings[cfg] = (layout, mesh);
            }
            if (mesh || rails.Find("Workshop fittings")) SetHardware(rails, mesh);
        }

        void SetHardware(Transform parent, Mesh mesh)
        {
            var existing = parent.Find("Workshop fittings");
            if (existing)
            {
                existing.GetComponent<MeshFilter>().sharedMesh = mesh;
                return;
            }
            var go = new GameObject("Workshop fittings") { layer = parent.gameObject.layer };
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _fittingMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        void FitHardware(Part[] parts)
        {
            // One material for the entire yard, one shared mesh per design.
            var palette = Own(new Texture2D(16, 1, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Workshop palette"
            });
            palette.SetPixels32(Fittings.Colors);
            palette.Apply(false, true);
            var material = Own(new Material(_Art.SurfaceShader) { name = "Workshop hardware", mainTexture = palette });
            material.SetFloat("_SpecStrength", .075f);
            material.SetFloat("_RimStrength", .035f);
            material.SetFloat("_AmbientStrength", .48f);
            material.SetFloat("_RampSoftness", .44f);
            _fittingMaterial = material;
            var cache = new Dictionary<string, Mesh>();
            foreach (var part in parts)
            {
                if (part is ChassisFrame || (part is not WheelPart && part.Category != PartCategory.Hull)) continue;
                Transform parent = part is WheelPart wheel ? wheel.VisualRoot : part.transform;
                if (!parent || parent.Find("Workshop fittings")) continue;
                if (!cache.TryGetValue(part.DisplayName, out Mesh mesh))
                {
                    mesh = new Fittings().Build(part.DisplayName);
                    if (mesh) Own(mesh);
                    cache.Add(part.DisplayName, mesh);
                }
                if (!mesh) continue;
                SetHardware(parent, mesh);
            }
        }

        // Coordinates are local to the original hull or rotating wheel pivot.
        sealed partial class Fittings
        {
            enum Tone { Black, Iron, Rust, Steel, Zinc, Brass, Orange, Ivory, Tire, Dust, Rope, Wine, Stitch, Pink, Teal, Wood }
            internal static readonly Color32[] Colors =
            {
                new(41,32,28,255), new(71,61,56,255), new(128,68,39,255), new(123,115,103,255),
                new(184,167,140,255), new(184,123,54,255), new(213,86,19,255), new(241,214,174,255),
                new(56,48,42,255), new(83,68,53,255), new(204,157,92,255), new(120,49,32,255),
                new(241,171,108,255), new(196,81,106,255), new(33,99,97,255), new(102,58,33,255)
            };
            readonly List<Vector3> _vertices = new();
            readonly List<int> _indices = new();
            readonly List<Vector2> _uv = new();

            public Mesh Build(string design)
            {
                if (!Wheel(design)) Hull(design);
                return FinishMesh(design);
            }

            public Mesh Rails(ChassisConfig cfg, Mesh target)
            {
                string model = cfg.chassisModel;
                Tone accent = model switch
                {
                    "sofa_kart" => Tone.Wine, "table_frame" => Tone.Teal,
                    "pallet_frame" => Tone.Brass, "cabinet_hauler" => Tone.Rust,
                    "bathtub_buggy" => Tone.Ivory, "flamingo_roadster" => Tone.Pink,
                    "surfboard_racer" => Tone.Teal, "door_flatbed" => Tone.Wood,
                    "fishing_boat_chassis" => Tone.Teal, "cart_frame_low" => Tone.Wine,
                    _ => Tone.Orange
                };
                void End(Vector3 left, Vector3 rightPoint)
                {
                    if (cfg.extraPerEnd <= 0) return;
                    var a = cfg.Extend(left);
                    var b = cfg.Extend(rightPoint);
                    var center = (a+b)*.5f;
                    var n = forward*Mathf.Sign(center.z);
                    // Upper surface coincides with PlacePowerMount.
                    Block(center+up*.031f,.42f,.044f,.30f,Tone.Brass);
                    if (model is "cart_frame_low" or "construction_skip_chassis") return;
                    Block(center+n*.148f,.45f,.085f,.035f,accent);
                    if (model == "fishing_boat_chassis") return;
                    for (int i=-1;i<=1;i+=2)
                    {
                        var edge = center+right*(i*.175f);
                        Block(edge+up*.057f,.033f,.012f,.218f,Tone.Iron);
                        var hub = Lerp(a,b,.5f+i*.39f);
                        Block(hub,.104f,.119f,.118f,accent);
                        Pin(hub+up*.057f,up,.028f,.018f,Tone.Iron,Tone.Zinc,4);
                    }
                }
                End(cfg.wheelFrontLeft,cfg.wheelFrontRight);
                End(cfg.wheelRearLeft,cfg.wheelRearRight);

                void Side(Vector3 front, Vector3 rear)
                {
                    if (cfg.extraPerSide <= 0) return;
                    var f = cfg.Extend(front);
                    var r = cfg.Extend(rear);
                    var side = right*Mathf.Sign(f.x);
                    Vector3 At(float t) => Lerp(f,r,t);
                    void Collar(Vector3 p)
                    {
                        Block(p,.123f,.13f,.145f,accent);
                        Pin(p+side*.06f,side,.031f,.017f,Tone.Iron,Tone.Zinc);
                    }
                    switch(model)
                    {
                        case "sofa_kart":
                            Collar(At(.29f)+up*.16f); Collar(At(.76f)+up*.23f);
                            Bar(At(.9f)+up*.62f,At(.9f)+up*.62f-side*.24f,.059f,accent);
                            break;
                        case "pallet_frame":
                            foreach (float t in new[]{.22f,.5f,.78f})
                            {
                                Block(At(t),.148f,.15f,.23f,accent);
                                Block(At(t)+side*.074f,.013f,.11f,.058f,Tone.Black);
                            }
                            break;
                        case "table_frame":
                            Collar(At(.28f)+up*.215f); Collar(At(.72f)+up*.215f);
                            Pin(At(.5f)+up*(.215f*.5f/.72f)-side*.053f,side,.077f,.112f,Tone.Iron,accent,8);
                            break;
                        case "cabinet_hauler":
                            Collar(At(.2f)+up*.21f); Collar(At(.8f)+up*.21f);
                            Block(At(.5f)+up*.028f,.145f,.18f,.255f,accent);
                            Bolt(At(.5f)+up*.028f+side*.074f,side,.035f);
                            break;
                        case "flamingo_roadster":
                            Collar(At(.5f)+up*.17f+side*cfg.extraPerSide*.42f);
                            Collar(At(.27f)+up*.105f); Collar(At(.73f)+up*.105f);
                            break;
                        case "bathtub_buggy":
                            Block(At(.5f)+up*.146f,.165f,.055f,Distance(f,r)*.52f,accent);
                            for(int i=-1;i<=1;i++) Block(At(.5f+i*.14f)+up*.175f,.15f,.012f,.077f,Tone.Tire);
                            break;
                        case "door_flatbed":
                            for(int i=0;i<3;i++) Block(At(.25f+i*.25f),.117f,.116f,.21f,accent);
                            break;
                        case "surfboard_racer":
                            Collar(At(.32f)-side*cfg.extraPerSide*.38f);
                            Collar(At(.78f)+up*.085f);
                            break;
                        case "cart_frame_low": Block(At(.77f),.11f,.12f,.18f,accent); break;
                        case "fishing_boat_chassis": Block(At(.32f)+up*.14f,.12f,.13f,.21f,accent); break;
                        case "construction_skip_chassis": Block(cfg.Extend(front.x<0 ? cfg.wheelMiddleLeft : cfg.wheelMiddleRight,true),.16f,.16f,.25f,accent); break;
                    }
                }
                Side(cfg.wheelFrontLeft,cfg.wheelRearLeft);
                Side(cfg.wheelFrontRight,cfg.wheelRearRight);
                return FinishMesh(cfg.name, target);
            }

            Mesh FinishMesh(string design, Mesh target = null)
            {
                if (target) target.Clear();
                if (_vertices.Count == 0) return null;
                var mesh = target ? target : new Mesh();
                mesh.name = "Fittings · " + design;
                mesh.SetVertices(_vertices);
                mesh.SetUVs(0, _uv);
                mesh.SetTriangles(_indices, 0);
                mesh.RecalculateNormals();
                // HullShape uses readable vertices for attachment tests. Decoration is visual only.
                if (!target) mesh.UploadMeshData(true);
                return mesh;
            }

            void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Tone paint)
            {
                int i = _vertices.Count;
                _vertices.Add(a); _vertices.Add(b); _vertices.Add(c); _vertices.Add(d);
                var uv = new Vector2(((int)paint + .5f) / 16, .5f);
                for (int j = 0; j < 4; j++) _uv.Add(uv);
                _indices.Add(i); _indices.Add(i+1); _indices.Add(i+2);
                _indices.Add(i); _indices.Add(i+2); _indices.Add(i+3);
            }

            // The three half-axes form a right-handed basis.
            void Box(Vector3 p, Vector3 x, Vector3 y, Vector3 z, Tone paint)
            {
                void Side(Vector3 a, Vector3 b, Vector3 c) =>
                    Face(p+c-a-b, p+c+a-b, p+c+a+b, p+c-a+b, paint);
                Side(x,y,z); Side(-x,y,-z);
                Side(y,z,x); Side(-y,z,-x);
                Side(z,x,y); Side(-z,x,-y);
            }

            void Block(Vector3 p, float x, float y, float z, Tone paint) =>
                Box(p, right*(x*.5f), up*(y*.5f), forward*(z*.5f), paint);

            static Vector3 Circle(int i, int count)
            {
                float angle = 2 * Mathf.PI * i / count;
                return new Vector3(0, Mathf.Cos(angle), Mathf.Sin(angle));
            }

            // Faceted extrusion with a solid outer cap. The base is embedded in the model.
            void Pin(Vector3 p, Vector3 axis, float radius, float height, Tone side, Tone cap, int count = 6)
            {
                var rotation = Quaternion.FromToRotation(right, axis);
                Vector3 end = p + axis.normalized * height;
                Vector3 a = rotation * up * radius;
                for (int i = 1; i <= count; i++)
                {
                    Vector3 b = rotation * Circle(i,count) * radius;
                    Face(p+a,p+b,end+b,end+a,side);
                    a = b;
                }
                Vector3 first = rotation * up * radius;
                for (int i = 1; i < count-1; i += 2)
                    Face(end+first,end+rotation*Circle(i,count)*radius,end+rotation*Circle(i+1,count)*radius,
                        end+rotation*Circle(i+2,count)*radius,cap);
            }

            void Bolt(Vector3 p, Vector3 n, float r)
            {
                Pin(p-n*r*.32f,n,r*1.38f,r*.52f,Tone.Black,Tone.Iron,8);
                Pin(p,n,r,r*.75f,Tone.Steel,Tone.Zinc);
            }

            void Bar(Vector3 a, Vector3 b, float radius, Tone paint) =>
                Pin(a,(b-a).normalized,radius,Distance(a,b),paint,paint);

            void Plate(Vector3 p, Vector3 x, Vector3 y, Tone paint, float r)
            {
                Vector3 n = Vector3.Cross(x,y).normalized;
                Box(p,x,y,n*r*.53f,paint);
                for (int i=-1; i<=1; i+=2)
                    for (int j=-1; j<=1; j+=2)
                        Bolt(p+x*(i*.75f)+y*(j*.66f)+n*r*.53f,n,r);
            }
        }
    }
}
