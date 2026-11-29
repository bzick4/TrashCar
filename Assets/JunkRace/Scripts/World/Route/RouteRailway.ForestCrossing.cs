using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JunkRace
{
    public sealed partial class RouteRailway
    {
        Material railBedMaterial;
        Material tunnelLining;
        Material vergeGrass;
        readonly List<Vector3> crossingBedCenters = new();
        Bounds crossingBedBounds;

        internal void DressForestCrossing(RouteMap map)
        {
            var shader = Resources.Load<Shader>("Environment/RailBed");
            if (shader == null) return;

            foreach (var crossing in crossings)
            {
                if (crossing.Biome != Biome.Forest || !map.Nearest(crossing.Pos, true, out var road)
                    || !road.Sample.Road || road.Sample.Bridge) continue;

                float along = Mathf.Clamp(NearestRailDistance(crossing.Pos), 0f, rail.Length);
                BuildRailBed(map, along, shader);
                break;
            }
        }

        float NearestRailDistance(Vector3 point)
        {
            float nearest = float.PositiveInfinity, along = 0f;
            for (int i = 0; i < rail.Samples.Count - 1; i++)
            {
                var start = rail.Samples[i].Pos;
                var delta = rail.Samples[i + 1].Pos - start;
                float t = Mathf.Clamp01(Vector3.Dot(point - start, delta) / Mathf.Max(delta.sqrMagnitude, 0.001f));
                float distance = (point - start - delta * t).sqrMagnitude;
                if (distance >= nearest) continue;
                nearest = distance;
                along = Mathf.Lerp(rail.Dist[i], rail.Dist[i + 1], t);
            }
            return along;
        }

        void BuildRailBed(RouteMap map, float crossingDistance, Shader shader)
        {
            const float reach = 31f, step = 0.8f;
            float start = Mathf.Max(0f, crossingDistance - reach);
            float end = Mathf.Min(rail.Length, crossingDistance + reach);
            int count = Mathf.CeilToInt((end - start) / step);
            if (count == 0) return;
            crossingBedCenters.Clear();

            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var colors = new List<Color>();
            var indices = new List<int>();
            var hits = new RaycastHit[12];
            float[] offsets = { -4.95f, -4.35f, -3.75f, -2.75f, -1.4f, 0f, 1.4f, 2.75f, 3.75f, 4.35f, 4.95f };
            for (int row = 0; row <= count; row++)
            {
                float distance = Mathf.Lerp(start, end, row / (float)count);
                float endFade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(row, count - row) / 8f));
                Pose(distance, 0f, out var center, out var rotation);
                if (endFade >= 0.55f) crossingBedCenters.Add(center);
                for (int column = 0; column < offsets.Length; column++)
                {
                    float offset = offsets[column];
                    if (Mathf.Abs(offset) > 4f)
                        offset += Mathf.Sin(distance * 1.46f + column) * 0.19f;
                    var point = center + (rotation * Vector3.right) * offset;
                    bool onSurface = SampleRailBed(point, hits, out float ground);
                    bool onRoad = map.Nearest(point, true, out var road) && road.Distance < road.Sample.HalfWidth
                        && Mathf.Abs(point.y - road.Sample.Pos.y) < 0.4f;
                    float deck = onRoad ? Mathf.Clamp01((road.Sample.HalfWidth - road.Distance) / 0.95f) : 0f;
                    float sideFade = Mathf.Clamp01((4.9f - Mathf.Abs(offset)) / 0.9f);
                    point.y = onSurface ? ground + 0.022f : point.y - 0.02f;
                    vertices.Add(point);
                    uv.Add(new Vector2(distance, offset));
                    colors.Add(new Color(deck, 0f, 0f, onSurface ? sideFade * endFade * 0.97f : 0f));
                    if (row == 0 || column == 0) continue;
                    int a = vertices.Count - 1;
                    int b = a - offsets.Length;
                    indices.Add(b - 1); indices.Add(a - 1); indices.Add(a);
                    indices.Add(b - 1); indices.Add(a); indices.Add(b);
                }
            }

            var mesh = new Mesh { name = "Щебень и настил лесного переезда" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0);
            crossingBedBounds = mesh.bounds;
            crossingBedBounds.Expand(Vector3.up * 1.1f);
            trackMeshes.Add(mesh);
            var go = new GameObject(mesh.name);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            railBedMaterial = new Material(shader) { name = "Щебень и дерево переезда" };
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = railBedMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            BuildVergeGrass(map, go.transform, start, end, hits);
        }

        internal bool IsWoodenCrossing(Vector3 point)
        {
            if (!crossingBedBounds.Contains(point)) return false;
            const float visibleBedHalfWidth = 4.15f;
            for (int i = 1; i < crossingBedCenters.Count; i++)
            {
                var a = crossingBedCenters[i - 1];
                var delta = crossingBedCenters[i] - a;
                var offset = point - a;
                delta.y = offset.y = 0f;
                float t = Mathf.Clamp01(Vector3.Dot(offset, delta) / Mathf.Max(delta.sqrMagnitude, 0.001f));
                if ((offset - delta * t).sqrMagnitude > visibleBedHalfWidth * visibleBedHalfWidth) continue;
                if (Mathf.Abs(point.y - Mathf.Lerp(a.y, crossingBedCenters[i].y, t)) < 0.34f) return true;
            }
            return false;
        }

        void BuildVergeGrass(RouteMap map, Transform parent, float start, float end, RaycastHit[] hits)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (float along = start + 4f; along < end - 3f; along += 3.1f)
            {
                Pose(along, 0f, out var center, out var rotation);
                for (int side = -1; side <= 1; side += 2)
                {
                    float variation = Mathf.Sin(along * 2.35f + side * 1.7f);
                    if (variation < -0.35f) continue;
                    var point = center + rotation * Vector3.right * (side * (4.65f + variation * 0.65f));
                    if (!map.IsClear(point, 0.8f) || !SampleRailBed(point, hits, out float height)) continue;
                    point.y = height - 0.015f;
                    for (int blade = 0; blade < 4; blade++)
                    {
                        float angle = blade * 1.45f + along;
                        var lean = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                        var tangent = Vector3.Cross(Vector3.up, lean);
                        var foot = point + lean * 0.15f;
                        int n = vertices.Count;
                        vertices.Add(foot - tangent * 0.068f);
                        vertices.Add(foot + tangent * 0.068f);
                        vertices.Add(foot + lean * 0.15f + Vector3.up * (0.18f + blade * 0.055f));
                        triangles.Add(n); triangles.Add(n + 1); triangles.Add(n + 2);
                        triangles.Add(n); triangles.Add(n + 2); triangles.Add(n + 1);
                    }
                }
            }
            if (triangles.Count == 0) return;
            var mesh = new Mesh { name = "Трава у щебня" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            var normals = new Vector3[vertices.Count];
            for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.up;
            mesh.normals = normals;
            trackMeshes.Add(mesh);
            var go = new GameObject(mesh.name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            vergeGrass = new Material(concrete) { name = "Сухая трава у рельсов", color = new Color(0.36f, 0.42f, 0.22f) };
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = vergeGrass;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        static bool SampleRailBed(Vector3 point, RaycastHit[] hits, out float height)
        {
            int count = Physics.RaycastNonAlloc(point + Vector3.up * 0.7f, Vector3.down, hits, 1.6f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            height = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                var hit = hits[i];
                string surface = hit.collider.name;
                if (hit.normal.y < 0.7f || hit.point.y > point.y + 0.33f ||
                    !(surface.StartsWith("Земля_") || surface.StartsWith("Дорога_"))) continue;
                height = Mathf.Max(height, hit.point.y);
            }
            return !float.IsNegativeInfinity(height);
        }

        static void FillPortalFace(List<Vector3> vertices, List<int> indices)
        {
            // A continuous rock face follows the existing roof silhouette down to the lintels.
            int front = vertices.Count - 7;
            const float openingEdge = 5.55f, lintel = 6.45f;
            for (int i = 0; i < 6; i++)
            {
                var left = vertices[front + i];
                var right = vertices[front + i + 1];
                AddSpan(left.x, Mathf.Min(right.x, -openingEdge), 0f);
                AddSpan(Mathf.Max(left.x, -openingEdge), Mathf.Min(right.x, openingEdge), lintel);
                AddSpan(Mathf.Max(left.x, openingEdge), right.x, 0f);

                void AddSpan(float x0, float x1, float bottom)
                {
                    if (x1 <= x0) return;
                    float y0 = Mathf.Lerp(left.y, right.y, Mathf.InverseLerp(left.x, right.x, x0));
                    float y1 = Mathf.Lerp(left.y, right.y, Mathf.InverseLerp(left.x, right.x, x1));
                    int first = vertices.Count;
                    float z = left.z + 0.025f;
                    vertices.Add(new Vector3(x0, Mathf.Min(bottom, y0 - 0.01f), z));
                    vertices.Add(new Vector3(x1, Mathf.Min(bottom, y1 - 0.01f), z));
                    vertices.Add(new Vector3(x1, y1, z));
                    vertices.Add(new Vector3(x0, y0, z));
                    indices.Add(first); indices.Add(first + 1); indices.Add(first + 2);
                    indices.Add(first); indices.Add(first + 2); indices.Add(first + 3);
                }
            }
        }

        void BuildTunnelLining(Transform tunnel)
        {
            tunnelLining = new Material(concrete) { name = "Камень внутри портала", color = new Color(0.125f, 0.135f, 0.13f) };
            tunnelLining.SetFloat("_NoiseStrength", 0.15f);
            var lining = new GameObject("Тёмные своды");
            lining.transform.SetParent(tunnel, false);
            for (int track = 0; track < TrackCount; track++)
            {
                float x = TrackOffset(track);
                CoverPiece(lining.transform, new Vector3(x, 7.04f, PortalDepth * 0.5f - 1f),
                    new Vector3(5.55f, 0.35f, PortalDepth - 3f), tunnelLining);
                for (int side = -1; side <= 1; side += 2)
                    CoverPiece(lining.transform, new Vector3(x + side * 2.7f, 3.4f, PortalDepth * 0.5f - 1f),
                        new Vector3(0.27f, 6.85f, PortalDepth - 3f), tunnelLining);
            }
        }
    }
}
