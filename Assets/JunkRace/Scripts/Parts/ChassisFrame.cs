using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    /// <summary>
    /// Универсальная рама. Свободная — компактный квадрат профиля, четыре пустые точки колёс,
    /// можно катить колёса до установки корпуса. Поднеси к совместимому корпусу и подтверди (E):
    /// корпус защёлкивается в точку Body, рама принимает конфигурацию (FBX шасси, позиции колёс,
    /// коллайдер), уже стоящие колёса переезжают на одноимённые точки. Пустые слоты не заполняются.
    /// Повторное подтверждение не дублирует детали.
    ///
    /// Рама — корень машины (Vehicle), как корпус. Корпус после установки становится деталью Body.
    /// </summary>
    public class ChassisFrame : Part
    {
        [SerializeField] ChassisConfig[] configs;
        [Tooltip("Дочерние визуалы по индексу configs; до установки — компактный квадрат.")]
        [SerializeField] Transform[] configVisuals;
        [SerializeField] Transform compactVisual;
        [SerializeField] BoxCollider box;
        [SerializeField] string bodyPointName = "Body";

        ChassisConfig active;
        public ChassisConfig Active => active;
        public bool IsConfigured => active != null;
        public Part InstalledBody { get; private set; }

        static readonly List<ChassisFrame> registry = new List<ChassisFrame>();
        public static IReadOnlyList<ChassisFrame> All => registry;

        public override SlotType NativeSlot => SlotType.Body;
        public override bool WorksInBody => true;

        void OnEnable() => registry.Add(this);
        void OnDisable() => registry.Remove(this);

        public ChassisConfig ConfigFor(Part hull)
        {
            if (hull == null || configs == null) return null;
            foreach (var c in configs)
                if (c != null && c.hullDisplayName == hull.DisplayName) return c;
            return null;
        }

        /// <summary>Свободная рама у совместимого корпуса (для подсказки установки).</summary>
        public static ChassisFrame FindInstallable(Part hull)
        {
            if (hull == null) return null;
            foreach (var f in registry)
                if (f != null && f.CanInstall(hull)) return f;
            return null;
        }

        public bool CanInstall(Part hull)
        {
            if (hull == null || hull == this) return false;
            if (hull is ChassisFrame) return false;
            if (InstalledBody != null || FindBodyPoint()?.Occupied == true) return false;
            if (hull.IsCarried || hull.MountedOn != null) return false;
            // Корпус-корень (с Vehicle) и свободный.
            if (hull.GetComponent<Vehicle>() == null) return false;
            if (hull.Vehicle != null && hull.Vehicle.RootPart != hull) return false;
            return ConfigFor(hull) != null;
        }

        public AttachPoint FindBodyPoint()
        {
            foreach (var p in Points)
                if (p != null && p.Slot == SlotType.Body && (p.name == bodyPointName || p.name.EndsWith(bodyPointName)))
                    return p;
            foreach (var p in Points)
                if (p != null && p.Slot == SlotType.Body && !ChassisConfig.IsWheelPointName(p.name))
                    return p;
            return null;
        }

        /// <summary>Авторитет: установить корпус на раму. Клиенты — по PartAttached/событию.</summary>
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

        /// <summary>Вызывается Vehicle после ApplyAttach корпуса — применяем конфигурацию.</summary>
        public void OnBodyInstalled(Part hull)
        {
            if (hull == null || hull == this) return;
            var cfg = ConfigFor(hull);
            if (cfg == null)
            {
                Debug.LogWarning($"[JunkRace] Рама: нет конфигурации для «{hull.DisplayName}»");
                return;
            }
            // Повтор / дубль события — не перестраиваем.
            if (InstalledBody == hull && active == cfg) return;

            InstalledBody = hull;
            active = cfg;

            var body = FindBodyPoint();
            if (body != null)
            {
                body.transform.localPosition = cfg.bodyOffset;
                body.transform.localRotation = Quaternion.Euler(cfg.bodyEuler);
            }

            // Позиции точек колёс — из конфигурации; уже стоящие колёса едут с точками.
            foreach (var p in Points)
                if (p != null && ChassisConfig.IsWheelPointName(p.name))
                    p.transform.localPosition = cfg.WheelLocal(p.name);

            if (box != null)
            {
                box.center = cfg.colliderCenter;
                box.size = cfg.colliderSize;
            }

            TransferWheelsFrom(hull);
            ShowConfigVisual(cfg);
            Vehicle?.MarkMassDirty();
        }

        public void OnBodyDetached(Part hull)
        {
            if (InstalledBody != hull) return;
            InstalledBody = null;
            active = null;
            ShowCompactVisual();
            Vehicle?.MarkMassDirty();
        }

        /// <summary>Колёса, стоявшие на колёсных точках корпуса, — на одноимённые точки рамы.</summary>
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

                // Снимаем с машины корпуса (не рамы), затем ставим на точку рамы.
                if (hullVehicle != null) hullVehicle.ApplyDetach(wheel, Vector3.zero);
                else if (wheel.MountedOn != null) { wheel.MountedOn.Occupant = null; wheel.MountedOn = null; wheel.Vehicle = null; }
                frameVehicle.ApplyAttach(wheel, target);
                // Слот корпуса гасим — колёса теперь только на раме.
                hp.gameObject.SetActive(false);
            }
        }

        AttachPoint MatchWheelPoint(AttachPoint hullPoint)
        {
            string n = hullPoint.name;
            // Имена корпуса: Колесо_ПЛ/ПП/ЗЛ/ЗП/СЛ/СП.
            bool front = n.Contains("ПЛ") || n.Contains("ПП") || hullPoint.Steers;
            bool left = n.Contains("Л");
            // Средние пары — на раме нет, не переносим.
            if (n.Contains("СЛ") || n.Contains("СП")) return null;
            if (n.Contains("ЗЛ") || n.Contains("ЗП")) front = false;
            if (n.Contains("ПЛ") || n.Contains("ПП")) front = true;

            string want = front
                ? (left ? "Wheel_FrontLeft" : "Wheel_FrontRight")
                : (left ? "Wheel_RearLeft" : "Wheel_RearRight");
            // По умолчанию левое/правое — по знаку X точки корпуса.
            if (!n.Contains("Л") && !n.Contains("П") || n.Contains("С"))
            {
                // уточняем по позиции
            }
            foreach (var p in Points)
                if (p != null && p.name == want) return p;

            // Запасной вариант: ближайшая по мировой позиции.
            AttachPoint best = null;
            float bestD = float.MaxValue;
            foreach (var p in Points)
            {
                if (p == null || !ChassisConfig.IsWheelPointName(p.name)) continue;
                if (p.Occupant != null) continue;
                float d = (p.transform.position - hullPoint.transform.position).sqrMagnitude;
                if (d < bestD) { bestD = d; best = p; }
            }
            return best;
        }

        void ShowConfigVisual(ChassisConfig cfg)
        {
            SetActiveVisual(cfg.chassisModel, true);
            if (compactVisual != null) compactVisual.gameObject.SetActive(false);
        }

        void ShowCompactVisual()
        {
            if (compactVisual != null) compactVisual.gameObject.SetActive(true);
            if (configVisuals == null) return;
            foreach (var t in configVisuals)
                if (t != null) t.gameObject.SetActive(false);
        }

        void SetActiveVisual(string modelName, bool on)
        {
            if (configVisuals == null) return;
            foreach (var t in configVisuals)
            {
                if (t == null) continue;
                bool match = t.name == modelName || t.name.EndsWith(modelName);
                t.gameObject.SetActive(on && match);
            }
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
