using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        readonly List<(Vector2 start, Vector2 end)> _RoadTunnels = new();

        bool NearRoadTunnel(Vector2 point, float distance)
        {
            foreach (var (start, end) in _RoadTunnels)
            {
                Vector2 axis = end - start;
                Vector2 closest = start + axis * Mathf.Clamp01(Vector2.Dot(point - start, axis) / axis.sqrMagnitude);
                if ((point - closest).sqrMagnitude < distance * distance) return true;
            }
            return false;
        }

        void BuildRoadTunnels()
        {
            if (!Layout.Natural) return;
            var sites = new List<(Vector2[] road, int first, int last, float width, float grade, float bend)>();
            for (int r = 1; r < Layout.Roads.Count; r++)
            {
                Vector2[] road = Layout.Roads[r];
                for (int first = 4; first < road.Length - 14; first += 4)
                {
                    int last = first + 1;
                    while (last < road.Length - 4 && Vector2.Distance(road[first], road[last]) < 58f) last++;
                    Vector2 axis = road[last] - road[first];
                    if (axis.magnitude < 55f) continue;
                    Vector2 right = new Vector2(axis.y, -axis.x).normalized;
                    float bend = 0f, grade = 0f;
                    bool valid = true;
                    for (int i = first; i <= last && valid; i++)
                    {
                        Vector2 point = road[i];
                        bend = Mathf.Max(bend, Mathf.Abs(Vector2.Dot(point - road[first], right)));
                        float surface = Layout.RoadSurfaceHeight(point, 0.16f);
                        grade = Mathf.Max(grade, Mathf.Max(GroundPoint(point + right * 31f).y,
                            GroundPoint(point - right * 31f).y) - surface);
                        valid = bend < 2.3f && Layout.MainYardDistance(point) > 155f &&
                            Layout.RailClearance(point) > 60f && (Layout.HasRiverNetwork ? Layout.RiverDistance(point) : Mathf.Abs(point.y - Layout.RiverZ(point.x))) > 66f &&
                            Layout.LakeDistance(point) > 155f &&
                            !NearRegionalYard(point) && GroundPoint(point).y < surface + 0.12f;
                    }
                    if (valid)
                    {
                        Vector2 start = road[first];
                        float axisSquared = axis.sqrMagnitude;
                        for (int other = 0; other < Layout.Roads.Count && valid; other++)
                        {
                            if (other == r) continue;
                            foreach (Vector2 p in Layout.Roads[other])
                            {
                                Vector2 closest = start + axis * Mathf.Clamp01(Vector2.Dot(p - start, axis) / axisSquared);
                                if ((p - closest).sqrMagnitude >= 34f * 34f) continue;
                                valid = false;
                                break;
                            }
                        }
                    }
                    if (valid) sites.Add((road, first, last, IslandLayout.RoadHalfWidth(r == 1), grade, bend));
                }
            }

            for (int tunnel = 0; tunnel < 3; tunnel++)
            {
                int best = -1;
                float score = float.NegativeInfinity;
                for (int i = 0; i < sites.Count; i++)
                {
                    var site = sites[i];
                    if (NearRoadTunnel(site.road[site.first], 150f) || NearRoadTunnel(site.road[site.last], 150f)) continue;
                    float rank = tunnel == 0 ? -site.bend : site.grade - site.bend;
                    if (rank <= score) continue;
                    score = rank;
                    best = i;
                }
                if (best < 0) return;
                var chosen = sites[best];
                _RoadTunnels.Add((chosen.road[chosen.first], chosen.road[chosen.last]));
                BuildRoadTunnel(chosen.road, chosen.first, chosen.last, chosen.width, tunnel == 0 ? 5f : 13f);
            }
        }

        void BuildRoadTunnel(Vector2[] road, int first, int last, float halfWidth, float cover)
        {
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var rock = new List<int>();
            var lining = new List<int>();
            const int arch = 8;
            float clearance = halfWidth + 1.5f;
            float[] cross = { -1f, -1f, -0.86f, -0.5f, 0f, 0.5f, 0.86f, 1f, 1f };
            float[] rise = { -0.8f, 3.8f, 5.3f, 6f, 6.25f, 6f, 5.3f, 3.8f, -0.8f };

            void Quad(List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int index = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
                float width = Vector3.Distance(a, c) / 6f, length = Vector3.Distance(a, b) / 6f;
                uvs.Add(Vector2.zero); uvs.Add(new Vector2(0f, length));
                uvs.Add(new Vector2(width, 0f)); uvs.Add(new Vector2(width, length));
                tris.Add(index); tris.Add(index + 1); tris.Add(index + 2);
                tris.Add(index + 2); tris.Add(index + 1); tris.Add(index + 3);
            }

            var outer = new Vector3[arch + 1];
            var inner = new Vector3[arch + 1];
            var prevOuter = new Vector3[arch + 1];
            var prevInner = new Vector3[arch + 1];
            for (int i = first; i <= last; i++)
            {
                Vector2 center = road[i];
                Vector2 dir = (road[i + 1] - road[i - 1]).normalized;
                Vector2 side = new Vector2(dir.y, -dir.x);
                float height = Layout.RoadSurfaceHeight(center, 0.16f);
                float belly = Mathf.Sin(Mathf.PI * (i - first) / (last - first));
                float reach = 13f + belly * 12f;
                for (int a = 0; a <= arch; a++)
                {
                    Vector2 p = center + side * (cross[a] * clearance);
                    inner[a] = new Vector3(p.x, height + rise[a], p.y);
                    Vector2 edge = center + side * (reach * (a - 4) / 4f);
                    float profile = Mathf.Sin(Mathf.PI * a / arch);
                    outer[a] = GroundPoint(edge);
                    outer[a].y = profile < 0.01f ? outer[a].y - 0.75f :
                        Mathf.Max(outer[a].y - 0.6f, height + profile * (8.3f + cover * belly));
                }
                for (int a = 0; a < arch; a++)
                {
                    if (i > first)
                    {
                        Quad(rock, prevOuter[a], outer[a], prevOuter[a + 1], outer[a + 1]);
                        Quad(lining, prevInner[a + 1], inner[a + 1], prevInner[a], inner[a]);
                    }
                    if (i == first) Quad(rock, outer[a], outer[a + 1], inner[a], inner[a + 1]);
                    if (i == last) Quad(rock, inner[a], inner[a + 1], outer[a], outer[a + 1]);
                }
                (outer, prevOuter) = (prevOuter, outer);
                (inner, prevInner) = (prevInner, inner);
            }

            var mesh = Own(new Mesh { name = "Дорожный тоннель", subMeshCount = 2 });
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(rock, 0);
            mesh.SetTriangles(lining, 1);
            mesh.RecalculateNormals();
            var root = new GameObject(mesh.name);
            root.transform.SetParent(transform, false);
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            root.AddComponent<MeshCollider>().sharedMesh = mesh;
            AddFlightObstacle(root.transform, mesh.bounds);
            var biome = Layout.Biome(road[(first + last) / 2]);
            root.AddComponent<MeshRenderer>().sharedMaterials = new[]
            {
                LandscapeMaterial(_Art != null ? _Art.Grounds[(int)biome - 1] : null, new Color(0.43f, 0.41f, 0.38f)),
                MaterialFor(new Color(0.28f, 0.27f, 0.25f)),
            };
        }
    }
}
