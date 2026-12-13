using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    /// <summary>
    /// Универсальная рама. Свободная — компактный квадрат профиля, четыре (или шесть) пустых
    /// точек колёс. Поднеси к совместимому корпусу и подтверди: корпус защёлкивается в Body,
    /// рама принимает конфигурацию (FBX шасси, позиции колёс, коллайдер).
    ///
    /// Рама — корень машины (Vehicle). Колёса и дополнительные моторы крепятся к раме, руль и кресла —
    /// к штатным точкам корпуса. Визуал меняется подменой FBX в контейнере configVisuals —
    /// код установки от модели не зависит.
    /// </summary>
    public class ChassisFrame : Part
    {
        [SerializeField] ChassisConfig[] configs;
        [Tooltip("Дочерние визуалы по индексу configs; до установки — компактный квадрат.")]
        [SerializeField] Transform[] configVisuals;
        [SerializeField] Transform compactVisual;
        [SerializeField] BoxCollider box;
        [SerializeField] string bodyPointName = "Body";

        /// <summary>Максимальная дистанция «поверхность к поверхности» для установки, м.</summary>
        public const float InstallRange = 2.5f;

        ChassisConfig active;
        public ChassisConfig Active => active;
        public bool IsConfigured => active != null;
        public Part InstalledBody { get; private set; }

        static readonly List<ChassisFrame> registry = new List<ChassisFrame>();
        public static IReadOnlyList<ChassisFrame> All => registry;

        public override SlotType NativeSlot => SlotType.Body;
        public override bool WorksInBody => true;

        AttachPoint frontPower, rearPower;

        protected override void Awake()
        {
            // Добавляем в конец до кеширования Points, сохраняя сетевые индексы старых точек.
            frontPower = PowerMount("AP_FramePowerFront", "Перед рамы · мотор / ускоритель");
            rearPower = PowerMount("AP_FramePowerRear", "Зад рамы · мотор / ускоритель");
            base.Awake();
        }

        AttachPoint PowerMount(string key, string title)
        {
            var node = transform.Find(key);
            if (node == null)
            {
                node = new GameObject(key).transform;
                node.SetParent(transform, false);
            }
            node.gameObject.SetActive(false);
            if (!node.TryGetComponent(out AttachPoint ap)) ap = node.gameObject.AddComponent<AttachPoint>();
            ap.ConfigureFramePowerMount(title);
            return ap;
        }

        static void PlacePowerMount(AttachPoint ap, Vector3 anchor)
        {
            ap.transform.localPosition = anchor;
            ap.gameObject.SetActive(true);
        }

        void OnEnable() => registry.Add(this);
        void OnDisable() => registry.Remove(this);

        public ChassisConfig ConfigFor(Part hull)
        {
            if (hull == null || configs == null) return null;
            foreach (var c in configs)
                if (c != null && c.hullDisplayName == hull.DisplayName) return c;
            return null;
        }

        public bool CanInstall(Part hull)
        {
            if (hull == null || hull == this) return false;
            if (hull is ChassisFrame) return false;
            if (InstalledBody != null || FindBodyPoint()?.Occupied == true) return false;
            if (hull.IsCarried || hull.MountedOn != null) return false;
            if (hull.GetComponent<Vehicle>() == null) return false;
            if (hull.Vehicle != null && hull.Vehicle.RootPart != hull) return false;
            return ConfigFor(hull) != null;
        }

        /// <summary>
        /// Единые правила установки для подсветки (клиент) и хоста:
        /// совместимость + доступность + дистанция поверхности. Одни и те же проверки.
        /// </summary>
        public static bool CanInstallAt(ChassisFrame frame, Part hull)
        {
            if (frame == null || hull == null) return false;
            if (!frame.CanInstall(hull)) return false;
            if (!Tutorial.AllowInstallChassis(frame, hull)) return false;
            return SurfaceDistance(frame, hull) <= InstallRange;
        }

        /// <summary>Кратчайшее расстояние от рамы до поверхности корпуса (по коллайдерам).</summary>
        public static float SurfaceDistance(ChassisFrame frame, Part hull)
        {
            if (frame == null || hull == null) return float.MaxValue;
            Vector3 pos = frame.transform.position;
            float best = float.MaxValue;
            bool any = false;
            foreach (var c in hull.GetComponentsInChildren<Collider>(true))
            {
                if (c == null || !c.enabled) continue;
                any = true;
                Vector3 p = c.ClosestPoint(pos);
                float d = (p - pos).sqrMagnitude;
                if (d < best) best = d;
            }
            if (!any) return Vector3.Distance(pos, hull.transform.position);
            return Mathf.Sqrt(best);
        }

        public AttachPoint FindBodyPoint()
        {
            string want = ChassisConfig.Bare(bodyPointName);
            foreach (var p in Points)
                if (p != null && p.Slot == SlotType.Body && ChassisConfig.Bare(p.name) == want)
                    return p;
            foreach (var p in Points)
                if (p != null && p.Slot == SlotType.Body && !ChassisConfig.IsWheelPointName(p.name))
                    return p;
            return null;
        }

        /// <summary>Авторитет: установить корпус на раму.</summary>
        public bool TryInstall(Part hull, Vehicle vehicle)
        {
            if (!Authority.IsAuthority || vehicle == null) return false;
            if (!CanInstall(hull)) return false;
            var body = FindBodyPoint();
            if (body == null || body.Occupied) return false;
            if (!vehicle.CanInstallHull(this, hull, body)) return false;
            vehicle.ApplyInstallHull(this, hull, body);
            return true;
        }

        /// <summary>
        /// Вызывается Vehicle.ApplyInstallHull ДО ApplyAttach: выставляет точку Body и
        /// выравнивает раму параллельно корпусу (одинаковый yaw, без крена от рук).
        /// </summary>
        public void PrepareInstall(Part hull, AttachPoint bodyPoint)
        {
            if (hull == null || bodyPoint == null) return;
            var cfg = ConfigFor(hull);
            if (cfg != null)
            {
                bodyPoint.transform.localPosition = cfg.bodyOffset;
                bodyPoint.transform.localRotation = Quaternion.Euler(cfg.bodyEuler);
            }

            // Рама параллельно корпусу: тот же yaw, pitch/roll = 0 (не перпендикулярно).
            var yaw = hull.transform.eulerAngles.y;
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            // Так, чтобы точка Body совпала с текущей позицией корпуса.
            transform.position = hull.transform.position
                - transform.rotation * bodyPoint.transform.localPosition;
            if (TryGetComponent(out Rigidbody rb))
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
        }

        /// <summary>После ApplyAttach корпуса — конфиг: визуал, колёса, коллайдер.</summary>
        public void OnBodyInstalled(Part hull)
        {
            if (hull == null || hull == this) return;
            var cfg = ConfigFor(hull);
            if (cfg == null)
            {
                Debug.LogWarning($"[JunkRace] Рама: нет конфигурации для «{hull.DisplayName}»");
                return;
            }
            if (InstalledBody == hull && active == cfg && chassisModelInstance != null) return;

            InstalledBody = hull;
            active = cfg;

            RememberCompact();
            ShowConfigVisual(cfg);
            RefreshDimensions();
            TransferWheelsFrom(hull);
        }

        Vector3 compactCenter, compactSize;
        readonly Dictionary<AttachPoint, Vector3> compactPoints = new();
        MeshFilter extension;
        Mesh railMesh;

        void RememberCompact()
        {
            if (compactPoints.Count != 0) return;
            if (box != null) { compactCenter = box.center; compactSize = box.size; }
            foreach (var p in Points)
                if (p != null && ChassisConfig.IsWheelPointName(p.name))
                    compactPoints.Add(p, p.transform.localPosition);
        }

        public void RefreshDimensions()
        {
            var cfg = active;
            if (cfg == null) return;
            // Позиции точек колёс из конфигурации; уже стоящие колёса едут с точками.
            // Средняя пара включается только если в конфиге задана (4 или 6 точек).
            foreach (var p in Points)
            {
                if (p == null || !ChassisConfig.IsWheelPointName(p.name)) continue;
                p.transform.localPosition = cfg.WheelLocal(p.name);
                p.gameObject.SetActive(cfg.HasWheelPoint(p.name));
            }

            if (box != null)
            {
                box.center = cfg.colliderCenter;
                box.size = cfg.ExpandedSize;
            }

            PlacePowerMount(frontPower, cfg.powerFront + Vector3.forward * cfg.extraPerEnd);
            PlacePowerMount(rearPower, cfg.powerRear - Vector3.forward * cfg.extraPerEnd);
            UpdateRails(cfg);
            Vehicle?.MarkMassDirty();
        }

        void UpdateRails(ChassisConfig cfg)
        {
            if (cfg.extraPerSide == 0 && cfg.extraPerEnd == 0 || chassisModelInstance == null)
            {
                if (extension != null) extension.gameObject.SetActive(false);
                return;
            }

            if (extension == null)
            {
                extension = new GameObject("Лонжероны и выносные оси").AddComponent<MeshFilter>();
                extension.transform.SetParent(transform, false);
                extension.gameObject.AddComponent<MeshRenderer>();
                railMesh = new Mesh { name = "Профиль рамы" };
                extension.sharedMesh = railMesh;
            }
            extension.gameObject.SetActive(true);
            var renderer = extension.GetComponent<MeshRenderer>();
            foreach (var source in chassisModelInstance.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (source.sharedMaterial == null) continue;
                renderer.sharedMaterial = source.sharedMaterial;
                break;
            }
            ChassisRails.Build(railMesh, cfg);
            if (OpenWorldIsland.Active) OpenWorldIsland.Active.FitRailHardware(extension.transform, cfg);
        }

        void OnDestroy()
        {
            if (railMesh != null) Destroy(railMesh);
        }

        public void OnBodyDetached(Part hull)
        {
            if (InstalledBody != hull) return;
            InstalledBody = null;
            active = null;
            ShowCompactVisual();
            if (!frontPower.Occupied) frontPower.gameObject.SetActive(false);
            if (!rearPower.Occupied) rearPower.gameObject.SetActive(false);
            if (extension != null) extension.gameObject.SetActive(false);
            if (box != null) { box.center = compactCenter; box.size = compactSize; }
            foreach (var pair in compactPoints)
                if (pair.Key != null) pair.Key.transform.localPosition = pair.Value;
            // Колёсные точки корпуса могли быть сняты — на раме всегда 4 угла.
            foreach (var p in Points)
                if (p != null && ChassisConfig.IsWheelPointName(p.name))
                    p.gameObject.SetActive(!ChassisConfig.Bare(p.name).Contains("Middle"));
            Vehicle?.MarkMassDirty();
        }

        /// <summary>Колёса с колёсных точек корпуса — на одноимённые точки рамы.</summary>
        public void TransferWheelsFrom(Part hull)
        {
            if (hull == null) return;
            var hullVehicle = hull.Vehicle;
            var frameVehicle = Vehicle;
            if (frameVehicle == null) return;

            foreach (var hp in hull.Points)
            {
                if (hp == null || hp.Slot != SlotType.Wheel || hp.Occupant == null) continue;
                var wheel = hp.Occupant;
                var target = MatchWheelPoint(hp);
                if (target == null || target.Occupant != null) continue;

                if (hullVehicle != null) hullVehicle.ApplyDetach(wheel, Vector3.zero);
                else if (wheel.MountedOn != null)
                {
                    wheel.MountedOn.Occupant = null;
                    wheel.MountedOn = null;
                    wheel.Vehicle = null;
                }
                frameVehicle.ApplyAttach(wheel, target);
                hp.gameObject.SetActive(false);
            }
        }

        AttachPoint MatchWheelPoint(AttachPoint hullPoint)
        {
            string n = ChassisConfig.Bare(hullPoint.name);
            // Имена корпуса: Колесо_ПЛ/ПП/ЗЛ/ЗП (СЛ/СП — средние, на раме только при 6 точках).
            bool front = n.Contains("ПЛ") || n.Contains("ПП") || hullPoint.Steers;
            bool left = n.Contains("Л");
            if (n.Contains("ЗЛ") || n.Contains("ЗЗ")) front = false;
            if (n.Contains("ЗЛ") || n.Contains("ЗП")) front = false;
            if (n.Contains("ПЛ") || n.Contains("ПП")) front = true;
            bool middle = n.Contains("СЛ") || n.Contains("СП");

            string want = middle
                ? (left ? "Wheel_MiddleLeft" : "Wheel_MiddleRight")
                : front
                    ? (left ? "Wheel_FrontLeft" : "Wheel_FrontRight")
                    : (left ? "Wheel_RearLeft" : "Wheel_RearRight");

            foreach (var p in Points)
                if (p != null && ChassisConfig.Bare(p.name) == want && p.gameObject.activeInHierarchy)
                    return p;

            // Средняя пара не встала (конфиг без неё) — ближайшая свободная угловая.
            if (middle)
            {
                foreach (var p in Points)
                    if (p != null && ChassisConfig.IsWheelPointName(p.name)
                        && !ChassisConfig.Bare(p.name).Contains("Middle")
                        && p.gameObject.activeInHierarchy && p.Occupant == null)
                        return p;
            }
            return null;
        }

        GameObject chassisModelInstance;
        internal GameObject WheelHardwareVisual => chassisModelInstance != null
            ? chassisModelInstance : compactVisual != null ? compactVisual.gameObject : null;

        void ShowConfigVisual(ChassisConfig cfg)
        {
            // По индексу в configs: два конфига могут ссылаться на один FBX.
            int idx = configs != null ? System.Array.IndexOf(configs, cfg) : -1;
            if (configVisuals != null)
            {
                for (int i = 0; i < configVisuals.Length; i++)
                    if (configVisuals[i] != null)
                        configVisuals[i].gameObject.SetActive(i == idx);
            }
            if (compactVisual != null) compactVisual.gameObject.SetActive(false);
            chassisModelInstance = idx >= 0 && configVisuals != null && idx < configVisuals.Length
                ? configVisuals[idx]?.gameObject : null;
        }

        void ShowCompactVisual()
        {
            if (compactVisual != null) compactVisual.gameObject.SetActive(true);
            if (configVisuals != null)
                foreach (var t in configVisuals)
                    if (t != null) t.gameObject.SetActive(false);
            chassisModelInstance = null;
        }

        /// <summary>Сборка в редакторе: точки, коллайдер, визуалы из FBX.</summary>
        public void EditorSetup(ChassisConfig[] cfgs, BoxCollider collider, Transform compact, Transform[] visuals)
        {
            configs = cfgs;
            box = collider;
            compactVisual = compact;
            configVisuals = visuals;
            ShowCompactVisual();
        }
    }
}
