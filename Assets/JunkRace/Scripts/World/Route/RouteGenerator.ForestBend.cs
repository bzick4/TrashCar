using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JunkRace
{
    public partial class RouteGenerator
    {
        [SerializeField] bool dressFirstForestBend = true;

        static readonly int ForestBendViewId = Shader.PropertyToID("_JRForestBendView");
        readonly List<Transform> bendContacts = new();
        readonly RaycastHit[] bendSurfaceHits = new RaycastHit[16];
        RoutePath bendPath;
        float bendAlong;
        RouteSample bendSample;
        Material bendContactMaterial;
        Mesh bendContactMesh;

        void FindForestBend()
        {
            bendPath = null;
            bendContacts.Clear();
            Shader.SetGlobalVector(ForestBendViewId, Vector4.zero);
            if (!dressFirstForestBend || BaseBiome != Biome.Forest || GameSession.IsTutorial) return;

            foreach (var path in map.Paths)
            {
                if (!path.BuildMesh || path.StartProgress > 25f) continue;
                float bestTurn = 7f;
                for (float along = 26f; along < Mathf.Min(155f, path.Length - 12f); along += 3f)
                {
                    var sample = path.At(along);
                    if (sample.Biome != Biome.Forest || !sample.Road || sample.Bridge ||
                        sample.Pos.y < GroundY - 0.6f || NearRiver(sample.Pos, 5f)) continue;

                    var before = path.At(along - 9f);
                    var after = path.At(along + 9f);
                    if (!before.Road || !after.Road || Mathf.Abs(after.Pos.y - before.Pos.y) > 2.7f) continue;
                    float turn = Vector3.Angle(before.Forward, after.Forward);
                    if (turn <= bestTurn) continue;
                    bestTurn = turn;
                    bendPath = path;
                    bendAlong = along;
                    bendSample = sample;
                    if (turn >= 16f) return;
                }
                if (bendPath != null) return;
            }
        }

        bool InForestBend(RoutePath path, float along) =>
            path == bendPath && along >= bendAlong - 17f && along <= bendAlong + 38f;

        void DressForestBend(RouteSample sample, float along, int side)
        {
            float offset = along - bendAlong;
            float group = side < 0
                ? Mathf.Max(0f, 1f - Mathf.Abs(offset - 7f) / 24f)
                : Mathf.Max(0f, 1f - Mathf.Abs(offset - 29f) / 19f);
            int count = group >= 0.52f ? 3 : group >= 0.16f ? 1 : 0;
            for (int i = 0; i < count; i++)
            {
                var at = sample.Pos + sample.Right * side * (sample.HalfWidth + 5.5f + i * 5.5f + RandRange(0f, 3.8f))
                    + sample.Forward * RandRange(-2f, 2f);
                int first = root.childCount;
                TryTree(at, 3f);
                RecordBendContacts(first);
            }

            if ((side < 0 && Mathf.Abs(offset + 10f) < 2.6f) ||
                (side > 0 && Mathf.Abs(offset - 3f) < 2.6f))
            {
                var at = sample.Pos + sample.Right * side * (sample.HalfWidth + 3.8f);
                at.y = GroundY;
                if (map.IsClear(at, 2.4f) && !InRiver(at, 2.4f))
                {
                    int first = root.childCount;
                    float radius = side < 0 ? 1.65f : 1.3f;
                    Boulder(at + Vector3.up * (radius * 0.4f), radius, false);
                    SeatBendBoulder(first, at.y);
                    RecordBendContacts(first);
                }
            }

            if (group > 0.25f && Any(bushModels) && rng.NextDouble() < 0.6)
                Scatter(bushModels, sample, side, 2.2f, 8f, 0.55f, 1.2f, 1f);
        }

        void SeatBendBoulder(int first, float ground)
        {
            float bottom = float.PositiveInfinity;
            for (int i = first; i < root.childCount; i++)
            {
                var renderer = root.GetChild(i).GetComponentInChildren<Renderer>();
                if (renderer != null) bottom = Mathf.Min(bottom, renderer.bounds.min.y);
            }
            if (float.IsPositiveInfinity(bottom)) return;

            float offset = ground - bottom - 0.20f;
            for (int i = first; i < root.childCount; i++)
                root.GetChild(i).position += Vector3.up * offset;
        }

        void RecordBendContacts(int first)
        {
            for (int i = first; i < root.childCount; i++)
                if (root.GetChild(i).GetComponentInChildren<Renderer>() != null)
                    bendContacts.Add(root.GetChild(i));
        }

        void ApplyForestBend()
        {
            if (bendPath == null) return;
            var p = bendSample.Pos;
            Shader.SetGlobalVector(ForestBendViewId, new Vector4(p.x, p.y, p.z, 1f));
            var shader = Resources.Load<Shader>("Environment/ContactShade");
            if (shader == null) return;
            bendContactMaterial ??= new Material(shader) { name = "Мягкие тени у лесного поворота" };
            Physics.SyncTransforms();

            var vertices = new List<Vector3>();
            var colors = new List<Color>();
            var triangles = new List<int>();
            foreach (var contact in bendContacts)
            {
                if (contact == null || !contact.gameObject.activeInHierarchy) continue;
                var renderer = contact.GetComponentInChildren<Renderer>();
                if (renderer == null) continue;
                var bounds = renderer.bounds;
                var center = bounds.center;
                float radius = Mathf.Clamp(Mathf.Min(bounds.extents.x, bounds.extents.z) * 1.25f, 0.42f, 2.65f);
                float baseY = bounds.min.y;
                if (!SampleBendGround(center, baseY, out float height)) continue;
                int first = vertices.Count;
                const int segments = 12;
                var shade = new Color(0.105f, 0.12f, 0.09f, 0.40f);
                vertices.Add(new Vector3(center.x, height + 0.032f, center.z));
                colors.Add(shade);
                for (int ring = 1; ring <= 2; ring++)
                {
                    var tint = shade;
                    tint.a = ring == 1 ? 0.20f : 0f;
                    for (int k = 0; k < segments; k++)
                    {
                        float angle = k * (Mathf.PI * 2f / segments);
                        var point = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius * (ring * 0.5f);
                        point.y = SampleBendGround(point, baseY, out float groundY) ? groundY + 0.032f : height + 0.032f;
                        vertices.Add(point);
                        colors.Add(tint);
                    }
                }
                for (int k = 0; k < segments; k++)
                {
                    int a = first + 1 + k, b = first + 1 + (k + 1) % segments;
                    triangles.Add(first); triangles.Add(a); triangles.Add(b);
                    triangles.Add(a); triangles.Add(a + segments); triangles.Add(b);
                    triangles.Add(b); triangles.Add(a + segments); triangles.Add(b + segments);
                }
            }

            if (vertices.Count == 0) return;
            if (bendContactMesh != null) Destroy(bendContactMesh);
            bendContactMesh = new Mesh { name = "Контактные тени лесного поворота" };
            bendContactMesh.SetVertices(vertices);
            bendContactMesh.SetColors(colors);
            bendContactMesh.SetTriangles(triangles, 0);
            var go = new GameObject(bendContactMesh.name);
            go.transform.SetParent(routeRoot, true);
            go.AddComponent<MeshFilter>().sharedMesh = bendContactMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = bendContactMaterial;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        bool SampleBendGround(Vector3 point, float baseY, out float height)
        {
            point.y = baseY + 3f;
            int count = Physics.RaycastNonAlloc(point, Vector3.down, bendSurfaceHits, 5f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            height = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                var hit = bendSurfaceHits[i];
                string surface = hit.collider.name;
                if (hit.point.y > baseY + 0.7f || hit.normal.y < 0.65f ||
                    !(surface.StartsWith("Земля_") || surface.StartsWith("Дорога_") || surface == "Река_берега"))
                    continue;
                height = Mathf.Max(height, hit.point.y);
            }
            return !float.IsNegativeInfinity(height);
        }

        void ReleaseForestBend()
        {
            Shader.SetGlobalVector(ForestBendViewId, Vector4.zero);
            if (bendContactMaterial != null) Destroy(bendContactMaterial);
            if (bendContactMesh != null) Destroy(bendContactMesh);
        }
    }
}
