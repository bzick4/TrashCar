using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace JunkRace.EditorTools
{
    /// <summary>
    /// MountainBiomeLab: изолированная сцена горного биома в стиле референсов
    /// (крупные формы, тёплый свет, дымка, редкие камни/ёлки). Меню JunkRace → MountainBiomeLab.
    /// Основную карту, RouteGenerator, T1 (импульс камеры) и мультиплеер не трогает.
    /// </summary>
    public static class MountainBiomeLabBuilder
    {
        const string ScenePath = "Assets/Scenes/MountainBiomeLab.unity";
        const string SeedKey = "JunkRace.MountainBiomeLab.Seed";
        public const int FirstSeed = 42;

        [MenuItem("JunkRace/MountainBiomeLab/Собрать сцену")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            int seed = EditorPrefs.GetInt(SeedKey, FirstSeed);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            BuildInto(seed);
            EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), ScenePath);
            Debug.Log($"[MountainBiomeLab] {ScenePath} · сид {seed}. Открыть и Play; E — за руль.");
        }

        [MenuItem("JunkRace/MountainBiomeLab/Пересобрать открытую сцену")]
        public static void RebuildOpen()
        {
            var lab = Object.FindFirstObjectByType<MountainBiomeLab>();
            if (lab == null)
            {
                Debug.LogWarning("[MountainBiomeLab] Нет MountainBiomeLab — сначала «Собрать сцену».");
                return;
            }
            lab.Rebuild();
            EditorSceneManager.MarkSceneDirty(lab.gameObject.scene);
            EditorSceneManager.SaveScene(lab.gameObject.scene);
            Debug.Log($"[MountainBiomeLab] Пересобрано · сид {lab.Seed}.");
        }

        [MenuItem("JunkRace/MountainBiomeLab/Следующий сид и пересборка")]
        public static void NextSeed()
        {
            var lab = Object.FindFirstObjectByType<MountainBiomeLab>();
            int seed = lab != null ? lab.Seed + 1 : FirstSeed + 1;
            EditorPrefs.SetInt(SeedKey, seed);
            if (lab == null) { Build(); return; }
            lab.Rebuild(seed);
            EditorSceneManager.MarkSceneDirty(lab.gameObject.scene);
            EditorSceneManager.SaveScene(lab.gameObject.scene);
            Debug.Log($"[MountainBiomeLab] Сид {seed}.");
        }

        [MenuItem("JunkRace/MountainBiomeLab/Проверить маршрут (2 сида)")]
        public static void ValidateTwoSeeds()
        {
            var lab = Object.FindFirstObjectByType<MountainBiomeLab>();
            if (lab == null)
            {
                Debug.LogWarning("[MountainBiomeLab] Нет MountainBiomeLab.");
                return;
            }
            int[] seeds = { FirstSeed, FirstSeed + 1 };
            int fail = 0;
            foreach (int seed in seeds)
            {
                lab.Rebuild(seed);
                Physics.SyncTransforms();
                var issues = lab.ValidateRoute();
                if (issues.Count == 0)
                    Debug.Log($"[MountainBiomeLab] Сид {seed}: маршрут свободен.");
                else
                {
                    fail++;
                    int shown = Mathf.Min(issues.Count, 8);
                    for (int i = 0; i < shown; i++)
                        Debug.LogWarning($"[MountainBiomeLab] Сид {seed}: {issues[i]}");
                    if (issues.Count > shown)
                        Debug.LogWarning($"[MountainBiomeLab] Сид {seed}: … ещё {issues.Count - shown}.");
                }
            }
            lab.Rebuild(seeds[0]);
            EditorSceneManager.MarkSceneDirty(lab.gameObject.scene);
            EditorSceneManager.SaveScene(lab.gameObject.scene);
            EditorPrefs.SetInt(SeedKey, seeds[0]);
            Debug.Log(fail == 0
                ? "[MountainBiomeLab] Оба сида: проход свободен."
                : $"[MountainBiomeLab] Проблемы у {fail} из {seeds.Length} сидов.");
        }

        static void BuildInto(int seed)
        {
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.farClipPlane = 1200f;
            camGo.AddComponent<AudioListener>();

            // Боевой вид = штатный LookBuilder/Atmosphere той же игры (небо, туман, ambient,
            // постобработка, холмы-задник). Не выдумываем свой свет — иначе lab не читается как игра.
            LookBuilder.ResetMaterialCache();
            LookBuilder.ApplyEnvironment(cam);
            AtmosphereBuilder.Apply(cam);

            var labGo = new GameObject("MountainBiomeLab");
            var lab = labGo.AddComponent<MountainBiomeLab>();
            var so = new SerializedObject(lab);
            so.FindProperty("_Seed").intValue = seed;
            so.ApplyModifiedPropertiesWithoutUndo();
            lab.Rebuild(seed);
            lab.RebindColliders();
            ScatterProps(lab);

            var player = BuildPlayer(new Vector3(0f, 1.2f, -22f));
            SnapToGround(player.transform);
            var follow = camGo.AddComponent<FollowCamera>();
            Set(follow, "player", player);
            Set(player, "cameraTransform", cam.transform);
            var fso = new SerializedObject(follow);
            fso.FindProperty("firstPerson").boolValue = false;
            fso.ApplyModifiedPropertiesWithoutUndo();

            BuildSimpleCar(new Vector3(3f, 1.15f, -10f), Quaternion.identity);
            foreach (var v in Object.FindObjectsByType<Vehicle>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (v == null) continue;
                var tp = v.transform.position;
                if (tp.z > -35f && tp.z < 12f)
                    SnapToGround(v.transform, 1.15f);
            }

            new GameObject("InGameMenu").AddComponent<InGameMenu>();
        }

        /// <summary>
        /// Редкие крупные камни/ёлки из Prefab/Route — силуэт и глубина как на референсах.
        /// Не мелкая россыпь: сетка ~20 м, только склон/высота, не на дороге.
        /// </summary>
        static void ScatterProps(MountainBiomeLab lab)
        {
            var rocks = ModelFitter.FindAll("Assets/Prefab/Route/Rock");
            var pines = ModelFitter.FindAll("Assets/Prefab/Route/Pine");
            if (rocks.Count == 0) rocks.AddRange(ModelFitter.FindAll("Assets/Prefab/Route/Mountain"));
            if (pines.Count == 0) pines.AddRange(ModelFitter.FindAll("Assets/Prefab/Route/Tree"));
            if (rocks.Count == 0 && pines.Count == 0) return;

            var parent = lab.transform.Find("Content");
            if (parent == null) return;
            var box = new GameObject("Props");
            box.transform.SetParent(parent, false);

            int seed = lab.Seed;
            var f = MountainBiomeForms.For(seed);
            const float step = 18f;
            int placed = 0;
            const int maxProps = 180;
            const float xMin = -230f, xMax = 230f, zMin = -40f, zMax = 430f;

            Random.State prev = Random.state;
            Random.InitState(seed * 997 + 13);
            try
            {
                for (float z = zMin + step; z < zMax - step && placed < maxProps; z += step)
                for (float x = xMin + step; x < xMax - step && placed < maxProps; x += step)
                {
                    float jx = x + Mathf.PerlinNoise(seed * 0.13f + z * 0.05f, z * 0.07f) * 12f - 6f;
                    float jz = z + Mathf.PerlinNoise(jx * 0.06f, seed * 0.17f + x * 0.04f) * 12f - 6f;

                    float y = MountainBiomeForms.Height(jx, jz, seed);
                    float y2 = MountainBiomeForms.Height(jx + 4f, jz, seed);
                    float y3 = MountainBiomeForms.Height(jx, jz + 4f, seed);
                    float slope = Mathf.Abs(y2 - y) + Mathf.Abs(y3 - y);

                    // Ближе 10 м к оси дороги — не ставим.
                    Vector3 probe = new Vector3(jx, y, jz);
                    if (Physics.Raycast(probe + Vector3.up * 30f, Vector3.down, out var roadHit, 50f,
                            ~0, QueryTriggerInteraction.Ignore))
                    {
                        if (roadHit.collider != null && roadHit.collider.name.StartsWith("Дорога")
                            && roadHit.distance < 35f)
                            continue;
                    }

                    float center = MountainBiomeForms.ValleyCenter(jz, f);
                    float lat = jx - center;
                    bool wantRock = slope > 3.5f && y > MountainBiomeForms.ValleyFloor(jz) + 4f;
                    bool wantPine = slope > 0.5f && slope <= 4.5f
                                    && y > MountainBiomeForms.ValleyFloor(jz) + 1f
                                    && Mathf.Abs(lat) < 95f;

                    // Каменная стена вдоль выходного обрыва: линейная гряда, не сыпучка.
                    float nearExitWall = Mathf.Exp(-Mathf.Pow((jz - f.ExitWallZ) / 22f, 2f))
                                       * Mathf.Exp(-Mathf.Pow((jx - f.ExitWallX) / 18f, 2f));
                    bool wantWall = nearExitWall > 0.35f && slope > 2f;

                    // Сухие стволы на гребнях (редко, крупно).
                    bool wantTrunk = slope > 4f && y > MountainBiomeForms.ValleyFloor(jz) + 12f
                                     && Random.value < 0.08f && rocks.Count > 0;

                    GameObject template = null;
                    float scale = 1f;
                    bool isPine = false;
                    bool isWall = false;
                    if (wantWall && rocks.Count > 0)
                    {
                        template = rocks[Random.Range(0, rocks.Count)];
                        scale = Random.Range(6f, 12f);
                        isWall = true;
                    }
                    else if (wantTrunk)
                    {
                        template = rocks[Random.Range(0, rocks.Count)];
                        scale = Random.Range(5f, 9f);
                        isWall = true; // без мелких коллайдеров-мусора
                    }
                    else if (wantRock && rocks.Count > 0 && (!wantPine || Random.value > 0.45f))
                    {
                        template = rocks[Random.Range(0, rocks.Count)];
                        scale = Random.Range(3.5f, 9f);
                    }
                    else if (wantPine && pines.Count > 0)
                    {
                        template = pines[Random.Range(0, pines.Count)];
                        scale = Random.Range(4f, 8f);
                        isPine = true;
                    }
                    if (template == null) continue;

                    var inst = Object.Instantiate(template, box.transform);
                    inst.name = template.name + "_" + placed;
                    inst.SetActive(true);
                    inst.transform.position = new Vector3(jx, y - 0.3f, jz);
                    // У стены — чуть вытянут вдоль обрыва.
                    inst.transform.rotation = isWall
                        ? Quaternion.Euler(0f, Mathf.Atan2(f.ExitWallX - jx, 0.1f) * Mathf.Rad2Deg + 90f, 0f)
                        : Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
                    inst.transform.localScale = isWall
                        ? new Vector3(scale * 1.4f, scale, scale * 0.7f)
                        : Vector3.one * scale;
                    if (isPine || isWall)
                    {
                        foreach (var col in inst.GetComponentsInChildren<Collider>(true))
                        {
                            if (col is MeshCollider mc && !mc.convex)
                                Object.DestroyImmediate(mc);
                        }
                    }
                    placed++;
                }
            }
            finally
            {
                Random.state = prev;
            }
        }

        static PlayerController BuildPlayer(Vector3 pos)
        {
            var go = new GameObject("Player");
            go.transform.position = pos;
            Prim(PrimitiveType.Capsule, "Тело", go.transform, Vector3.zero,
                 new Vector3(0.6f, 0.85f, 0.6f), new Color(1f, 0.55f, 0.1f), false);
            var cc = go.AddComponent<CharacterController>();
            cc.height = 1.7f;
            cc.radius = 0.3f;
            cc.center = Vector3.zero;
            Prim(PrimitiveType.Cube, "Нос", go.transform, new Vector3(0f, 0.45f, 0.3f),
                 new Vector3(0.22f, 0.15f, 0.22f), Color.black, false);
            var hold = new GameObject("HoldPoint").transform;
            hold.SetParent(go.transform, false);
            hold.localPosition = new Vector3(0f, 0.3f, 1.5f);
            var pc = go.AddComponent<PlayerController>();
            var carry = go.AddComponent<PlayerCarry>();
            go.AddComponent<PartCard>();
            Set(carry, "holdPoint", hold);
            return pc;
        }

        /// <summary>
        /// Опустить на рельеф. CharacterController — Collider: состояние ДО отключения
        /// читаем заранее, иначе Move вызывается на выключенном контроллере.
        /// </summary>
        static void SnapToGround(Transform t, float lift = 0.85f)
        {
            if (t == null) return;
            var cc = t.GetComponent<CharacterController>();
            bool ccWas = cc == null || cc.enabled;

            var own = t.GetComponentsInChildren<Collider>(true);
            var was = new bool[own.Length];
            for (int i = 0; i < own.Length; i++)
            {
                was[i] = own[i].enabled;
                own[i].enabled = false;
            }
            if (cc != null) cc.enabled = false;
            Physics.SyncTransforms();

            Vector3 p = t.position;
            var hits = Physics.RaycastAll(new Vector3(p.x, p.y + 12f, p.z), Vector3.down, 40f,
                ~0, QueryTriggerInteraction.Ignore);
            float best = float.MinValue;
            bool found = false;
            foreach (var h in hits)
            {
                if (h.collider == null) continue;
                if (h.collider.GetComponentInParent<CharacterController>() != null) continue;
                if (h.collider.transform.IsChildOf(t)) continue;
                if (h.point.y > best) { best = h.point.y; found = true; }
            }
            if (found) p.y = best + lift;
            t.position = p;

            for (int i = 0; i < own.Length; i++)
                if (own[i] != null) own[i].enabled = was[i];
            if (cc != null) cc.enabled = ccWas;
            Physics.SyncTransforms();
        }

        static void BuildSimpleCar(Vector3 pos, Quaternion rot)
        {
            var root = new GameObject("Машина");
            root.transform.SetPositionAndRotation(pos, rot);

            var hullGo = new GameObject("Корпус");
            hullGo.transform.SetParent(root.transform, false);
            var hullRb = hullGo.AddComponent<Rigidbody>();
            hullRb.mass = 50f;
            hullRb.interpolation = RigidbodyInterpolation.Interpolate;

            Prim(PrimitiveType.Cube, "Дно", hullGo.transform, Vector3.zero,
                 new Vector3(1.8f, 0.35f, 3.2f), new Color(0.75f, 0.7f, 0.65f));
            Prim(PrimitiveType.Cube, "Борт_Л", hullGo.transform, new Vector3(-0.85f, 0.35f, 0f),
                 new Vector3(0.14f, 0.55f, 3.2f), new Color(0.7f, 0.65f, 0.6f), false);
            Prim(PrimitiveType.Cube, "Борт_П", hullGo.transform, new Vector3(0.85f, 0.35f, 0f),
                 new Vector3(0.14f, 0.55f, 3.2f), new Color(0.7f, 0.65f, 0.6f), false);

            var hull = hullGo.AddComponent<Part>();
            ConfigurePart(hull, "Корпус лаборатории", PartCategory.Hull, 50f, 99999f);

            var apSteer = Point(hullGo.transform, "Руль", new Vector3(0f, 0.4f, 0.7f), SlotType.Steering);
            var apSeat = Point(hullGo.transform, "Водитель", new Vector3(0f, 0.4f, 0.1f), SlotType.Seat, driver: true);
            var apEng = Point(hullGo.transform, "Мотор", new Vector3(0f, 0.45f, -1.1f), SlotType.Engine);
            const float wheelY = -0.15f;
            var apFL = Point(hullGo.transform, "Wheel_FL", new Vector3(-0.75f, wheelY, 1.05f), SlotType.Wheel, steers: true);
            var apFR = Point(hullGo.transform, "Wheel_FR", new Vector3(0.75f, wheelY, 1.05f), SlotType.Wheel, steers: true);
            var apRL = Point(hullGo.transform, "Wheel_RL", new Vector3(-0.75f, wheelY, -1.05f), SlotType.Wheel);
            var apRR = Point(hullGo.transform, "Wheel_RR", new Vector3(0.75f, wheelY, -1.05f), SlotType.Wheel);

            var vehicle = hullGo.AddComponent<Vehicle>();
            var seatNode = new GameObject("Seat").transform;
            seatNode.SetParent(hullGo.transform, false);
            seatNode.localPosition = new Vector3(0f, 0.55f, 0.1f);
            Set(vehicle, "seat", seatNode);

            PreMount(MakeWheel(root.transform, "Колесо_Л"), apFL);
            PreMount(MakeWheel(root.transform, "Колесо_П"), apFR);
            PreMount(MakeWheel(root.transform, "Колесо_ЗЛ"), apRL);
            PreMount(MakeWheel(root.transform, "Колесо_ЗП"), apRR);
            PreMount(MakeEngine(root.transform), apEng);
            PreMount(MakeSteering(root.transform), apSteer);
            PreMount(MakeSeat(root.transform), apSeat);
        }

        static void PreMount(Component part, AttachPoint point)
        {
            if (part == null || point == null) return;
            if (part.TryGetComponent(out Rigidbody rb)) Object.DestroyImmediate(rb);
            part.transform.SetParent(point.transform, false);
            part.transform.localPosition = Vector3.zero;
            part.transform.localRotation = Quaternion.identity;
        }

        static void ConfigurePart(Part p, string displayName, PartCategory cat, float mass, float breakImpulse)
        {
            var so = new SerializedObject(p);
            so.FindProperty("category").enumValueIndex = (int)cat;
            so.FindProperty("displayName").stringValue = displayName;
            so.FindProperty("mass").floatValue = mass;
            so.FindProperty("breakImpulse").floatValue = breakImpulse;
            so.FindProperty("buoyancy").floatValue = 0f;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static AttachPoint Point(Transform owner, string name, Vector3 localPos, SlotType slot,
                                 bool steers = false, bool driver = false)
        {
            var go = new GameObject("AP_" + name);
            go.transform.SetParent(owner, false);
            go.transform.localPosition = localPos;
            var ap = go.AddComponent<AttachPoint>();
            var so = new SerializedObject(ap);
            so.FindProperty("slot").enumValueIndex = (int)slot;
            so.FindProperty("steers").boolValue = steers;
            so.FindProperty("driver").boolValue = driver;
            so.ApplyModifiedPropertiesWithoutUndo();
            return ap;
        }

        static WheelPart MakeWheel(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 7f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            var p = go.AddComponent<WheelPart>();
            ConfigurePart(p, "Колесо", PartCategory.Drive, 7f, 600f);
            var so = new SerializedObject(p);
            so.FindProperty("radius").floatValue = 0.38f;
            so.FindProperty("traction").floatValue = 650f;
            so.FindProperty("grip").floatValue = 600f;
            so.FindProperty("rollingResistance").floatValue = 3f;
            so.ApplyModifiedPropertiesWithoutUndo();

            var pivot = new GameObject("Pivot").transform;
            pivot.SetParent(go.transform, false);
            var tire = Prim(PrimitiveType.Cylinder, "Шина", pivot, Vector3.zero,
                            new Vector3(0.76f, 0.12f, 0.76f), new Color(0.15f, 0.15f, 0.15f), false);
            tire.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);

            var colGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            colGo.name = "Коллайдер_шины";
            colGo.transform.SetParent(go.transform, false);
            colGo.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            colGo.transform.localScale = new Vector3(0.76f, 0.12f, 0.76f);
            var mesh = colGo.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(colGo.GetComponent<Collider>());
            Object.DestroyImmediate(colGo.GetComponent<MeshRenderer>());
            Object.DestroyImmediate(colGo.GetComponent<MeshFilter>());
            var mc = colGo.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;
            mc.convex = true;
            Set(p, "visual", pivot);
            return p;
        }

        static EnginePart MakeEngine(Transform parent)
        {
            var go = new GameObject("Мотор");
            go.transform.SetParent(parent, false);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 15f;
            var p = go.AddComponent<EnginePart>();
            ConfigurePart(p, "Мотор", PartCategory.Drive, 15f, 450f);
            var box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(0.5f, 0.4f, 0.5f);
            var body = Prim(PrimitiveType.Cube, "Корпус", go.transform, Vector3.zero,
                            new Vector3(0.5f, 0.4f, 0.5f), new Color(0.85f, 0.2f, 0.15f), false);
            var so = new SerializedObject(p);
            so.FindProperty("power").floatValue = 4500f;
            so.FindProperty("shaker").objectReferenceValue = body.transform;
            so.ApplyModifiedPropertiesWithoutUndo();
            return p;
        }

        static SteeringPart MakeSteering(Transform parent)
        {
            var go = new GameObject("Руль");
            go.transform.SetParent(parent, false);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 4f;
            var p = go.AddComponent<SteeringPart>();
            ConfigurePart(p, "Руль", PartCategory.Control, 4f, 400f);
            var box = go.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.3f, 0f);
            box.size = new Vector3(0.4f, 0.6f, 0.2f);
            Prim(PrimitiveType.Cylinder, "Стойка", go.transform, new Vector3(0f, 0.25f, 0f),
                 new Vector3(0.06f, 0.25f, 0.06f), Color.gray, false);
            var wheelVis = Prim(PrimitiveType.Cylinder, "Баранка", go.transform, new Vector3(0f, 0.5f, 0f),
                                new Vector3(0.35f, 0.05f, 0.35f), new Color(0.2f, 0.2f, 0.2f), false);
            wheelVis.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            return p;
        }

        static SeatPart MakeSeat(Transform parent)
        {
            var go = new GameObject("Кресло");
            go.transform.SetParent(parent, false);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 8f;
            var p = go.AddComponent<SeatPart>();
            ConfigurePart(p, "Кресло", PartCategory.Special, 8f, 300f);
            var box = go.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.25f, 0f);
            box.size = new Vector3(0.45f, 0.5f, 0.45f);
            Prim(PrimitiveType.Cube, "Сиденье", go.transform, new Vector3(0f, 0.2f, 0f),
                 new Vector3(0.45f, 0.1f, 0.45f), new Color(0.3f, 0.3f, 0.35f), false);
            Prim(PrimitiveType.Cube, "Спина", go.transform, new Vector3(0f, 0.45f, -0.2f),
                 new Vector3(0.45f, 0.4f, 0.08f), new Color(0.3f, 0.3f, 0.35f), false);
            return p;
        }

        static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 localPos,
                               Vector3 scale, Color color, bool keepCollider = true)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            if (!keepCollider) Object.DestroyImmediate(go.GetComponent<Collider>());
            var r = go.GetComponent<Renderer>();
            if (r != null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null) shader = Shader.Find("Standard");
                r.sharedMaterial = new Material(shader) { color = color };
            }
            return go;
        }

        static void Set(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            so.FindProperty(field).objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
