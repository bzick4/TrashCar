using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        // Subtract previously emitted triangles in XZ. The same cut mesh is used
        // for rendering and collision, and intersection vertices meet at road height.
        sealed class RoadSurfaceUnion
        {
            const float CellSize = 16f;
            const float AreaEpsilon = 0.0001f;

            readonly Dictionary<Vector2Int, List<int>> _Cells = new();
            readonly List<Face> _Faces = new();
            readonly HashSet<int> _Seen = new();
            readonly List<int> _Candidates = new();

            readonly struct Vertex
            {
                public readonly Vector3 Position;
                public readonly Vector2 UV;
                public readonly Vector3 Normal;

                public Vertex(Vector3 position, Vector2 uv, Vector3 normal)
                {
                    Position = position;
                    UV = uv;
                    Normal = normal;
                }
            }

            readonly struct Face
            {
                public readonly Vector3 A, B, C;
                public readonly Vector3 Min, Max;

                public Face(Vector3 a, Vector3 b, Vector3 c)
                {
                    A = a;
                    B = b;
                    C = c;
                    Min = Vector3.Min(a, Vector3.Min(b, c));
                    Max = Vector3.Max(a, Vector3.Max(b, c));
                }

                public bool IntersectsBounds(Face other) =>
                    Min.x < other.Max.x && Max.x > other.Min.x && Min.z < other.Max.z && Max.z > other.Min.z;
            }

            public void Trim(Mesh mesh)
            {
                var sourceVertices = mesh.vertices;
                var sourceUV = mesh.uv;
                var sourceNormals = mesh.normals;
                int sectionCount = mesh.subMeshCount;
                var vertices = new List<Vector3>(sourceVertices.Length);
                var uv = new List<Vector2>(sourceUV.Length);
                var normals = new List<Vector3>(sourceNormals.Length);
                var sections = new List<int>[sectionCount];
                for (int section = 0; section < sectionCount; section++)
                {
                    int[] indices = mesh.GetTriangles(section);
                    var triangles = sections[section] = new List<int>(indices.Length);
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                        var face = new Face(sourceVertices[a], sourceVertices[b], sourceVertices[c]);
                        if (Side(face.A, face.B, face.C) <= AreaEpsilon) continue;
                        FindCandidates(face);

                        var remaining = new List<List<Vertex>>(1)
                        {
                            new() { new(face.A, sourceUV[a], sourceNormals[a]), new(face.B, sourceUV[b], sourceNormals[b]), new(face.C, sourceUV[c], sourceNormals[c]) }
                        };
                        var next = new List<List<Vertex>>();
                        foreach (int candidate in _Candidates)
                        {
                            next.Clear();
                            foreach (var polygon in remaining) Subtract(polygon, _Faces[candidate], next);
                            (remaining, next) = (next, remaining);
                            if (remaining.Count == 0) break;
                        }

                        foreach (var polygon in remaining)
                        {
                            int first = vertices.Count;
                            bool used = false;
                            for (int j = 1; j + 1 < polygon.Count; j++)
                            {
                                var part = new Face(polygon[0].Position, polygon[j].Position, polygon[j + 1].Position);
                                if (Side(part.A, part.B, part.C) <= AreaEpsilon) continue;
                                triangles.Add(first);
                                triangles.Add(first + j);
                                triangles.Add(first + j + 1);
                                AddFace(part);
                                used = true;
                            }
                            if (!used) continue;
                            foreach (var vertex in polygon)
                            {
                                vertices.Add(vertex.Position);
                                uv.Add(vertex.UV);
                                normals.Add(vertex.Normal);
                            }
                        }
                    }
                }

                mesh.Clear();
                if (vertices.Count > ushort.MaxValue) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(vertices);
                mesh.SetUVs(0, uv);
                mesh.SetNormals(normals);
                mesh.subMeshCount = sectionCount;
                for (int section = 0; section < sectionCount; section++) mesh.SetTriangles(sections[section], section);
            }

            public void ClearGroundUnderPavement(TerrainData terrain, IslandLayout layout)
            {
                int resolution = terrain.heightmapResolution;
                float step = terrain.heightmapScale.x;
                float origin = -IslandLayout.HalfSize;
                var heights = terrain.GetHeights(0, 0, resolution, resolution);
                bool changed = false;
                foreach (var face in _Faces)
                {
                    // Find the heightmap cells touched by this triangle and cap their
                    // corners against the pavement plane. Terrain interpolates those
                    // corners, so falling between samples cannot bury the road.
                    int minX = Mathf.Max(0, Mathf.FloorToInt((face.Min.x - origin) / step));
                    int minZ = Mathf.Max(0, Mathf.FloorToInt((face.Min.z - origin) / step));
                    int maxX = Mathf.Min(resolution - 2, Mathf.FloorToInt((face.Max.x - origin) / step));
                    int maxZ = Mathf.Min(resolution - 2, Mathf.FloorToInt((face.Max.z - origin) / step));
                    Vector3 normal = Vector3.Cross(face.B - face.A, face.C - face.A);
                    for (int z = minZ; z <= maxZ; z++)
                    for (int x = minX; x <= maxX; x++)
                    {
                        var corner = new Vector3(origin + x * step, 0f, origin + z * step);
                        if (MissesCell(face.A, face.B, corner, step) ||
                            MissesCell(face.B, face.C, corner, step) ||
                            MissesCell(face.C, face.A, corner, step)) continue;

                        for (int dz = 0; dz <= 1; dz++)
                        for (int dx = 0; dx <= 1; dx++)
                        {
                            var at = new Vector2(corner.x + dx * step, corner.z + dz * step);
                            // Keep the terrain at the entrance used to place the gate and
                            // fit the road. Let the ordinary cut resume outside the apron.
                            if (layout.MainYardDistance(at) < 67f || InsideRegionalApron(at)) continue;
                            float plane = face.A.y - (normal.x * (corner.x + dx * step - face.A.x) +
                                normal.z * (corner.z + dz * step - face.A.z)) / normal.y;
                            // Ignore steep extrapolations from sliver triangles on joins.
                            float floor = Mathf.Max(plane, face.Min.y - 1.25f) - 0.065f;
                            float limit = (floor - HeightOrigin) / terrain.size.y;
                            if (heights[z + dz, x + dx] <= limit) continue;
                            heights[z + dz, x + dx] = limit;
                            changed = true;
                        }
                    }
                }
                if (changed) terrain.SetHeights(0, 0, heights);

                bool InsideRegionalApron(Vector2 point)
                {
                    for (int i = 0; i < 4; i++)
                        if ((point - layout.RegionalYard(i)).sqrMagnitude < 25f * 25f) return true;
                    return false;
                }
            }

            static bool MissesCell(Vector3 a, Vector3 b, Vector3 corner, float step)
            {
                // The corner that maximizes the signed distance to the edge.
                if (b.z > a.z) corner.x += step;
                if (b.x < a.x) corner.z += step;
                return Side(a, b, corner) < 0f;
            }

            static void Subtract(List<Vertex> polygon, Face face, List<List<Vertex>> output)
            {
                // A convex triangle is the intersection of three half planes.
                // Across each edge keep the outside and carry the inside forward.
                var inside = Clip(polygon, face.A, face.B);
                inside = Clip(inside, face.B, face.C);
                inside = Clip(inside, face.C, face.A);
                if (!HasArea(inside))
                {
                    output.Add(polygon);
                    return;
                }

                EmitOutside(face.A, face.B);
                EmitOutside(face.B, face.C);
                EmitOutside(face.C, face.A);

                void EmitOutside(Vector3 a, Vector3 b)
                {
                    var outside = Clip(polygon, a, b, keepInside: false);
                    if (HasArea(outside)) output.Add(outside);
                    polygon = Clip(polygon, a, b);
                }
            }

            static List<Vertex> Clip(List<Vertex> polygon, Vector3 a, Vector3 b, bool keepInside = true)
            {
                var result = new List<Vertex>(polygon.Count + 1);
                if (polygon.Count == 0) return result;
                var edge = new Vector2(b.x - a.x, b.z - a.z);
                var previous = polygon[polygon.Count - 1];
                float previousSide = Side(a, b, previous.Position);
                foreach (var current in polygon)
                {
                    float currentSide = Side(a, b, current.Position);
                    bool keepCurrent = keepInside ? currentSide >= 0f : currentSide <= 0f;
                    bool keepPrevious = keepInside ? previousSide >= 0f : previousSide <= 0f;
                    if (keepCurrent != keepPrevious)
                    {
                        float t = previousSide / (previousSide - currentSide);
                        Vector3 position = Vector3.LerpUnclamped(previous.Position, current.Position, t);
                        float along = Vector2.Dot(new Vector2(position.x - a.x, position.z - a.z), edge) / edge.sqrMagnitude;
                        if (along >= 0f && along <= 1f) position.y = Mathf.Lerp(a.y, b.y, along);
                        result.Add(new Vertex(position, Vector2.LerpUnclamped(previous.UV, current.UV, t),
                            Vector3.LerpUnclamped(previous.Normal, current.Normal, t).normalized));
                    }
                    if (keepCurrent) result.Add(current);
                    previous = current;
                    previousSide = currentSide;
                }
                return result;
            }

            static bool HasArea(List<Vertex> polygon)
            {
                float area = 0f;
                for (int i = 1; i + 1 < polygon.Count; i++)
                    area += Side(polygon[0].Position, polygon[i].Position, polygon[i + 1].Position);
                return area > AreaEpsilon;
            }

            static float Side(Vector3 a, Vector3 b, Vector3 p) =>
                (b.z - a.z) * (p.x - a.x) - (b.x - a.x) * (p.z - a.z);

            static Vector2Int Cell(Vector3 point) =>
                new(Mathf.FloorToInt(point.x / CellSize), Mathf.FloorToInt(point.z / CellSize));

            void FindCandidates(Face face)
            {
                _Seen.Clear();
                _Candidates.Clear();
                var min = Cell(face.Min);
                var max = Cell(face.Max);
                for (int z = min.y; z <= max.y; z++)
                for (int x = min.x; x <= max.x; x++)
                {
                    if (!_Cells.TryGetValue(new Vector2Int(x, z), out var ids)) continue;
                    foreach (int id in ids)
                        if (_Seen.Add(id) && face.IntersectsBounds(_Faces[id])) _Candidates.Add(id);
                }
                _Candidates.Sort();
            }

            void AddFace(Face face)
            {
                var min = Cell(face.Min);
                var max = Cell(face.Max);
                for (int z = min.y; z <= max.y; z++)
                for (int x = min.x; x <= max.x; x++)
                {
                    var cell = new Vector2Int(x, z);
                    if (!_Cells.TryGetValue(cell, out var ids)) _Cells.Add(cell, ids = new List<int>());
                    ids.Add(_Faces.Count);
                }
                _Faces.Add(face);
            }
        }
    }
}
