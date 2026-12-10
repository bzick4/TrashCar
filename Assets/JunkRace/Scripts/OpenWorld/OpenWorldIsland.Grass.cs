using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JunkRace
{
    /// <summary>
    /// Правило v7 (и все Natural-миры): низкая трава по зелёному (лесному) биому.
    /// Крупные природные пятна плотности; вблизи — пучки одним мешем на чанк без коллизий,
    /// вдали — цвет земли (Toon Terrain / Grounds). Без объекта на каждую травинку.
    /// </summary>
    sealed partial class OpenWorldIsland
    {
        Material _GrassMaterial;

        void PlaceBiomeGrass(Transform parent, int cx, int cz)
        {
            if (Layout == null || !Layout.Natural || _Terrain == null) return;

            float x0 = cx * SceneryChunkSize, z0 = cz * SceneryChunkSize;
            var random = new System.Random(_ScenerySeed ^ (cx * 73856093) ^ (cz * 19349663));
            // Сетка 16 м: не «травинка на объект», а редкие пучки в пределах чанка.
            const int cells = 16;
            float cell = SceneryChunkSize / cells;
            var vertices = new List<Vector3>(1536);
            var triangles = new List<int>(2304);
            var colors = new List<Color>(1536);

            for (int gz = 0; gz < cells; gz++)
            for (int gx = 0; gx < cells; gx++)
            {
                float px = x0 + (gx + (float)random.NextDouble()) * cell;
                float pz = z0 + (gz + (float)random.NextDouble()) * cell;
                var p = new Vector2(px, pz);

                // Крупные природные пятна (~300 м) + мелкая вариация — не ровный ковёр.
                float patch = Mathf.PerlinNoise(px * 0.0035f + (_ScenerySeed & 1023) * 0.07f,
                    pz * 0.0035f + 17.3f);
                float fine = Mathf.PerlinNoise(px * 0.014f + 40f, pz * 0.014f - 11f);
                float density = Mathf.SmoothStep(0.30f, 0.62f, patch) * Mathf.Lerp(0.30f, 1f, fine);

                float roadDist = Layout.RoadDistance(p, out _);
                float riverDist = Mathf.Abs(p.y - Layout.RiverZ(p.x));

                // Плотнее у обочин и берегов, но не на колеях/полотне.
                if (roadDist > 5f && roadDist < 32f) density = Mathf.Min(1f, density + 0.22f);
                if (riverDist > 9f && riverDist < 48f) density = Mathf.Min(1f, density + 0.20f);
                if (density < 0.10f) continue;

                // Не на дороге (колеи/асфальт-грунт), не на рельсе, не на свалке, не в тоннеле.
                if (roadDist < 4.6f) continue;
                if (Layout.RailClearance(p) < 7f) continue;
                if (Layout.MainYardDistance(p) < 72f) continue;
                if (NearRoadTunnel(p, 14f)) continue;

                // Не в воде и не на мокром дне.
                if (Layout.WaterDepth(p) > 0.06f) continue;
                if (Layout.InRiver(p) && !Layout.IsFord(p)) continue;
                if (Layout.Biome(p) != RaceBiome.Forest) continue;

                float groundY = _Terrain.SampleHeight(new Vector3(px, 0f, pz)) + HeightOrigin;
                if (groundY < IslandLayout.LakeLevel + 0.35f) continue;
                if (riverDist < 10f && groundY < IslandLayout.RiverLevel + 0.4f) continue;

                // Голые скалы: крутой склон — без травы.
                var uv = (p + Vector2.one * IslandLayout.HalfSize) / (IslandLayout.HalfSize * 2f);
                float steepness = _Terrain.terrainData.GetSteepness(uv.x, uv.y);
                if (steepness > 38f) continue;

                if (random.NextDouble() > density) continue;

                float yaw = (float)random.NextDouble() * 360f;
                float scale = Mathf.Lerp(0.75f, 1.35f, (float)random.NextDouble());
                // Чуть ниже у скал, полнее на полянах.
                float heightScale = Mathf.Lerp(0.55f, 1f, 1f - Mathf.Clamp01(steepness / 38f)) * scale;
                AddGrassTuft(vertices, triangles, colors,
                    new Vector3(px, groundY - 0.03f, pz), yaw, heightScale, density);
            }

            if (triangles.Count == 0) return;

            var mesh = Own(new Mesh { name = $"Трава {cx},{cz}" });
            if (vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            var normals = new Vector3[vertices.Count];
            for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.up;
            mesh.normals = normals;
            mesh.RecalculateBounds();

            var go = new GameObject(mesh.name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = GrassMaterial();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            if (_SmallDecorLayer >= 0) go.layer = _SmallDecorLayer;
        }

        /// <summary>Один пучок: 3–4 треугольных «лезвия» в общем меше чанка. Без коллайдера.</summary>
        static void AddGrassTuft(List<Vector3> vertices, List<int> triangles, List<Color> colors,
            Vector3 foot, float yaw, float heightScale, float density)
        {
            int blades = density > 0.55f ? 4 : 3;
            for (int blade = 0; blade < blades; blade++)
            {
                float angle = yaw * Mathf.Deg2Rad + blade * (Mathf.PI * 2f / blades) + blade * 0.37f;
                var lean = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var tangent = Vector3.Cross(Vector3.up, lean);
                float h = (0.22f + blade * 0.05f) * heightScale;
                float halfW = 0.055f * heightScale;
                float spread = 0.10f * heightScale;

                var baseCenter = foot + lean * (spread * 0.15f);
                int n = vertices.Count;
                vertices.Add(baseCenter - tangent * halfW);
                vertices.Add(baseCenter + tangent * halfW);
                vertices.Add(foot + lean * spread + Vector3.up * h);
                triangles.Add(n);
                triangles.Add(n + 1);
                triangles.Add(n + 2);
                triangles.Add(n);
                triangles.Add(n + 2);
                triangles.Add(n + 1);

                // Лёгкий разброс тона — матовый лесной зелёный, не глянец.
                float shade = 0.82f + 0.18f * (blade % 2);
                var tint = new Color(0.30f * shade, 0.46f * shade, 0.20f * shade, 1f);
                colors.Add(tint);
                colors.Add(tint);
                colors.Add(new Color(0.34f * shade, 0.52f * shade, 0.22f * shade, 1f));
            }
        }

        Material GrassMaterial()
        {
            if (_GrassMaterial != null) return _GrassMaterial;
            var shader = _Art != null && _Art.LitShader != null
                ? _Art.LitShader
                : Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _GrassMaterial = Own(new Material(shader)
            {
                name = "Трава · матовая",
                color = new Color(0.32f, 0.48f, 0.22f, 1f),
            });
            SetMatteEnvironment(_GrassMaterial);
            if (_GrassMaterial.HasProperty("_Smoothness")) _GrassMaterial.SetFloat("_Smoothness", 0f);
            if (_GrassMaterial.HasProperty("_Metallic")) _GrassMaterial.SetFloat("_Metallic", 0f);
            if (_GrassMaterial.HasProperty("_BaseColor"))
                _GrassMaterial.SetColor("_BaseColor", new Color(0.32f, 0.48f, 0.22f, 1f));
            return _GrassMaterial;
        }
    }
}
