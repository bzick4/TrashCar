using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    // One mesh per fitted frame. Keep the original load-bearing cradle and its body pads.
    static class ChassisRails
    {
        public static void Build(Mesh mesh, ChassisConfig cfg)
        {
            var vertices = new List<Vector3>(640);
            var uv = new List<Vector2>(640);
            var indices = new List<int>(960);

            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int i = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
                float u = Vector3.Distance(a, b), v = Vector3.Distance(a, d);
                uv.Add(Vector2.zero); uv.Add(new Vector2(u, 0)); uv.Add(new Vector2(u, v)); uv.Add(new Vector2(0, v));
                indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
                indices.Add(i); indices.Add(i + 2); indices.Add(i + 3);
            }

            // Box profiles for the heavy frames, octagonal tubing for the racers.
            string model = cfg.chassisModel;
            int sides = model is "flamingo_roadster" or "bathtub_buggy" ? 8 : 4;
            void Beam(Vector3 a, Vector3 b, float radius, bool embedded = false)
            {
                if ((a - b).sqrMagnitude < .000001f) return;
                Vector3 axis = (b-a).normalized;
                Vector3 right = Vector3.Cross(Mathf.Abs(axis.y) > .99f ? Vector3.forward : Vector3.up, axis).normalized;
                Vector3 up = Vector3.Cross(axis, right);
                float scale = radius / Mathf.Cos(Mathf.PI / sides);
                Vector3 Offset(int index)
                {
                    float angle = (index % sides + .5f) * 2 * Mathf.PI / sides;
                    return (right * Mathf.Cos(angle) + up * Mathf.Sin(angle))*scale;
                }
                for (int i = 0; i < sides; i++)
                {
                    var p = Offset(i);
                    var q = Offset(i + 1);
                    Quad(a + p, a + q, b + q, b + p);
                }
                if (embedded) return;
                for (int i = 1; i < sides-1; i += 2)
                {
                    Quad(a + Offset(0), a + Offset(i + 2), a + Offset(i + 1), a + Offset(i));
                    Quad(b + Offset(0), b + Offset(i), b + Offset(i + 1), b + Offset(i + 2));
                }
            }

            void Side(Vector3 front, Vector3 rear, Vector3 middle)
            {
                Vector3 f = cfg.Extend(front), r = cfg.Extend(rear);
                var outwards = Vector3.right * Mathf.Sign(f.x);
                var lift = Vector3.up;
                float width = cfg.extraPerSide;
                Vector3 Along(float t) => Vector3.Lerp(f,r,t);
                Beam(front, f, .046f);
                Beam(rear, r, .046f);
                if (middle != Vector3.zero)
                {
                    var m = cfg.Extend(middle, true);
                    Beam(middle, m, .052f);
                    if (width <= 0) return;
                    // Heavy six-wheel walking beam with a raised truss over each bogie.
                    Beam(f,m,.062f); Beam(m,r,.062f);
                    void Truss(Vector3 a, Vector3 b)
                    {
                        var peak = (a+b)*.5f + lift*.19f;
                        Beam(a,peak,.032f,true); Beam(peak,b,.032f,true);

                    }
                    Truss(f,m); Truss(m,r);
                    return;
                }
                if (width <= 0) return;
                void Dogleg(Vector3 a, Vector3 b, float radius)
                {
                    Beam(f,a,radius); Beam(a,b,radius); Beam(b,r,radius);
                }
                switch (model)
                {
                    case "pallet_frame": // Forklift runners and transverse outriggers
                        Beam(f,r,.061f);
                        Beam(front,front+outwards*width,.044f);
                        Beam(rear,rear+outwards*width,.044f);
                        Beam(Along(.5f), (front+rear)*.5f,.035f);
                        break;
                    case "sofa_kart": // Swept armrests and a triangulated rear hoop
                        var elbow = Along(.29f)+lift*.16f;
                        var shoulder = Along(.76f)+lift*.23f;
                        Dogleg(elbow,shoulder,.048f);
                        Beam(front,elbow,.035f); Beam(rear,shoulder,.035f);
                        Beam(shoulder,Along(.9f)+lift*.62f,.034f);
                        Beam(Along(.9f)+lift*.62f,r,.035f);
                        break;
                    case "cabinet_hauler": // Deep riveted ladder truss
                        Beam(f,r,.054f);
                        var a = Along(.20f)+lift*.21f;
                        var b = Along(.80f)+lift*.21f;
                        Dogleg(a,b,.035f);
                        Beam(a,Along(.5f),.032f); Beam(b,Along(.5f),.032f);
                        break;
                    case "table_frame": // Trestles with crossed stays
                        var near = Along(.28f)+lift*.215f;
                        var far = Along(.72f)+lift*.215f;
                        Beam(f,near,.044f); Beam(f+outwards*.031f,far+outwards*.031f,.029f);
                        Beam(r,far,.044f); Beam(r-outwards*.031f,near-outwards*.031f,.029f);
                        Beam(near,front,.035f); Beam(far,rear,.035f);
                        break;
                    case "bathtub_buggy": // Twin raised running boards
                        Dogleg(Along(.22f)+lift*.12f,Along(.78f)+lift*.12f,.048f);
                        Beam(Along(.22f)+lift*.12f,front,.031f);
                        Beam(Along(.78f)+lift*.12f,rear,.031f);
                        break;
                    case "flamingo_roadster": // Faceted ring cradle
                        var crown = Along(.5f)+lift*.17f+outwards*width*.42f;
                        var p = Along(.27f)+lift*.105f;
                        var q = Along(.73f)+lift*.105f;
                        Beam(f,p,.044f); Beam(p,crown,.044f);
                        Beam(crown,q,.044f); Beam(q,r,.044f);
                        Beam(front,p,.028f); Beam(rear,q,.028f);
                        break;
                    case "surfboard_racer":
                        Dogleg(Along(.32f)-outwards*width*.38f,Along(.78f)+lift*.085f,.033f);
                        break;
                    case "door_flatbed":
                        Beam(f,r,.039f);
                        Beam(front,Along(.39f),.031f); Beam(rear,Along(.61f),.031f);
                        break;
                    case "fishing_boat_chassis": // Upswept bow
                        var bow = Along(.32f)+lift*.14f;
                        Beam(f,bow,.04f); Beam(bow,r,.045f);
                        break;
                    case "cart_frame_low":
                        Beam(f,Along(.77f),.029f);
                        Beam(Along(.77f),r,.042f);
                        Beam(rear,Along(.77f),.03f);
                        break;
                    default: Beam(f,r,.046f); break;
                }
            }

            Side(cfg.wheelFrontLeft, cfg.wheelRearLeft, cfg.wheelMiddleLeft);
            Side(cfg.wheelFrontRight, cfg.wheelRearRight, cfg.wheelMiddleRight);
            if (cfg.extraPerEnd > 0)
            {
                var fl = cfg.Extend(cfg.wheelFrontLeft);
                var fr = cfg.Extend(cfg.wheelFrontRight);
                var rl = cfg.Extend(cfg.wheelRearLeft);
                var rr = cfg.Extend(cfg.wheelRearRight);
                Beam(fl,fr,.042f); Beam(rl,rr,.042f);
                if (model == "sofa_kart" && cfg.extraPerSide > 0)
                    Beam(Vector3.Lerp(fl,rl,.90f)+Vector3.up*.62f,Vector3.Lerp(fr,rr,.90f)+Vector3.up*.62f,.035f);
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
        }
    }
}
