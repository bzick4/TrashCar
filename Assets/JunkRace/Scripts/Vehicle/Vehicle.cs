using System;
using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    /// <summary>
    /// Машина = корпус-корень с одним Rigidbody. Прикрученные детали становятся
    /// его детьми, и их коллайдеры работают как один составной коллайдер.
    /// Все решения (прикрепить, оторвать, физика деталей) — только на авторитете.
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(Part))]
    public class Vehicle : MonoBehaviour
    {
        [SerializeField] Transform seat;
        [Tooltip("Сдвиг центра масс вниз, чтобы не кувыркалась от каждого чиха.")]
        [SerializeField] Vector3 centerOfMassOffset = new Vector3(0f, -0.3f, 0f);
        [SerializeField] float waterDrag = 1.5f;
        [Tooltip("Гашение вращения в воде, чтобы машина не болталась.")]
        [SerializeField] float waterAngularDrag = 2f;
        [Tooltip("Поворот в воде при наличии руля (рад/с²).")]
        [SerializeField] float waterTurn = 1.5f;
        [Tooltip("Насколько можно крутить машину в прыжке (рад/с² ), если есть руль.")]
        [SerializeField] float airControl = 3f;
        [Tooltip("Сколько секунд без земли, прежде чем включится управление в воздухе. Иначе лёгкая машина,\n" +
                 "подскакивая на кочках, ловит толчки «газ — нос вниз» и клюёт на ходу.")]
        [SerializeField] float airControlDelay = 0.3f;
        [Header("Аркадная подвеска и прыжки")]
        [SerializeField, Min(0.1f)] float suspensionSpringScale = 1f;
        [SerializeField, Min(0f)] float suspensionDampingScale = 1f;
        [SerializeField, Min(0.1f)] float suspensionTravelScale = 1f;
        [SerializeField, Min(0f)] float obstacleCompressionSpeed = 1.25f;
        [SerializeField, Min(0f)] float airUprightStrength = 8f;
        [SerializeField, Min(0f)] float airRotationDamping = 4f;
        [SerializeField, Min(0f)] float landingLookAhead = 0.4f;
        [SerializeField, Range(0f, 1f)] float trickStabilization = 0.08f;

        internal float SuspensionSpringScale => suspensionSpringScale;
        internal float SuspensionDampingScale => suspensionDampingScale;
        internal float SuspensionTravelScale => suspensionTravelScale;
        internal float ObstacleCompressionSpeed => obstacleCompressionSpeed;

        [Header("Сброс (R)")]
        [Tooltip("Куда смотрит дорога, если на сцене нет TrackBounds. Сброс ставит машину носом сюда.")]
        [SerializeField] Vector3 roadForward = Vector3.forward;
        [Tooltip("Ниже этой высоты машина считается упавшей за край и сбрасывается сама.")]
        [SerializeField] float fallResetY = -15f;
        [Tooltip("На сколько метров назад по дороге отодвинуть машину при сбросе.")]
        [SerializeField] float resetBack = 2f;
        [Tooltip("На какой высоте над землёй поставить машину при сбросе (дальше упадёт на колёса).")]
        [SerializeField] float resetHeight = 1.2f;
        [Tooltip("Сколько секунд можно пробыть вне трассы (сгенерированный маршрут), прежде чем вернёт.")]
        [SerializeField] float offRouteDelay = 1.2f;

        [Header("Вылет водителя")]
        [Tooltip("С какого удара (резкая смена скорости, м/с) водитель может вылететь.")]
        [SerializeField] float ejectFromDv = 5f;
        [Tooltip("Удар, после которого водитель в кресле вылетает наверняка.")]
        [SerializeField] float ejectFullDv = 17f;
        [Tooltip("Без кресла водитель стоит — вылетает во столько раз чаще.")]
        [SerializeField] float standingEjectFactor = 1.5f;
        float ejectCooldown;
        bool pendingEject;
        Vector3 ejectFling;
        const float TrainRecoveryDelay = 1f, TrainRecoveryBack = 24f;
        double trainRecoveryAt;
        ulong trainRecoveryDriver;
        Vector3 trainImpactPosition;
        internal bool TrainRecoveryPending => trainRecoveryAt > 0d;
        float airTime;
        float offRouteTime, routeCheckTimer;
        bool onRoute = true;
        // Срезание: дольше ShortcutDelay секунд не по дороге (за край больше ShortcutTolerance м) — обратно.
        const float ShortcutDelay = 3f, ShortcutTolerance = 1.2f;
        float offRoadTime;
        bool onRoad = true;
        Vector3 lastSafePosition;
        bool hasSafePosition;
        const float ResetMargin = 3f;   // отступ от ограждений при возврате на трассу

        public int TeamId;   // для командного режима, пока не используется

        /// <summary>
        /// Хозяин машины: каждый игрок строит свою. Первый, кто прикрутил деталь или сел за руль, — хозяин.
        /// Чужую машину нельзя водить, разбирать и докручивать (пассажиром — можно).
        /// </summary>
        public const ulong NoOwner = ulong.MaxValue;
        public ulong OwnerId { get; private set; } = NoOwner;
        public bool IsOwned => OwnerId != NoOwner;
        public void ApplyOwner(ulong id) => OwnerId = id;
        /// <summary>Этот игрок может водить и строить машину (ничья или его).</summary>
        public bool MayUse(ulong id) => !IsOwned || OwnerId == id;

        /// <summary>Пересчитать массу и центр масс (корпус перевернули).</summary>
        internal int AssemblyRevision { get; private set; }

        public void MarkMassDirty()
        {
            massDirty = true;
            AssemblyRevision++;
        }

        public Rigidbody Body { get; private set; }
        public Part RootPart { get; private set; }
        public IReadOnlyList<Part> Parts => parts;
        public int PartCount => parts.Count;

        [SerializeField, Min(0.1f)] float nitroBurnSeconds = 13f;   // полный бак — 13 с
        ThrusterPart activeThruster;
        float nitroRemaining = 1f, nitroThrust, nitroSpeed, nitroBonus;
        float nitroRefillSeconds, nitroForceScale;
        double nitroRefillStart;
        bool nitroNeedsRelease;
        /// <summary>Буфер короткого тапа Shift: FixedUpdate не должен пропускать нажатие между физшагами.</summary>
        float nitroPressBuffer;
        const float NitroPressBufferSeconds = 0.15f;
        byte remoteNitroCharge, remoteNitroState;
        int lastShownNitro = -1;
        internal event Action NitroGaugeChanged;

        void PublishNitroGauge()
        {
            if (NitroGaugeChanged == null) return;
            int charge = HasNitro ? Mathf.RoundToInt(NitroCharge * 100f) : -1;
            if (charge == lastShownNitro) return;
            lastShownNitro = charge;
            NitroGaugeChanged.Invoke();
        }

        internal bool HasNitro => Authority.IsAuthority ? nitroThrust > 0f : (remoteNitroState & 4) != 0;
        internal float NitroBonus => Authority.IsAuthority ? nitroBonus : (remoteNitroState & 3) switch
        {
            1 => 0.15f,
            2 => 0.20f,
            3 => 0.25f,
            _ => 0f,
        };
        internal float NitroCharge => Authority.IsAuthority
            ? nitroRefillSeconds > 0f
                ? Mathf.Lerp(nitroRemaining, 1f, (float)((Time.timeAsDouble - nitroRefillStart) / nitroRefillSeconds))
                : nitroRemaining
            : remoteNitroCharge / 100f;
        internal float NitroForceScale(ThrusterPart thruster) =>
            activeThruster == thruster ? nitroForceScale : 0f;
        internal byte NitroNetState => (byte)((HasNitro ? 4 : 0) | (nitroBonus >= 0.25f ? 3 :
            nitroBonus >= 0.20f ? 2 : nitroBonus > 0f ? 1 : 0));

        internal void ApplyNitroState(byte charge, byte state)
        {
            remoteNitroCharge = charge;
            remoteNitroState = state;
            PublishNitroGauge();
        }

        /// <summary>
        /// Сколько «ед» (процентов полного бака) в секунду возвращается после остановки.
        /// Бак = 100 ед. Ставка зависит от того, сколько потратили; полностью пустой — фиксированные 1.5 мин.
        /// </summary>
        static float NitroRefillRate(float spent01)
        {
            if (spent01 >= 0.91f) return 1f;
            if (spent01 > 0.50f) return 1.5f;
            return 2f;
        }

        void StopNitro()
        {
            if (nitroBonus <= 0f) return;
            float spent = Mathf.Clamp01(1f - nitroRemaining);
            // Полностью выжгли — общее восполнение 70 с (вне ставок по процентам).
            nitroRefillSeconds = spent >= 0.999f ? 70f : spent * 100f / NitroRefillRate(spent);
            nitroRefillStart = Time.timeAsDouble;
            nitroBonus = 0f;
            nitroForceScale = 0f;
        }

        void TickNitro(float dt, bool hold)
        {
            bool pressed = HasDriver && (Input.Special || nitroPressBuffer > 0f);
            if (!pressed) nitroNeedsRelease = false;
            if (!pressed || hold || TrainRecoveryPending || nitroThrust <= 0f || nitroRemaining <= 0f)
            {
                if (nitroBonus > 0f)
                {
                    nitroNeedsRelease = pressed;
                    StopNitro();
                }
            }

            bool canBoost = pressed && !nitroNeedsRelease && !hold && !TrainRecoveryPending && nitroThrust > 0f;
            if (nitroRefillSeconds > 0f)
            {
                float charge = NitroCharge;
                if (charge >= 1f)
                {
                    nitroRemaining = 1f;
                    nitroRefillSeconds = 0f;
                    nitroNeedsRelease = false;
                    canBoost = pressed && !hold && !TrainRecoveryPending && nitroThrust > 0f;
                }
                else if (canBoost && nitroRemaining > 0f)
                {
                    // При повторном нажатии тратим остаток вместе с тем, что уже восстановилось.
                    nitroRemaining = charge;
                    nitroRefillSeconds = 0f;
                }
                else return;
            }
            if (!canBoost) return;

            if (nitroBonus == 0f || nitroSpeed <= 0f)
            {
                // Берём обычную максималку этой сборки. У машины без мотора есть базовый
                // предел для движения на одном ускорителе.
                float usualSpeed = VehicleStats.Estimate(MountedParts()).TopSpeedKmh / 3.6f;
                nitroSpeed = usualSpeed > 0f ? usualSpeed : 8f;
            }
            const float tolerance = 0.00001f;
            nitroRemaining = Mathf.Max(0f, nitroRemaining - dt / Mathf.Max(0.1f, nitroBurnSeconds));
            if (nitroRemaining < tolerance) nitroRemaining = 0f;
            float spent = 1f - nitroRemaining + tolerance;
            // Потрачено до 50% → +15%, 50–91% → +20%, 91%+ → +25%.
            nitroBonus = spent >= 0.91f ? 0.25f : spent > 0.50f ? 0.20f : 0.15f;
            float targetSpeed = nitroSpeed * (1f + nitroBonus);
            float availableAcceleration = Mathf.Clamp((targetSpeed - Mathf.Abs(ForwardSpeed)) / dt, 0f, 5f);
            nitroForceScale = Mathf.Min(1f, Body.mass * availableAcceleration / nitroThrust);
        }

        IEnumerable<(Part part, SlotType slot)> MountedParts()
        {
            foreach (var part in parts) yield return (part, part.Slot);
        }

        public IPartInput Driver { get; private set; }
        public bool HasDriver => Driver != null;
        /// <summary>В машине кто-то есть: водитель или пассажир в кресле.</summary>
        public bool HasAnyone
        {
            get
            {
                if (HasDriver) return true;
                foreach (var p in parts) if (p.IsOccupied) return true;
                return false;
            }
        }
        public IPartInput Input => Driver ?? NullPartInput.Instance;
        public Transform Seat => seat != null ? seat : transform;

        /// <summary>Поставить точку посадки (корпус переезжают на раму — кресло едет с ним).</summary>
        public void SetSeat(Transform t) => seat = t;

        /// <summary>Передать детали другой машине (корпус → рама), не отрывая их от иерархии.</summary>
        public void AbsorbPartsFrom(Vehicle from)
        {
            if (from == null || from == this) return;
            var list = new List<Part>(from.parts);
            foreach (var p in list)
            {
                if (p == null || p == from.RootPart) continue;
                p.Vehicle = this;
                if (!parts.Contains(p)) parts.Add(p);
            }
            MarkMassDirty();
        }

        public event Action<Part> PartAttached;
        public event Action<Part> PartDetached;
        public static event Action<Vehicle> AnyDriverEntered;
        public static event Action<Vehicle, bool> GroundedChanged;

        readonly List<Part> parts = new List<Part>();
        readonly List<(Part part, Vector3 impulse)> pendingBreaks = new List<(Part, Vector3)>();
        bool massDirty = true;
        int groundedWheels, groundedThisStep;
        int paddlingWheels, paddlingThisStep;

        /// <summary>Длительность последнего прыжка до контакта, с (0 — не в воздухе / нет данных).</summary>
        public float LastLandingAirTime { get; private set; }
        /// <summary>Скорость снижения до первого контакта, м/с (положительная, 0 — нет данных).</summary>
        public float LastLandingFallSpeed { get; private set; }
        /// <summary>Сторона первого контакта: −1 лево, +1 право, 0 — по центру / все разом.</summary>
        public float LastLandingSide { get; private set; }

        bool _landingCapture;
        float _fallVelY;
        float _sideSum;
        int _sideCount;
        float _airStartTime;
        float _sideCollectUntil;

        /// <summary>Сколько тяги мотор даёт каждому колесу на земле в этом шаге физики (Н, со знаком газа).</summary>
        public float WheelDriveForce { get; private set; }
        /// <summary>Сумма мощности деталей в слотах «Мотор», Вт.</summary>
        public float TotalPower { get; private set; }
        public float DragCoefficient { get; private set; }
        /// <summary>Качество руля 0..1: сумма AsSteering деталей в слотах «Руль», не больше 1.</summary>
        public float SteerQuality { get; private set; }
        /// <summary>Защита от бортов (ArmorPart в слоте «Борт»), 0..ArmorPart.MaxProtection.</summary>
        public float Protection { get; private set; }
        bool armorLeft, armorRight;

        /// <summary>Висит ли боковина на этой стороне (знак side: минус — слева). Колёса отодвигаются от неё.</summary>
        public bool HasSideArmor(float side) => side < 0f ? armorLeft : armorRight;
        public bool IsGrounded => groundedWheels > 0;
        /// <summary>Сколько колёс держало машину в прошлом шаге (на земле или в воде), минимум 1.</summary>
        public int SupportingWheels => groundedWheels + paddlingWheels > 0
            ? groundedWheels + paddlingWheels : Mathf.Max(1, wheelParts.Count);
        /// <summary>Машина в воде (по прошлому шагу физики).</summary>
        public bool InWater { get; private set; }
        /// <summary>Скорость вперёд, м/с (на клиенте — по движению трансформа).</summary>
        public float ForwardSpeed => Vector3.Dot(Authority.IsAuthority ? Body.linearVelocity : clientVelocity, transform.forward);

        Vector3 lastPosition, clientVelocity;

        /// <summary>Колесо сообщает, что стоит на земле. lateral — X колеса в локальных осях машины (для наклона камеры).</summary>
        public void ReportGrounded(float lateral = 0f)
        {
            groundedThisStep++;
            // Окно первых контактов: пока идёт захват прыжка (_landingCapture) и ещё короткое
            // время после посадки — боковые колёса могут приземлиться на разные шаги физики.
            if (_landingCapture || Time.fixedTime <= _sideCollectUntil)
            {
                _sideSum += lateral;
                _sideCount++;
                if (_sideCount > 0)
                    LastLandingSide = Mathf.Clamp(_sideSum / _sideCount, -1f, 1f);
            }
        }

        /// <summary>Колесо сообщает, что гребёт в воде.</summary>
        public void ReportPaddling() => paddlingThisStep++;

        /// <summary>Все машины на сцене — вместо FindObjectsByType (он перебирает всю сцену).</summary>
        public static readonly List<Vehicle> All = new List<Vehicle>();
        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        void Awake()
        {
            Body = GetComponent<Rigidbody>();
            Body.interpolation = RigidbodyInterpolation.Interpolate;
            RootPart = GetComponent<Part>();
            RootPart.Vehicle = this;
            if (seat != null)
            {
                var center = transform.InverseTransformPoint(seat.position);
                center.x = 0f;
                seat.position = transform.TransformPoint(center);
            }
            parts.Add(RootPart);
            if (!TryGetComponent<EngineSound>(out _)) gameObject.AddComponent<EngineSound>();   // звук мотора (молчит, пока мотора нет)
        }

        /// <summary>
        /// Детали, прикрученные прямо в сцене (тележка уже с колёсиками), регистрируем как прикрученные.
        /// Делается одинаково у хоста и клиентов: сцена у всех одна.
        /// </summary>
        void Start()
        {
            foreach (var point in RootPart.Points)
            {
                if (point == null || point.Occupied) continue;
                for (int i = 0; i < point.transform.childCount; i++)
                {
                    if (point.transform.GetChild(i).TryGetComponent(out Part p) && p != RootPart && p.Vehicle == null)
                    {
                        ApplyAttach(p, point);
                        break;
                    }
                }
            }
        }

        /// <summary>На месте водителя прикручено кресло (иначе водитель стоит).</summary>
        public bool HasDriverChair
        {
            get
            {
                foreach (var p in parts) if (p is SeatPart s && s.IsDriverChair) return true;
                return false;
            }
        }

        /// <summary>Шанс вылететь при ударе такой силы (Δv, м/с): в кресле — по силе удара, стоя — в 1.5 раза выше.</summary>
        public float EjectChance(float dv)
        {
            float chance = Mathf.Clamp01((dv - ejectFromDv) / Mathf.Max(0.1f, ejectFullDv - ejectFromDv));
            if (!HasDriverChair) chance *= standingEjectFactor;
            return Mathf.Clamp01(chance);
        }

        public void SetDriver(IPartInput driver)
        {
            StopNitro();
            Driver = driver;
            ejectCooldown = Time.time + 1f;   // только сел — не выкидываем от толчка при посадке
            pendingEject = false;
            if (driver != null) AnyDriverEntered?.Invoke(this);
        }

        public bool Has(PartCategory category)
        {
            foreach (var p in parts) if (p.Category == category) return true;
            return false;
        }

        // ---------------- Прикрепление / отрыв ----------------

        public static bool NeedsChassis(AttachPoint point)
        {
            if (GameSession.Mode != GameMode.OpenWorld || point == null) return false;
            var owner = point.Owner;
            if (owner == null || owner is ChassisFrame || owner.Category != PartCategory.Hull) return false;
            var bodyPoint = owner.MountedOn;
            return bodyPoint == null || bodyPoint.Slot != SlotType.Body ||
                   bodyPoint.Owner is not ChassisFrame frame || frame.InstalledBody != owner;
        }

        public bool CanAttach(Part part, AttachPoint point)
        {
            return part != null && point != null
                && !point.Occupied
                && point.Owner != null && point.Owner.Vehicle == this
                && point.Owner != part
                && !NeedsChassis(point)
                && part.Vehicle == null
                && part.GetComponent<Vehicle>() == null   // корпус-корень не прикручивается к другой машине
                && point.Accepts(part);
        }

        /// <summary>Можно ли защёлкнуть корпус на этой точке Body универсальной рамы.</summary>
        public bool CanInstallHull(ChassisFrame frame, Part hull, AttachPoint bodyPoint)
        {
            return frame != null && hull != null && bodyPoint != null
                && bodyPoint.Owner == frame && frame.Vehicle == this
                && !bodyPoint.Occupied
                && hull.GetComponent<Vehicle>() != null   // корпус — свободный корень
                && hull.Vehicle != null && hull.Vehicle.RootPart == hull
                && !hull.IsCarried && hull.MountedOn == null
                && frame.CanInstall(hull);
        }

        /// <summary>
        /// Корпус → точка Body рамы. Сначала выравниваем раму параллельно корпусу и точку Body
        /// по конфигурации, затем колёса корпуса переезжают на точки рамы, детали корпуса
        /// переходят в эту машину, корпус теряет Vehicle и защёлкивается в Body.
        /// Клиенты — по EvtInstallChassis → ApplyInstallHull (та же логика).
        /// </summary>
        public void ApplyInstallHull(ChassisFrame frame, Part hull, AttachPoint bodyPoint)
        {
            if (frame == null || hull == null || bodyPoint == null) return;
            if (bodyPoint.Occupant != null && bodyPoint.Occupant != hull)
            {
                Debug.LogWarning($"[JunkRace] Установка: точка Body занята ({bodyPoint.Occupant.name})");
                return;
            }
            if (frame.Vehicle != this)
            {
                Debug.LogWarning("[JunkRace] Установка: frame.Vehicle != this");
                return;
            }

            var hullVehicle = hull.GetComponent<Vehicle>();
            if (hullVehicle == null || hullVehicle == this)
            {
                Debug.LogWarning("[JunkRace] Установка: у корпуса нет своего Vehicle");
                return;
            }

            // Хирургия без физики: обоих в кинематику, иначе RB корпуса дёрнется и разъединит.
            if (frame.TryGetComponent(out Rigidbody frameRb))
            {
                frameRb.isKinematic = true;
                frameRb.linearVelocity = Vector3.zero;
                frameRb.angularVelocity = Vector3.zero;
            }
            if (hullVehicle.Body != null)
            {
                hullVehicle.Body.isKinematic = true;
                hullVehicle.Body.linearVelocity = Vector3.zero;
                hullVehicle.Body.angularVelocity = Vector3.zero;
            }

            // 0. Рама параллельно корпусу, точка Body — по конфигурации (до переноса корпуса).
            frame.PrepareInstall(hull, bodyPoint);

            // 1. Колёса корпуса — на точки рамы (пока у корпуса ещё свой Vehicle).
            frame.TransferWheelsFrom(hull);

            // 2. Остальные детали (мотор, руль, кресло) остаются детьми корпуса, но в этой машине.
            AbsorbPartsFrom(hullVehicle);
            if (hullVehicle.Driver != null) hullVehicle.SetDriver(null);

            // 3. Снимаем Vehicle корпуса — дальше он обычная деталь.
            // EngineSound [RequireComponent(Vehicle)] не даёт снять Vehicle; Vehicle не даёт снять Rigidbody.
            // Порядок: звук (+ AudioSource) → Vehicle → Rigidbody (явно, не только в ApplyAttach).
            foreach (var sound in hull.GetComponents<EngineSound>())
            {
                var src = sound.GetComponent<AudioSource>();
                DestroyImmediate(sound);
                if (src != null) DestroyImmediate(src);
            }
            if (World.Net != null) World.Net.UnregisterVehicle(hullVehicle);
            DestroyImmediate(hullVehicle);
            if (hull.TryGetComponent(out Vehicle _))
            {
                Debug.LogError("[JunkRace] Установка: Vehicle корпуса не снялся — прерываю, чтобы не разъединять физику.");
                if (frameRb != null) frameRb.isKinematic = false;
                return;
            }

            // Rigidbody корпуса — только после Vehicle (иначе RequireComponent не даст).
            if (hull.TryGetComponent(out Rigidbody hullRb))
                DestroyImmediate(hullRb);

            // 4. Корпус → Body рамы; OnBodyInstalled применит конфигурацию (визуал, колёса, коллайдер).
            ApplyAttach(hull, bodyPoint);

            // Кресло корпуса — точка посадки машины рамы.
            var seat = hull.transform.Find("Seat");
            if (seat != null) SetSeat(seat);

            // Рама снова живая физика (на хосте — динамическая).
            // Сначала синхронизируем трансформы: иначе коллайдеры корпуса ещё стоят в старых
            // позициях, проникновение разруливается ударом — и машину уносит.
            Physics.SyncTransforms();
            if (frameRb != null)
            {
                frameRb.isKinematic = !Authority.IsAuthority;
                if (!frameRb.isKinematic)
                {
                    frameRb.linearVelocity = Vector3.zero;
                    frameRb.angularVelocity = Vector3.zero;
                    frameRb.ResetInertiaTensor();
                    frameRb.WakeUp();
                }
            }

            // Контроль: корпус должен висеть на Body, без своего RB.
            bool stillMounted = hull.MountedOn == bodyPoint;
            bool stillHasRb = hull.TryGetComponent(out Rigidbody _);
            if (!stillMounted || stillHasRb)
                Debug.LogError($"[JunkRace] Установка: после ApplyAttach MountedOn={(stillMounted ? "ok" : "нет")}, RB={(stillHasRb ? "остался" : "снят")}");
        }

        /// <summary>Прикрутить (только авторитет). Клиенты получают событие и вызывают ApplyAttach.</summary>
        public bool Attach(Part part, AttachPoint point)
        {
            if (!Authority.IsAuthority) return false;
            if (!CanAttach(part, point)) return false;
            ApplyAttach(part, point);
            return true;
        }

        /// <summary>Само прикручивание без проверок. На клиенте вызывается по событию с хоста.</summary>
        public void ApplyAttach(Part part, AttachPoint point)
        {
            if (part == null || point == null) return;
            if (point.Occupant != null && point.Occupant != part) return;

            if (part.TryGetComponent(out Rigidbody rb)) DestroyImmediate(rb);

            part.transform.SetParent(point.transform, false);
            part.transform.localPosition = Vector3.zero;
            part.transform.localRotation = part.MountRotation(point);
            part.SetCollidersEnabled(true);
            // У корпуса на раме уже есть точная точка Body из модели шасси.
            bool isChassisBody = point.Slot == SlotType.Body && point.Owner is ChassisFrame;
            if (point.Slot != SlotType.Wheel && !isChassisBody && !point.UseMountPosition) SettleOnHull(part, point);
            part.SetMountedPhysics(true);

            point.Occupant = part;
            part.MountedOn = point;
            part.Vehicle = this;
            if (!parts.Contains(part)) parts.Add(part);
            MarkMassDirty();

            part.OnAttached();
            // Корпус встал на Body рамы — рама применяет конфигурацию (и на клиентах).
            if (point.Owner is ChassisFrame chassis && point.Slot == SlotType.Body)
                chassis.OnBodyInstalled(part);
            PartAttached?.Invoke(part);
        }

        static readonly RaycastHit[] settleHits = new RaycastHit[16];

        /// <summary>
        /// Деталь встаёт вплотную на корпус: точка крепления может висеть над полом (модель корпуса
        /// не совпала с коробками, перевёрнутый корпус) — опускаем деталь, пока низом не коснётся
        /// своего корпуса (не дальше 0.6 м). Одинаково у хоста и клиентов: геометрия у всех одна.
        /// </summary>
        void SettleOnHull(Part part, AttachPoint point)
        {
            var owner = point.Owner;
            if (owner == null) return;
            if (point.SettleOnModel && SettleOnModel(part, point, owner)) return;
            Physics.SyncTransforms();

            bool any = false;
            Bounds b = default;
            foreach (var c in part.GetComponentsInChildren<Collider>())
            {
                if (!c.enabled || c.isTrigger || c.GetComponentInParent<Part>() != part) continue;
                if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            }
            if (!any) return;

            Vector3 down = -point.transform.up;
            // Луч из центра детали вниз; низ детали — по её рамке вдоль «вниз» точки.
            Vector3 from = b.center;
            float toBottom = Mathf.Abs(Vector3.Dot(b.extents, new Vector3(Mathf.Abs(down.x), Mathf.Abs(down.y), Mathf.Abs(down.z))));
            const float maxGap = 0.6f;
            int n = Physics.RaycastNonAlloc(from, down, settleHits, toBottom + maxGap, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var h = settleHits[i];
                if (h.collider.GetComponentInParent<Part>() != owner) continue;   // только свой корпус
                if (h.distance < best) best = h.distance;
            }
            if (best == float.MaxValue) return;
            float gap = best - toBottom;
            if (gap > 0.01f && gap <= maxGap) part.transform.position += down * gap;
        }

        /// <summary>
        /// Прижать деталь к видимой модели корпуса: сначала вниз (стоит на корпусе), если под ней корпуса нет —
        /// вбок, к корпусу (багажник, борта, подножки). Двигаем и вверх, если деталь утонула.
        /// </summary>
        bool SettleOnModel(Part part, AttachPoint point, Part owner)
        {
            var frame = point.transform;

            bool any = false;
            Bounds b = default;
            foreach (var c in part.GetComponentsInChildren<Collider>())
            {
                if (!c.enabled || c.isTrigger || c.GetComponentInParent<Part>() != part) continue;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 w;
                    if (c is BoxCollider box)
                    {
                        Vector3 k = new Vector3((i & 1) == 0 ? -0.5f : 0.5f, (i & 2) == 0 ? -0.5f : 0.5f, (i & 4) == 0 ? -0.5f : 0.5f);
                        w = c.transform.TransformPoint(box.center + Vector3.Scale(box.size, k));
                    }
                    else
                    {
                        Bounds cb = c.bounds;
                        w = cb.center + Vector3.Scale(cb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    }
                    Vector3 l = frame.InverseTransformPoint(w);
                    if (!any) { b = new Bounds(l, Vector3.zero); any = true; } else b.Encapsulate(l);
                }
            }
            if (!any) return false;

            if (point.FramePowerMount)
            {
                part.transform.localPosition -= new Vector3(b.center.x, b.min.y, b.center.z);
                return true;
            }
            var hullPts = HullShape.Points(owner, frame);
            if (hullPts.Count == 0) return false;
            const float maxGap = 0.6f, maxSink = 0.35f, clearance = 0.005f;
            Vector3 axis = Vector3.down;
            float gap = 0f;
            // Боковина висит на борту нижним краем — по высоте не трогаем, только прижимаем к корпусу.
            bool side = point.Slot == SlotType.Side;
            if (side)
            {
                // Прижим по нормали точки (наружу = +Z): Gap меряем вглубь корпуса (−Z),
                // иначе HullShape по «главной оси» брал X/Z и рама оставалась с зазором.
                Vector3 outward = frame.forward;
                outward.y = 0f;
                if (outward.sqrMagnitude < 1e-6f) return true;
                outward.Normalize();
                if (!HullShape.Gap(hullPts, b, -outward, out gap) || gap > maxGap || gap < -maxSink) return true;
                part.transform.position -= outward * (gap - clearance);   // gap > 0 — вдвигаем в корпус
                return true;
            }
            if (!HullShape.Gap(hullPts, b, axis, out gap) || gap > maxGap || gap < -maxSink)
            {
                // Под деталью корпуса нет — тянемся к нему вбок, по главной оси от детали к центру корпуса.
                Vector3 to = frame.InverseTransformPoint(owner.transform.position) - b.center;
                to.y = 0f;
                axis = Mathf.Abs(to.x) >= Mathf.Abs(to.z) ? new Vector3(Mathf.Sign(to.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(to.z));
                if (!HullShape.Gap(hullPts, b, axis, out gap) || gap > maxGap || gap < -maxSink) return true;
            }
            part.transform.position += frame.TransformDirection(axis) * (gap - clearance);
            return true;
        }

        /// <summary>Оторвать (только авторитет).</summary>
        public void Detach(Part part, Vector3 impulse)
        {
            if (!Authority.IsAuthority) return;
            ApplyDetach(part, impulse);
        }

        /// <summary>Сам отрыв. На клиенте — по событию с хоста, тело остаётся кинематическим.</summary>
        public void ApplyDetach(Part part, Vector3 impulse)
        {
            if (part == null || part.Vehicle != this || part == RootPart) return;

            // Сначала отваливается всё, что висело на этой детали.
            foreach (var p in part.Points)
                if (p.Occupant != null) ApplyDetach(p.Occupant, impulse * 0.5f);

            bool authority = Authority.IsAuthority;
            Vector3 velocity = authority ? Body.GetPointVelocity(part.transform.position) : Vector3.zero;

            // Кресло сорвало вместе с пассажиром: его выбрасывает по инерции (у каждого — у себя, по событию отрыва).
            if (part is SeatPart seat && seat.Occupant != null)
            {
                Vector3 carVel = authority ? velocity : transform.forward * ForwardSpeed;
                World.ApplyLeaveSeat(seat.Occupant, carVel * 0.7f + impulse.normalized * 3f + Vector3.up * 4f);
            }

            if (part.MountedOn != null) part.MountedOn.Occupant = null;
            var mount = part.MountedOn;
            part.MountedOn = null;
            part.Vehicle = null;
            parts.Remove(part);
            part.transform.SetParent(null, true);
            part.SetMountedPhysics(false);

            // Корпус сняли с рамы — рама возвращается в компакт.
            if (mount != null && mount.Owner is ChassisFrame chassis && mount.Slot == SlotType.Body)
                chassis.OnBodyDetached(part);

            var rb = part.gameObject.AddComponent<Rigidbody>();
            rb.mass = part.Mass;
            if (authority)
            {
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.linearVelocity = velocity;
                rb.AddForce(impulse, ForceMode.Impulse);
            }
            else
            {
                rb.isKinematic = true;
            }

            // Обратная операция к ApplyInstallHull. Vehicle.Awake требует готовый Rigidbody
            // и восстанавливает RootPart, Part.Vehicle и звук до события снятия.
            if (mount != null && mount.Owner is ChassisFrame && mount.Slot == SlotType.Body)
            {
                SetSeat(transform.Find("Seat"));
                var hullVehicle = part.gameObject.AddComponent<Vehicle>();
                hullVehicle.SetSeat(part.transform.Find("Seat"));
                if (World.Net != null) World.Net.RegisterVehicle(hullVehicle);
            }

            MarkMassDirty();
            part.OnDetached();
            PartDetached?.Invoke(part);
        }

        /// <summary>Поставить машину на колёса (кнопка R).</summary>
        /// <summary>
        /// Сброс (кнопка R): ставит машину на колёса носом по направлению дороги,
        /// на пару метров назад, на землю (или на воду, если там река).
        /// </summary>
        public void Flip() => ResetOnRoute(false);

        internal void RecoverBot() => ResetOnRoute(true);

        void ResetOnRoute(bool center)
        {
            if (!Authority.IsAuthority) return;

            // Сгенерированный маршрут: ближайшая дорога, назад по ней, носом вдоль дороги.
            var route = RouteMap.Current;
            if (route != null)
            {
                Vector3 start = Body.position;
                bool wet = WaterZone.TryGetDepth(start + Vector3.up * 0.3f, out _);
                bool deep = start.y < fallResetY;
                // С воды/обрыва — от текущей точки по центру дороги. lastSafePosition у берега
                // может быть на склоне: от него «возврат» снова вываливался в воду.
                if (!wet && !deep && !route.OnRoad(start, ShortcutTolerance) && hasSafePosition)
                    start = lastSafePosition;
                float back = center ? Mathf.Max(resetBack, 12f) : resetBack;
                bool toCenter = center || wet || deep;
                if (route.ResetPose(start, back, ResetMargin, out Vector3 rp, out Vector3 rf, toCenter))
                {
                    // Высота дороги известна из маршрута — не лучом (луч зацепит дерево или валун на дороге).
                    PlaceForReset(new Vector3(rp.x, rp.y + resetHeight, rp.z), rf);
                    onRoute = true;
                    onRoad = true;
                    offRouteTime = 0f;
                    offRoadTime = 0f;
                    lastSafePosition = rp;
                    hasSafePosition = true;
                    return;
                }
            }

            var track = TrackBounds.Instance;
            Vector3 fwd;
            if (track != null) fwd = track.Forward;
            else
            {
                fwd = Vector3.ProjectOnPlane(roadForward, Vector3.up);
                fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward;
            }

            // Вылетела с трассы — возвращаем внутрь ограждений; упала ниже края — от последнего места на трассе.
            Vector3 from = Body.position;
            if ((from.y < fallResetY || WaterZone.TryGetDepth(from + Vector3.up * 0.3f, out _)) && hasSafePosition)
                from = lastSafePosition;
            Vector3 target = from - fwd * resetBack;
            if (track != null) target = track.Clamp(target, ResetMargin);

            float surface = FindResetSurface(target, out bool found);
            if (!found && hasSafePosition)
            {
                target = lastSafePosition;
                if (track != null) target = track.Clamp(target, ResetMargin);
                surface = FindResetSurface(target, out found);
            }
            if (!found) surface = Mathf.Max(target.y, 0f);
            target.y = surface + resetHeight;
            PlaceForReset(target, fwd);
        }

        void QueueTrainRecovery()
        {
            if (!HasDriver || TrainRecoveryPending || RaceTimer.HoldVehicles) return;
            var driver = World.DriverOf(this);
            if (driver == null) return;

            trainRecoveryDriver = driver.ClientId;
            trainImpactPosition = Body.position;
            trainRecoveryAt = Time.fixedTimeAsDouble + TrainRecoveryDelay;
        }

        void RecoverFromTrain()
        {
            trainRecoveryAt = 0d;
            var route = RouteMap.Current;
            if (route != null && route.ResetPose(trainImpactPosition, TrainRecoveryBack, ResetMargin,
                                                  out var position, out var forward))
            {
                PlaceForReset(position + Vector3.up * resetHeight, forward);
                onRoute = onRoad = true;
                offRouteTime = offRoadTime = 0f;
                lastSafePosition = position;
                hasSafePosition = true;
            }
            else Flip();

            World.Net?.BroadcastTrainRecovery(this);
            World.ServerRestoreDriver(trainRecoveryDriver, this);
        }

        /// <summary>Поставить машину в точку (стартовая решётка): на землю под ней, носом по forward.</summary>
        public void PlaceAt(Vector3 point, Vector3 forward)
        {
            if (!Authority.IsAuthority) return;
            float surface = FindResetSurface(point, out bool found);
            if (!found) surface = point.y;
            PlaceForReset(new Vector3(point.x, surface + resetHeight, point.z), forward);
            onRoute = true;
            offRouteTime = 0f;
        }

        void PlaceForReset(Vector3 position, Vector3 forward)
        {
            Body.position = position;
            Body.rotation = Quaternion.LookRotation(forward, Vector3.up);
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
            airTime = 0f;
        }

        static readonly RaycastHit[] resetHits = new RaycastHit[32];

        /// <summary>
        /// Верхняя опора под точкой: земля, мост, трамплин. Свою машину, игроков и свободный хлам пропускаем.
        /// Если там река — поверхность воды.
        /// </summary>
        float FindResetSurface(Vector3 point, out bool found)
        {
            Vector3 from = new Vector3(point.x, point.y + 30f, point.z);
            int n = Physics.RaycastNonAlloc(from, Vector3.down, resetHits, 80f, ~0, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue, y = point.y;
            found = false;
            for (int i = 0; i < n; i++)
            {
                var h = resetHits[i];
                if (h.rigidbody == Body) continue;
                if (h.rigidbody != null && !h.rigidbody.isKinematic) continue;   // свободные детали и чужие машины
                if (h.collider is CharacterController) continue;   // игрок (у чужих аватаров коллайдера нет)
                if (h.point.y > point.y + 3f) continue;   // крыша тоннеля над дорогой — не опора (трамплины ниже)
                if (h.distance < bestDist) { bestDist = h.distance; y = h.point.y; found = true; }
            }
            if (found && WaterZone.TryGetDepth(new Vector3(point.x, y + 0.05f, point.z), out float depth))
                y += depth;   // под водой — встаём на поверхность
            return y;
        }

        // ---------------- Физика ----------------

        MakeevArcadePhysics arcadePhysics;

        void FixedUpdate()
        {
            if (!Authority.IsAuthority) return;
            if (RootPart.IsHidden || RootPart.IsCarried) return;   // спрятан в куче или его несут в руках
            float dt = Time.fixedDeltaTime;

            if (pendingBreaks.Count > 0)
            {
                foreach (var (part, impulse) in pendingBreaks)
                    if (part != null && part.Vehicle == this) Detach(part, impulse);
                pendingBreaks.Clear();
            }

            if (massDirty) RecalculateMass();

            // Водителя выбросило ударом (решено в OnCollisionEnter; выходить из машины посреди коллбэка физики нельзя).
            if (pendingEject)
            {
                pendingEject = false;
                if (HasDriver) World.ServerEjectDriver(this, ejectFling);
            }

            if (TrainRecoveryPending && Time.fixedTimeAsDouble >= trainRecoveryAt)
                RecoverFromTrain();

            // Стоит без водителя, и физика его уже усыпила (пустой корпус на свалке) — ни сил, ни проверок
            // не нужно. От удара или прикрученной детали тело проснётся само, и шаг пойдёт как обычно.
            if (!HasDriver && Body.IsSleeping()) return;

            if (!TrainRecoveryPending) UpdateRouteRecovery(dt);

            // Отсчёт перед стартом: стоим на решётке, газ не работает.
            bool hold = RaceTimer.HoldVehicles;

            // Колёса отчитались в прошлом шаге — по ним делим мощность мотора.
            bool wasGrounded = groundedWheels > 0;
            // Пока в воздухе (по прошлому шагу): кэшируем скорость снижения ДО контакта —
            // в момент GroundedChanged колёса уже могли частично погасить Body.linearVelocity.
            if (!wasGrounded && !InWater && !hold)
            {
                if (!_landingCapture)
                {
                    _landingCapture = true;
                    _fallVelY = 0f;
                    _sideSum = 0f;
                    _sideCount = 0;
                    LastLandingSide = 0f;
                    _airStartTime = Time.fixedTime;
                }
                float vy = Body.linearVelocity.y;
                if (vy < _fallVelY) _fallVelY = vy;
            }
            groundedWheels = groundedThisStep;
            if (wasGrounded != IsGrounded)
            {
                if (!IsGrounded)
                {
                    // Сорвался в воздух: заново кэш скорости и бокового контакта.
                    _landingCapture = true;
                    _fallVelY = 0f;
                    _sideSum = 0f;
                    _sideCount = 0;
                    LastLandingSide = 0f;
                    _airStartTime = Time.fixedTime;
                    _sideCollectUntil = 0f;
                }
                else if (_landingCapture)
                {
                    // Посадка: одно событие на прыжок; бок накапливаем ещё короткое окно (ReportGrounded).
                    LastLandingAirTime = Time.fixedTime - _airStartTime;
                    LastLandingFallSpeed = Mathf.Max(0f, -_fallVelY);
                    LastLandingSide = _sideCount > 0 ? Mathf.Clamp(_sideSum / _sideCount, -1f, 1f) : 0f;
                    _sideCollectUntil = Time.fixedTime + 0.1f;
                    _landingCapture = false;
                }
                else
                {
                    LastLandingAirTime = 0f;
                    LastLandingFallSpeed = 0f;
                    LastLandingSide = 0f;
                }
                GroundedChanged?.Invoke(this, IsGrounded);
            }
            groundedThisStep = 0;
            paddlingWheels = paddlingThisStep;
            paddlingThisStep = 0;
            int pushing = groundedWheels + paddlingWheels;
            float throttle = hold ? 0f : Input.Throttle;
            if (nitroThrust > 0f || nitroBonus > 0f) TickNitro(dt, hold);
            PublishNitroGauge();
            if (hold)
            {
                Body.linearVelocity = new Vector3(0f, Mathf.Min(Body.linearVelocity.y, 0f), 0f);
                Body.angularVelocity = Vector3.zero;
            }
            if (TotalPower > 0f && pushing > 0)
            {
                // Тяга = мощность / скорость. На старте упирается в сцепление колёс (они сами обрежут).
                float speed = Mathf.Abs(Vector3.Dot(Body.linearVelocity, transform.forward));
                WheelDriveForce = throttle * TotalPower / Mathf.Max(speed, VehicleStats.MinSpeedForPower) / pushing;
            }
            else WheelDriveForce = 0f;

            // Место решает: поведение детали задаёт слот, в котором она стоит.
            // Списки по ролям собраны заранее (RecalculateMass — при каждой прикрутке/откручивании):
            // не перебираем весь хлам и не зовём пустые методы у деталей, которым нечего делать.
            MakeevArcadePhysics physics = wheelParts.Count > 0 ? arcadePhysics ??= new MakeevArcadePhysics() : null;
#if UNITY_EDITOR
            if (GameSession.IsDevRoom && !MakeevArcadePhysics.Enabled) physics = null;
#endif
            physics?.BeginStep();
            for (int i = 0; i < wheelParts.Count; i++) wheelParts[i].TickAsWheel(dt, physics);
            physics?.EndStep(Body, transform.up);
            for (int i = 0; i < steeringParts.Count; i++) steeringParts[i].TickAsSteering(dt);
            for (int i = 0; i < bodyTickers.Count; i++) bodyTickers[i].Tick(dt);

            // Сопротивление воздуха: растёт с квадратом скорости — отсюда естественная максималка.
            Vector3 v = Body.linearVelocity;
            Body.AddForce(-v * v.magnitude * DragCoefficient);

            // Управление в прыжке: газ — нос вверх/вниз, руль — разворот.
            // В воде это не прыжок: газ не должен задирать нос. Там только поворот рулём.
            ApplyWater();
            bool touchingGround = groundedThisStep > 0;
            bool airborne = !touchingGround && !InWater && !hold;
            airTime = airborne ? airTime + dt : 0f;
            bool trick = HasDriver && Input.Handbrake && (Mathf.Abs(throttle) > 0.1f || Mathf.Abs(Input.Steer) > 0.1f);
            physics?.StabilizeAir(Body, airborne, airTime, airControlDelay, airUprightStrength,
                airRotationDamping, landingLookAhead, trick ? trickStabilization : 1f, dt);
            if (airTime > airControlDelay && SteerQuality > 0f && (physics == null || trick))
                Body.AddRelativeTorque(new Vector3(throttle * airControl * 0.7f, Input.Steer * airControl, 0f) * SteerQuality, ForceMode.Acceleration);
            else if (!touchingGround && InWater && SteerQuality > 0f)
                Body.AddTorque(Vector3.up * Input.Steer * waterTurn * SteerQuality, ForceMode.Acceleration);
        }

        void UpdateRouteRecovery(float dt)
        {
            // Упала за край — сама на трассу. Пока стоит колёсами на трассе — запоминаем место.
            var route = RouteMap.Current;
            if (Body.position.y < fallResetY) Flip();
            else if (route != null && GameSession.EnforceRaceRoadLimits)
            {
                // Гонка: проверяем раз в 0.2 с (поиск по маршруту не бесплатный).
                routeCheckTimer -= dt;
                if (routeCheckTimer <= 0f)
                {
                    routeCheckTimer = 0.2f;
                    onRoute = !route.IsOff(Body.position);
                    onRoad = route.OnRoad(Body.position, ShortcutTolerance);
                }
                // Место, откуда вернуть: последнее, где стоял колёсами на самой дороге.
                if (onRoad && groundedWheels > 0) { lastSafePosition = Body.position; hasSafePosition = true; }
                if (onRoad) offRoadTime = 0f;
                else if (HasDriver)
                {
                    // Срезать не выйдет: больше ShortcutDelay секунд не по дороге — обратно туда, где съехал.
                    offRoadTime += dt;
                    if (offRoadTime > ShortcutDelay) { offRoadTime = 0f; Flip(); }
                }
                if (onRoute) offRouteTime = 0f;
                else if (HasDriver)
                {
                    // Уехал далеко или упал с горной дороги — обратно на трассу.
                    offRouteTime += dt;
                    if (offRouteTime > offRouteDelay) Flip();
                }
            }
            else if (groundedWheels > 0 && (TrackBounds.Instance == null || TrackBounds.Instance.Contains(Body.position, 1f)))
            {
                lastSafePosition = Body.position;
                hasSafePosition = true;
            }
        }

        void Update()
        {
            // Тап Shift: копим буфер в Update, TickNitro в FixedUpdate его видит — короткое нажатие не теряется.
            if (Authority.IsAuthority)
            {
                if (HasDriver && Input.Special) nitroPressBuffer = NitroPressBufferSeconds;
                else if (nitroPressBuffer > 0f) nitroPressBuffer = Mathf.Max(0f, nitroPressBuffer - Time.deltaTime);
            }
            if (Authority.IsAuthority || Time.deltaTime <= 0f) { lastPosition = transform.position; return; }
            clientVelocity = Vector3.Lerp(clientVelocity, (transform.position - lastPosition) / Time.deltaTime, 0.2f);
            lastPosition = transform.position;
        }

        // Детали по ролям: колёса, рули и самостоятельные (вентилятор, зонт). Мотору тика не нужно —
        // его мощность уже в TotalPower.
        readonly List<Part> wheelParts = new List<Part>();
        readonly List<Part> steeringParts = new List<Part>();
        readonly List<IBodyTicker> bodyTickers = new List<IBodyTicker>();

        void RecalculateMass()
        {
            float total = 0f, power = 0f, drag = 0f, steer = 0f, protection = 0f;
            armorLeft = armorRight = false;
            Vector3 com = Vector3.zero;
            wheelParts.Clear();
            steeringParts.Clear();
            bodyTickers.Clear();
            activeThruster = null;
            nitroThrust = 0f;
            nitroSpeed = 0f;
            foreach (var p in parts)
            {
                switch (p.Slot)
                {
                    case SlotType.Wheel: wheelParts.Add(p); break;
                    case SlotType.Steering: steeringParts.Add(p); break;
                    case SlotType.Engine: break;
                    default:
                        if (p is IBodyTicker ticker) bodyTickers.Add(ticker);
                        if (p is ThrusterPart thruster && thruster.Thrust > nitroThrust)
                        {
                            activeThruster = thruster;
                            nitroThrust = thruster.Thrust;
                        }
                        break;
                }
                // Масса и воздух — у всех, в любом слоте.
                total += p.Mass;
                com += transform.InverseTransformPoint(p.transform.position) * p.Mass;
                drag += p.AirDrag;
                if (p.GivesPowerIn(p.Slot)) power = Mathf.Max(power, p.AsEnginePower);
                if (p.Slot == SlotType.Steering) steer += p.AsSteering;
                float prot = ArmorPart.ProtectionOf(p, p.Slot);
                if (prot > 0f)
                {
                    protection += prot;
                    float x = transform.InverseTransformPoint(p.MountedOn.transform.position).x;
                    if (x < -0.1f) armorLeft = true; else if (x > 0.1f) armorRight = true;
                }
            }
            TotalPower = power;
            SteerQuality = Mathf.Clamp01(steer);
            Protection = Mathf.Clamp(protection, 0f, ArmorPart.MaxProtection);
            DragCoefficient = drag;
            Body.mass = Mathf.Max(1f, total);
            // Центр масс — по весу деталей, а не по объёму коллайдеров (как считает Unity):
            // у лёгкого плоского паллета коллайдер большой, а тяжёлые моторы и колёса — по краям.
            Body.ResetCenterOfMass();
            Body.ResetInertiaTensor();
            Body.centerOfMass = (total > 0f ? com / total : Vector3.zero) + centerOfMassOffset;
            massDirty = false;
        }

        void ApplyWater()
        {
            bool inWater = false;
            foreach (var p in parts)
            {
                var pts = p.FloatPoints;
                if (p.Buoyancy > 0f && pts != null)
                {
                    // Всплывает каждый нижний угол отдельно — получается выравнивающий момент.
                    float share = p.Buoyancy / pts.Length;
                    foreach (var lp in pts)
                    {
                        Vector3 wp = p.transform.TransformPoint(lp);
                        if (!WaterZone.TryGetDepth(wp, out float depth)) continue;
                        inWater = true;
                        Body.AddForceAtPosition(Vector3.up * Mathf.Min(depth, 1f) * share, wp);
                    }
                }
                else if (WaterZone.TryGetDepth(p.transform.position, out _)) inWater = true;
            }
            InWater = inWater;
            if (inWater)
            {
                Body.AddForce(-Body.linearVelocity * waterDrag, ForceMode.Acceleration);
                Body.AddTorque(-Body.angularVelocity * waterAngularDrag, ForceMode.Acceleration);
            }
        }

        void OnCollisionEnter(Collision collision)
        {
            if (!Authority.IsAuthority) return;
            float impulse = collision.impulse.magnitude;
            if (impulse <= 0f) return;
            if (collision.rigidbody != null && collision.rigidbody.GetComponentInParent<RouteRailway>() != null)
                QueueTrainRecovery();

            for (int i = 0; i < collision.contactCount; i++)
            {
                var contact = collision.GetContact(i);
                var part = contact.thisCollider.GetComponentInParent<Part>();
                if (part == null || part == RootPart || part.Vehicle != this) continue;
                // Борта прикрывают остальные детали; сами борта принимают удар на себя.
                float need = part is ArmorPart ? part.BreakImpulse : part.BreakImpulse * ArmorPart.Strength(Protection);
                if (impulse < need) continue;

                // Отрываем не здесь, а в FixedUpdate: менять иерархию посреди коллбэка физики — к беде.
                pendingBreaks.Add((part, contact.normal * impulse * 0.02f + Vector3.up * 2f));
            }

            // Сильный удар — водитель может вылететь. Сила — резкая смена скорости машины (импульс / масса).
            if (HasDriver && !pendingEject && Time.time >= ejectCooldown && !RaceTimer.HoldVehicles)
            {
                float dv = impulse / Mathf.Max(1f, Body.mass);
                float chance = EjectChance(dv) * (1f - Protection * 0.5f);
                if (chance > 0f && UnityEngine.Random.value < chance)
                {
                    pendingEject = true;
                    ejectCooldown = Time.time + 1f;
                    Vector3 n = collision.contactCount > 0 ? collision.GetContact(0).normal : Vector3.up;
                    ejectFling = Body.linearVelocity * 0.8f + n * 2f + Vector3.up * 5f;
                }
            }
        }
    }
}
