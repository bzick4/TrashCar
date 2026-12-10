using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JunkRace
{
    /// <summary>
    /// MountainBiomeLab — изолированный прототип горного биома.
    /// Сначала маршрут, затем рельеф крупных форм, затем редкие крупные камни/ёлки
    /// из Prefab/Route (силуэт и глубина, не мелкий шум). Только тестовая сцена.
    /// </summary>
    public class MountainBiomeLab : MonoBehaviour
    {
        [Tooltip("Сид: контуры массива и отрогов. Топология маршрута не меняется.")]
        [SerializeField] int _Seed = 42;
        [Tooltip("Ширина дороги, м (полная).")]
        [SerializeField] float _RoadWidth = 8f;
        [Tooltip("Материал рельефа/дороги (пусто — тёплый серый).")]
        [SerializeField] Material _GroundMat;

        public int Seed => _Seed;
        public float RoadWidth => _RoadWidth;

        Transform _content;
        RouteMap _map;

        public void Rebuild()
        {
            ClearContent();
            _content = new GameObject("Content").transform;
            _content.SetParent(transform, false);

            var mat = Ground();
            BuildRoute();
            BuildTerrain(mat);
            BuildRoadMesh(mat);
            BuildMarkers(mat);
            SmoothTeeth();
            RebindColliders();
            RouteMap.Current = _map;
            if (BackdropHills.Instance != null && _map.Paths.Count > 0)
            {
                var pts = new List<Vector3>();
                foreach (var s in _map.Paths[0].Samples) pts.Add(s.Pos);
                BackdropHills.Instance.Build(pts, _Seed);
            }
        }

        public void Rebuild(int seed)
        {
            _Seed = seed;
            Rebuild();
        }

        void ClearContent()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var child = transform.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(child);
                else DestroyImmediate(child);
            }
            _content = null;
            if (_map != null && RouteMap.Current == _map) RouteMap.Current = null;
            _map = null;
        }

        void Start() => RebindColliders();

        public void RebindColliders()
        {
            foreach (var mf in GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null || mf.sharedMesh == null) continue;
                var mc = mf.GetComponent<MeshCollider>();
                if (mc == null) mc = mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = null;
                mc.sharedMesh = mf.sharedMesh;
                mc.enabled = true;
            }
            Physics.SyncTransforms();
        }

        Material Ground()
        {
            if (_GroundMat != null) return _GroundMat;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            // Тёплый серый — ближе к референсам, чем чистый нейтральный.
            _GroundMat = new Material(shader)
            {
                name = "MountainBiomeLab_Ground",
                color = new Color(0.52f, 0.48f, 0.44f),
            };
            if (_GroundMat.HasProperty("_Smoothness")) _GroundMat.SetFloat("_Smoothness", 0.04f);
            return _GroundMat;
        }

        // ---------------- Маршрут ----------------

        void BuildRoute()
        {
            _map = new RouteMap { OffMargin = 10f };
            var path = _map.NewPath("Маршрут");
            var f = MountainBiomeForms.For(_Seed);

            float spurZ = f.SpurZ;
            // Длинная долина: район, не кусочек. Точки до выхода и дальше — «разгон».
            float[] zs =
            {
                -16f, 10f, 40f, 65f,
                spurZ - 14f, spurZ - 4f, spurZ + 6f,
                spurZ + 18f, spurZ + 40f,
                f.ShelfZ - 8f, f.ShelfZ, f.ShelfZ + 10f,
                175f, 205f, f.ExitWallZ - 12f, f.ExitWallZ + 8f,
                245f, 270f, 300f, 335f, 370f, 400f
            };
            var pts = new List<Vector3>(zs.Length);
            for (int i = 0; i < zs.Length; i++)
            {
                float z = zs[i];
                float cx = MountainBiomeForms.ValleyCenter(z, f);
                float y = MountainBiomeForms.ValleyFloor(z);

                float nearSpur = Mathf.Exp(-Mathf.Pow((z - spurZ) / 30f, 2f));
                float dodge = nearSpur * Mathf.Abs(f.SpurTipX) * 0.75f;

                // Трамплин: короткий подъём перед носом отрога, спуск после.
                float lip = 0f;
                if (z > spurZ - 16f && z < spurZ + 10f)
                    lip = 1.6f * Mathf.Sin(Mathf.Clamp01((z - (spurZ - 16f)) / 26f) * Mathf.PI);

                // Смотровая: чуть вправо к полке, Y полки чуть выше долины.
                float view = 0f;
                if (Mathf.Abs(z - f.ShelfZ) < 18f)
                {
                    view = 7f * Mathf.Exp(-Mathf.Pow((z - f.ShelfZ) / 16f, 2f));
                    cx += 5f * Mathf.Exp(-Mathf.Pow((z - f.ShelfZ) / 16f, 2f));
                }

                // У выходной стены — держимся левее, чтобы обрыв был справа и вид открывался.
                float awayWall = Mathf.Exp(-Mathf.Pow((z - f.ExitWallZ) / 28f, 2f)) * -8f;

                pts.Add(new Vector3(cx + dodge + awayWall, y + lip + view, z));
            }

            const float step = 3f;
            for (int s = 0; s + 1 < pts.Count; s++)
            {
                Vector3 a = pts[s], b = pts[s + 1];
                float len = Vector3.Distance(a, b);
                int n = Mathf.Max(1, Mathf.CeilToInt(len / step));
                for (int i = s == 0 ? 0 : 1; i <= n; i++)
                {
                    float t = i / (float)n;
                    var p = Vector3.Lerp(a, b, t);
                    Vector3 fwd = b - a;
                    fwd.y = 0f;
                    fwd = fwd.sqrMagnitude > 0.001f ? fwd.normalized : Vector3.forward;
                    if (path.Samples.Count > 0 && (path.Last.Pos - p).sqrMagnitude < 0.01f) continue;
                    path.Add(new RouteSample
                    {
                        Pos = p,
                        Forward = fwd,
                        HalfWidth = _RoadWidth * 0.5f,
                        Road = true,
                        Biome = Biome.Mountains,
                    });
                }
            }
            path.SmoothForwards();
            path.StartForward = path.Samples[0].Forward;
            path.EndForward = path.Samples[^1].Forward;
            _map.Start = path.Samples[0];
            _map.FinishProgress = path.Length;
        }

        // ---------------- Рельеф ----------------

        const float Cell = 5f;
        // Район шире и длиннее: массив в стороны, долина вглубь к разгону.
        const float XMin = -230f, XMax = 230f;
        const float ZMin = -40f, ZMax = 430f;

        void BuildTerrain(Material mat)
        {
            int cols = Mathf.CeilToInt((XMax - XMin) / Cell) + 1;
            int rows = Mathf.CeilToInt((ZMax - ZMin) / Cell) + 1;
            float dx = (XMax - XMin) / (cols - 1);
            float dz = (ZMax - ZMin) / (rows - 1);

            var verts = new Vector3[cols * rows];
            var tris = new List<int>((cols - 1) * (rows - 1) * 6);

            for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int i = r * cols + c;
                float x = XMin + c * dx;
                float z = ZMin + r * dz;
                float y = MountainBiomeForms.Height(x, z, _Seed);
                y = FlattenToRoad(x, z, y);
                verts[i] = new Vector3(x, y, z);
                if (r == rows - 1 || c == cols - 1) continue;
                tris.Add(i); tris.Add(i + cols); tris.Add(i + cols + 1);
                tris.Add(i); tris.Add(i + cols + 1); tris.Add(i + 1);
            }

            var mesh = new Mesh { name = "Рельеф" };
            if (verts.Length > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = verts;
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var go = new GameObject("Рельеф");
            go.transform.SetParent(_content, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.On;
            var mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;
            mc.enabled = true;
            go.isStatic = true;
        }

        float FlattenToRoad(float x, float z, float terrainY)
        {
            if (_map == null || _map.Paths.Count == 0) return terrainY;
            if (!NearestHorizontal(x, z, out var hit)) return terrainY;
            float half = hit.Sample.HalfWidth;
            float roadY = hit.Sample.Pos.y;
            float heightDiff = Mathf.Abs(terrainY - roadY);
            float shoulder = 8f + Mathf.Clamp(heightDiff * 0.55f, 0f, 26f);
            float edge = Mathf.Abs(hit.Lateral);
            if (edge > half + shoulder) return terrainY;
            float t = Mathf.Clamp01((edge - half) / shoulder);
            t = t * t * (3f - 2f * t);
            float y = Mathf.Lerp(roadY, terrainY, t);
            if (roadY > terrainY + 0.4f)
            {
                float shelf = Mathf.Lerp(roadY - 0.35f, terrainY, t);
                y = Mathf.Max(y, Mathf.Min(shelf, roadY));
            }
            return y;
        }

        bool NearestHorizontal(float x, float z, out RouteMap.Hit hit)
        {
            hit = default;
            if (_map == null) return false;
            float best = float.MaxValue;
            bool found = false;
            foreach (var path in _map.Paths)
            {
                var s = path.Samples;
                for (int i = 0; i + 1 < s.Count; i++)
                {
                    var a = s[i];
                    var b = s[i + 1];
                    if (!a.Road || !b.Road) continue;
                    float ax = a.Pos.x, az = a.Pos.z, dx = b.Pos.x - ax, dz = b.Pos.z - az;
                    float len2 = dx * dx + dz * dz;
                    float t = len2 > 1e-6f ? Mathf.Clamp01(((x - ax) * dx + (z - az) * dz) / len2) : 0f;
                    float ex = x - (ax + dx * t), ez = z - (az + dz * t);
                    float dist = Mathf.Sqrt(ex * ex + ez * ez);
                    if (dist >= best) continue;
                    best = dist;
                    found = true;
                    var sample = RoutePath.Lerp(a, b, t);
                    hit.Path = path;
                    hit.Along = Mathf.Lerp(path.Dist[i], path.Dist[i + 1], t);
                    hit.Sample = sample;
                    hit.Lateral = ex * sample.Right.x + ez * sample.Right.z;
                    hit.Distance = dist;
                }
            }
            return found;
        }

        void SmoothTeeth()
        {
            var root = _content.Find("Рельеф");
            if (root == null) return;
            var mesh = root.GetComponent<MeshFilter>().sharedMesh;
            if (mesh == null) return;
            var verts = mesh.vertices;
            int cols = Mathf.CeilToInt((XMax - XMin) / Cell) + 1;
            int rows = Mathf.CeilToInt((ZMax - ZMin) / Cell) + 1;
            if (verts.Length != cols * rows) return;

            const float tooth = Cell * 0.55f;
            var src = (Vector3[])verts.Clone();
            for (int pass = 0; pass < 3; pass++)
            {
                bool any = false;
                for (int r = 1; r < rows - 1; r++)
                for (int c = 1; c < cols - 1; c++)
                {
                    int i = r * cols + c;
                    float y0 = src[i].y;
                    float avg = (src[i - 1].y + src[i + 1].y + src[i - cols].y + src[i + cols].y) * 0.25f;
                    float d = avg - y0;
                    if (Mathf.Abs(d) < tooth) continue;
                    verts[i].y = y0 + d * 0.85f;
                    any = true;
                }
                if (!any) break;
                src = (Vector3[])verts.Clone();
            }
            mesh.vertices = verts;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var mc = root.GetComponent<MeshCollider>();
            if (mc != null) { mc.sharedMesh = null; mc.sharedMesh = mesh; }
        }

        // ---------------- Дорога ----------------

        void BuildRoadMesh(Material mat)
        {
            var path = _map.Paths[0];
            var s = path.Samples;
            if (s.Count < 2) return;
            var verts = new List<Vector3>(s.Count * 4);
            var tris = new List<int>((s.Count - 1) * 6);
            float half = _RoadWidth * 0.5f;

            for (int i = 0; i + 1 < s.Count; i++)
            {
                var a = s[i];
                var b = s[i + 1];
                Vector3 aL = a.Pos - a.Right * half, aR = a.Pos + a.Right * half;
                Vector3 bL = b.Pos - b.Right * half, bR = b.Pos + b.Right * half;
                const float skirt = 0.25f;
                aL.y -= skirt; aR.y -= skirt; bL.y -= skirt; bR.y -= skirt;
                int i0 = verts.Count;
                verts.Add(aL); verts.Add(aR); verts.Add(bR); verts.Add(bL);
                tris.Add(i0); tris.Add(i0 + 3); tris.Add(i0 + 2);
                tris.Add(i0); tris.Add(i0 + 2); tris.Add(i0 + 1);
            }

            var mesh = new Mesh { name = "Дорога" };
            if (verts.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var go = new GameObject("Дорога");
            go.transform.SetParent(_content, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            var mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;
            mc.enabled = true;
            go.isStatic = true;
        }

        void BuildMarkers(Material mat)
        {
            var path = _map.Paths[0];
            void Mark(string name, Vector3 p)
            {
                var s = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                s.name = name;
                s.transform.SetParent(_content, false);
                s.transform.position = p + Vector3.up * 0.5f;
                s.transform.localScale = Vector3.one * 1.1f;
                var c = s.GetComponent<Collider>();
                if (c != null)
                {
                    if (Application.isPlaying) Destroy(c);
                    else Object.DestroyImmediate(c);
                }
                var r = s.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = mat;
            }
            Mark("Старт", path.Samples[0].Pos);
            Mark("Выход", path.Samples[^1].Pos);
            var label = new GameObject("Сид_" + _Seed);
            label.transform.SetParent(_content, false);
            label.transform.position = path.Samples[path.Samples.Count / 2].Pos + Vector3.up * 4f;
        }

        // ---------------- Проверка маршрута ----------------

        public List<string> ValidateRoute()
        {
            var issues = new List<string>();
            if (_map == null || _map.Paths.Count == 0)
            {
                issues.Add("Маршрут не построен.");
                return issues;
            }
            var s = _map.Paths[0].Samples;
            for (int i = 0; i < s.Count; i += 4)
            {
                var p = s[i].Pos;
                float halfW = s[i].HalfWidth;
                Vector3 right = s[i].Right;

                if (!Physics.Raycast(p + Vector3.up * 3f, Vector3.down, out var down, 8f,
                        ~0, QueryTriggerInteraction.Ignore))
                {
                    issues.Add($"[{i}] под дорогой нет земли @ z={p.z:0}");
                    continue;
                }
                if (down.point.y > p.y + 0.55f)
                    issues.Add($"[{i}] ступенька {down.point.y - p.y:0.00} м @ z={p.z:0}");
                if (down.point.y < p.y - 2.5f)
                    issues.Add($"[{i}] провал {p.y - down.point.y:0.00} м @ z={p.z:0}");

                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 probe = p + right * (side * (halfW + 3f)) + Vector3.up * 2f;
                    if (Physics.Raycast(probe, Vector3.down, out var hit, 6f,
                            ~0, QueryTriggerInteraction.Ignore))
                    {
                        if (hit.point.y > p.y + 1.5f)
                            issues.Add($"[{i}] бок {side}: +{hit.point.y - p.y:0.0} м @ z={p.z:0}");
                    }
                }
            }
            return issues;
        }
    }
}
