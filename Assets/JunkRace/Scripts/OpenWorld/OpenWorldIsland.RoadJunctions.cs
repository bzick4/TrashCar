using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        readonly struct RoadArm
        {
            public readonly Vector2 Direction;
            public readonly float HalfWidth;

            public RoadArm(Vector2 direction, float halfWidth)
            {
                Direction = direction;
                HalfWidth = halfWidth;
            }
        }

        void BuildRoundedJunctions(List<(List<Vector3> points, float width)> roads,
            Material[] materials, RoadSurfaceUnion surface)
        {
            var nodes = new List<Vector2>();
            var bounds = new Rect[roads.Count];
            for (int r = 0; r < roads.Count; r++)
            {
                var points = roads[r].points;
                Vector2 min = Plan(points[0]), max = min;
                foreach (var point in points)
                {
                    min = Vector2.Min(min, Plan(point));
                    max = Vector2.Max(max, Plan(point));
                }
                bounds[r] = Rect.MinMaxRect(min.x - 0.13f, min.y - 0.13f, max.x + 0.13f, max.y + 0.13f);
            }

            for (int first = 0; first < roads.Count; first++)
            for (int second = first + 1; second < roads.Count; second++)
            {
                if (!bounds[first].Overlaps(bounds[second])) continue;
                var a = roads[first].points;
                var b = roads[second].points;
                for (int i = 1; i < a.Count; i++)
                for (int j = 1; j < b.Count; j++)
                {
                    if (!RoadIntersection(Plan(a[i - 1]), Plan(a[i]), Plan(b[j - 1]), Plan(b[j]), out var center))
                        continue;
                    if (nodes.Exists(node => (node - center).sqrMagnitude < 16f)) continue;
                    nodes.Add(center);
                }
            }

            foreach (var center in nodes)
            {
                // Keep special transitions in the existing railway, water and yard geometry.
                if (Layout.RailAtRoadLevel(center, Layout.RoadSurfaceHeight(center, 0.16f), 14f) || Layout.InRiver(center)) continue;
                if (Layout.MainYardDistance(center) < 95f || NearRockPass(center)) continue;
                bool atYard = false;
                for (int i = 0; i < 4; i++)
                    atYard |= (Layout.RegionalYard(i) - center).sqrMagnitude < 55f * 55f;
                if (atYard) continue;

                var arms = new List<RoadArm>();
                for (int r = 0; r < roads.Count; r++)
                {
                    if (!bounds[r].Contains(center)) continue;
                    var (points, width) = roads[r];
                    for (int i = 1; i < points.Count; i++)
                    {
                        var a = Plan(points[i - 1]);
                        var b = Plan(points[i]);
                        var delta = b - a;
                        if (delta.sqrMagnitude < 0.01f) continue;
                        float t = Mathf.Clamp01(Vector2.Dot(center - a, delta) / delta.sqrMagnitude);
                        if ((center - (a + delta * t)).sqrMagnitude > 0.015f) continue;
                        // Use the local tangent on each side, including both sides of a closed ring.
                        if (t > 0.02f) AddArm(-delta.normalized, width);
                        if (t < 0.98f) AddArm(delta.normalized, width);
                    }
                }
                if (arms.Count < 3) continue;
                arms.Sort((a, b) => Mathf.Atan2(a.Direction.y, a.Direction.x)
                    .CompareTo(Mathf.Atan2(b.Direction.y, b.Direction.x)));
                for (int i = 0; i < arms.Count; i++)
                    AddJunctionFillet(center, arms[i], arms[(i + 1) % arms.Count], materials, surface);

                void AddArm(Vector2 direction, float width)
                {
                    if (!arms.Exists(arm => Vector2.Dot(arm.Direction, direction) > 0.985f))
                        arms.Add(new RoadArm(direction, width));
                }
            }
        }

        bool NearRockPass(Vector2 point)
        {
            const float clearance = 28f;
            foreach (var pass in Layout.RockPasses)
            {
                Vector2 axis = pass.Exit - pass.Enter;
                float t = Mathf.Clamp01(Vector2.Dot(point - pass.Enter, axis) / axis.sqrMagnitude);
                if ((point - pass.Enter - axis * t).sqrMagnitude < clearance * clearance) return true;
            }
            return false;
        }

        void AddJunctionFillet(Vector2 center, RoadArm a, RoadArm b, Material[] materials, RoadSurfaceUnion surface)
        {
            float angle = Cross(a.Direction, b.Direction);
            if (angle < 0.16f) return;
            var edgeA = center + Vector2.Perpendicular(a.Direction) * (a.HalfWidth);
            var edgeB = center - Vector2.Perpendicular(b.Direction) * (b.HalfWidth);
            var corner = edgeA + a.Direction * (Cross(edgeB - edgeA, b.Direction) / angle);
            if ((corner - center).sqrMagnitude > 16f * 16f) return;

            // The quadratic is tangent to both pavement edges. The fan closes
            // the inside corner and Trim welds its height to the existing lanes.
            float reach = Mathf.Lerp(5f, 12f, angle);
            var start = corner + a.Direction * reach;
            var end = corner + b.Direction * reach;
            const int steps = 10;
            var vertices = new Vector3[steps + 2];
            var uv = new Vector2[vertices.Length];
            var indices = new int[steps * 3];
            SetVertex(0, center);
            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps;
                SetVertex(i + 1, Vector2.Lerp(Vector2.Lerp(start, corner, t), Vector2.Lerp(corner, end, t), t));
                if (i == steps) break;
                indices[i * 3 + 1] = i + 2;
                indices[i * 3 + 2] = i + 1;
            }

            var mesh = Own(new Mesh { name = "Дорога острова · скругление", vertices = vertices, uv = uv, triangles = indices });
            mesh.RecalculateNormals();
            surface.Trim(mesh);
            if (mesh.vertexCount == 0) return;
            var node = new GameObject(mesh.name);
            node.transform.SetParent(transform, false);
            node.AddComponent<MeshFilter>().sharedMesh = mesh;
            node.AddComponent<MeshRenderer>().sharedMaterial = materials[(int)Layout.Biome(center) - 1];
            node.AddComponent<MeshCollider>().sharedMesh = mesh;

            void SetVertex(int index, Vector2 p)
            {
                vertices[index] = new Vector3(p.x, Layout.RoadSurfaceHeight(p, 0.16f), p.y);
                uv[index] = new Vector2(0.5f + Vector2.Dot(p - corner, Vector2.Perpendicular(a.Direction)) / 110f,
                    Vector2.Dot(p, a.Direction) / 9f);
            }
        }

        static bool RoadIntersection(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 center)
        {
            center = default;
            if (Mathf.Max(a.x, b.x) + 0.02f < Mathf.Min(c.x, d.x) ||
                Mathf.Max(c.x, d.x) + 0.02f < Mathf.Min(a.x, b.x) ||
                Mathf.Max(a.y, b.y) + 0.02f < Mathf.Min(c.y, d.y) ||
                Mathf.Max(c.y, d.y) + 0.02f < Mathf.Min(a.y, b.y)) return false;
            var ab = b - a;
            var cd = d - c;
            float denominator = Cross(ab, cd);
            if (Mathf.Abs(denominator) < 0.01f) return false;
            float t = Cross(c - a, cd) / denominator;
            float u = Cross(c - a, ab) / denominator;
            if (t < -0.001f || t > 1.001f || u < -0.001f || u > 1.001f) return false;
            center = a + ab * Mathf.Clamp01(t);
            return true;
        }

        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        static Vector2 Plan(Vector3 point) => new Vector2(point.x, point.z);
    }
}
