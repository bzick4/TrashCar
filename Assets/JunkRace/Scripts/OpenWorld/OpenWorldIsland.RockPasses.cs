using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JunkRace
{
    /// <summary>
    /// Построение скальных проездов v7: настоящие портала, скала над полотном, свободный проход.
    /// Не декоративная арка на открытой дороге: между порталами — свод и бока, полотно — существующая лента.
    /// TerrainCollider не перекрывает тоннель: в Height процарапан узкий коридор (bore).
    /// </summary>
    sealed partial class OpenWorldIsland
    {
        void BuildRockPassArt()
        {
            if (Layout == null || !Layout.Natural) return;

            foreach (var pass in Layout.RockPasses)
                BuildOneRockPass(pass);

            foreach (var bridge in Layout.MountainBridges)
                BuildMountainBridge(bridge);
        }

        void BuildOneRockPass(in IslandLayout.RockPass pass)
        {
            // Копия данных: in-параметр нельзя захватывать в локальных функциях (CS1628).
            var path = pass.Path;
            var heights = pass.Heights;
            bool upperFork = pass.UpperFork;
            if (path == null || path.Length < 4) return;
            _RoadTunnels.Add((pass.Enter, pass.Exit));

            float halfWidth = pass.HalfWidth > 0f ? pass.HalfWidth : IslandLayout.RoadHalfWidth(false);
            // Проём: заметно шире полотна, чтобы машине и камере было свободно.
            float openHalf = halfWidth + 1.15f;
            float clearance = Mathf.Max(5.2f, halfWidth + 2.8f);
            int n = path.Length;

            var vertices = new List<Vector3>(n * 12 + 64);
            var uvs = new List<Vector2>(n * 12 + 64);
            var rockTris = new List<int>();
            var liningTris = new List<int>();

            const int arch = 8;
            float[] cross = { -1f, -1f, -0.86f, -0.5f, 0f, 0.5f, 0.86f, 1f, 1f };
            float[] rise = { -0.55f, clearance * 0.58f, clearance * 0.84f, clearance * 0.96f,
                clearance, clearance * 0.96f, clearance * 0.84f, clearance * 0.58f, -0.55f };

            void Quad(List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int index = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
                float width = Vector3.Distance(a, c) / 5f, length = Vector3.Distance(a, b) / 5f;
                uvs.Add(Vector2.zero); uvs.Add(new Vector2(0f, length));
                uvs.Add(new Vector2(width, 0f)); uvs.Add(new Vector2(width, length));
                tris.Add(index); tris.Add(index + 1); tris.Add(index + 2);
                tris.Add(index + 2); tris.Add(index + 1); tris.Add(index + 3);
            }

            Vector2 DirAt(int i)
            {
                int a = Mathf.Max(0, i - 1), b = Mathf.Min(n - 1, i + 1);
                Vector2 d = path[b] - path[a];
                return d.sqrMagnitude > 1e-6f ? d.normalized : Vector2.right;
            }

            float HeightAt(int i) =>
                heights != null && i < heights.Length
                    ? heights[i]
                    : Layout.RoadSurfaceHeight(path[i], 0.16f);

            static float CoverBoost(float belly) => belly * 3.5f;

            var outer = new Vector3[arch + 1];
            var inner = new Vector3[arch + 1];
            var prevOuter = new Vector3[arch + 1];
            var prevInner = new Vector3[arch + 1];

            for (int i = 0; i < n; i++)
            {
                Vector2 center = path[i];
                Vector2 dir = DirAt(i);
                Vector2 side = new Vector2(dir.y, -dir.x);
                float height = HeightAt(i);
                float belly = n > 1 ? Mathf.Sin(Mathf.PI * i / (n - 1)) : 0.5f;
                float reach = openHalf + 8f + belly * 5f;
                for (int a = 0; a <= arch; a++)
                {
                    // Внутренний контур — свободный проём (не сужать до полотна).
                    Vector2 p = center + side * (cross[a] * openHalf);
                    inner[a] = new Vector3(p.x, height + rise[a], p.y);

                    Vector2 edge = center + side * (reach * (a - 4) / 4f);
                    float profile = Mathf.Sin(Mathf.PI * a / arch);
                    Vector3 ground = GroundPoint(edge);
                    outer[a].x = ground.x;
                    outer[a].z = ground.z;
                    // У основания портала скала садится к земле; свод — выше проёма.
                    outer[a].y = profile < 0.02f
                        ? Mathf.Min(ground.y, height + 0.15f)
                        : Mathf.Max(ground.y, height + profile * (clearance + 4f + CoverBoost(belly)));
                }

                for (int a = 0; a < arch; a++)
                {
                    if (i > 0)
                    {
                        Quad(rockTris, prevOuter[a], outer[a], prevOuter[a + 1], outer[a + 1]);
                        Quad(liningTris, prevInner[a + 1], inner[a + 1], prevInner[a], inner[a]);
                    }
                    // Портала: кольцо скалы ВОКРУГ проёма — дыра внутри inner не закрывается.
                    if (i == 0)
                    {
                        Quad(rockTris, outer[a], outer[a + 1], inner[a], inner[a + 1]);
                        // Толщина портала только по внешнему краю (в скалу), не в проём.
                        Vector3 nrm = new Vector3(DirAt(0).x, 0f, DirAt(0).y);
                        float thick = 2.4f;
                        Quad(rockTris,
                            outer[a] - nrm * thick, outer[a + 1] - nrm * thick,
                            inner[a] - nrm * 0.15f, inner[a + 1] - nrm * 0.15f);
                    }
                    if (i == n - 1)
                    {
                        Quad(rockTris, inner[a], inner[a + 1], outer[a], outer[a + 1]);
                        Vector3 nrm = new Vector3(DirAt(n - 1).x, 0f, DirAt(n - 1).y);
                        float thick = 2.4f;
                        Quad(rockTris,
                            inner[a] + nrm * 0.15f, inner[a + 1] + nrm * 0.15f,
                            outer[a] + nrm * thick, outer[a + 1] + nrm * thick);
                    }
                }
                (outer, prevOuter) = (prevOuter, outer);
                (inner, prevInner) = (prevInner, inner);
            }

            if (vertices.Count < 12) return;

            // Скала — только вид; коллайдер — свод/бока lining, чтобы проём не «закрывался» mesh'ем.
            var rockMesh = Own(new Mesh { name = upperFork ? "Тоннель развилки · скала" : "Нижний проезд · скала" });
            if (vertices.Count > 65000) rockMesh.indexFormat = IndexFormat.UInt32;
            rockMesh.SetVertices(vertices);
            rockMesh.SetUVs(0, uvs);
            rockMesh.SetTriangles(rockTris, 0);
            rockMesh.RecalculateNormals();

            var liningMesh = Own(new Mesh { name = upperFork ? "Тоннель развилки · свод" : "Нижний проезд · свод" });
            if (vertices.Count > 65000) liningMesh.indexFormat = IndexFormat.UInt32;
            liningMesh.SetVertices(vertices);
            liningMesh.SetUVs(0, uvs);
            liningMesh.SetTriangles(liningTris, 0);
            liningMesh.RecalculateNormals();

            int mid = n / 2;
            var biome = Layout.Biome(path[mid]);
            int groundIndex = (int)biome - 1;
            if (groundIndex < 0) groundIndex = 0;
            Texture2D groundTex = _Art != null && _Art.Grounds != null && groundIndex < _Art.Grounds.Length
                ? _Art.Grounds[groundIndex] : null;
            if (_LandscapeMatte != null)
            {
                var colors = new Color32[vertices.Count];
                Color stone = CliffTint(biome);
                for (int i = 0; i < colors.Length; i++)
                    colors[i] = stone * Mathf.Lerp(0.71f, 1.24f, Mathf.PerlinNoise(vertices[i].x * 0.2f, vertices[i].z * 0.2f));
                rockMesh.colors32 = colors;
            }
            var rockMat = _LandscapeMatte != null ? _LandscapeMatte : LandscapeMaterial(groundTex, new Color(0.42f, 0.40f, 0.37f));
            var liningMat = MaterialFor(new Color(0.26f, 0.25f, 0.24f));

            var rockGo = new GameObject(rockMesh.name);
            rockGo.transform.SetParent(transform, false);
            rockGo.AddComponent<MeshFilter>().sharedMesh = rockMesh;
            rockGo.AddComponent<MeshRenderer>().sharedMaterial = rockMat;
            // Без MeshCollider на скале: portal-ring не должен перекрывать проезд.
            AddFlightObstacle(rockGo.transform, rockMesh.bounds);

            var liningGo = new GameObject(liningMesh.name);
            liningGo.transform.SetParent(transform, false);
            liningGo.AddComponent<MeshFilter>().sharedMesh = liningMesh;
            liningGo.AddComponent<MeshRenderer>().sharedMaterial = liningMat;
            // Свод/бока — коллизия: камера не вылетает в потолок, машина не рвётся в скалу сбоку.
            liningGo.AddComponent<MeshCollider>().sharedMesh = liningMesh;
            AddFlightObstacle(liningGo.transform, liningMesh.bounds);
        }

        void BuildMountainBridge(in IslandLayout.MountainBridge bridge)
        {
            var bridgePath = bridge.Path;
            var bridgeHeights = bridge.Heights;
            float bridgeHa = bridge.HeightA;
            float bridgeHb = bridge.HeightB;
            float bridgeHalf = bridge.HalfWidth;
            if (bridgePath == null || bridgePath.Length < 2) return;

            float halfWidth = bridgeHalf > 0f ? bridgeHalf : IslandLayout.RoadHalfWidth(false);
            var points = new List<Vector3>(bridgePath.Length);
            for (int i = 0; i < bridgePath.Length; i++)
            {
                float h = bridgeHeights != null && i < bridgeHeights.Length
                    ? bridgeHeights[i]
                    : Mathf.Lerp(bridgeHa, bridgeHb, i / (float)(bridgePath.Length - 1));
                points.Add(new Vector3(bridgePath[i].x, h + 0.16f, bridgePath[i].y));
            }

            // Полотно уже построено MakeStrip у ветки; здесь — опоры под оврагом и перила.
            // На въезде/съезде высота совпадает с профилем дороги — ступеньки нет.
            var pierMat = MaterialFor(new Color(0.40f, 0.36f, 0.32f));
            int step = Mathf.Max(3, points.Count / 5);
            for (int i = 1; i < points.Count - 1; i += step)
            {
                Vector3 p = points[i];
                float ground = GroundPoint(new Vector2(p.x, p.z)).y;
                float drop = p.y - ground;
                if (drop < 3.5f) continue;
                var pier = MakeBox("Опора горного моста",
                    new Vector3(p.x, ground + drop * 0.5f - 0.2f, p.z),
                    new Vector3(halfWidth * 1.35f, drop + 1.2f, 2.2f), pierMat);
                Vector3 fwd = points[Mathf.Min(i + 1, points.Count - 1)] - points[Mathf.Max(i - 1, 0)];
                fwd.y = 0f;
                if (fwd.sqrMagnitude > 0.01f)
                    pier.transform.rotation = Quaternion.LookRotation(fwd.normalized);
            }

            if (_Art != null && _Art.BridgeGuardrail != null)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    for (int i = 1; i < points.Count; i += 2)
                    {
                        Vector3 a = points[i - 1], b = points[i];
                        Vector3 fwd = b - a;
                        if (fwd.sqrMagnitude < 0.01f) continue;
                        Vector3 right = Vector3.Cross(Vector3.up, fwd.normalized);
                        Vector3 midP = (a + b) * 0.5f + right * (halfWidth - 0.1f) * side;
                        PlaceModel(_Art.BridgeGuardrail, transform, midP,
                            Quaternion.LookRotation(fwd.normalized),
                            new Vector3(1f, 1f, fwd.magnitude / 4f));
                    }
                }
            }
        }
    }
}
