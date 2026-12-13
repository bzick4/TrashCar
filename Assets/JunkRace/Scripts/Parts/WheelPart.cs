using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    /// <summary>
    /// Колесо. Сама физика колеса (луч-подвеска) живёт в Part.TickAsWheel и включается слотом «Колесо»,
    /// здесь только хорошие параметры и вид шины.
    /// Тягу даёт мотор машины (Vehicle.WheelDriveForce), колесо лишь ограничивает её своим сцеплением.
    /// Поворачивает, если стоит в поворотном слоте и на машине есть руль (Vehicle.SteerQuality).
    /// В слоте руля работает как руль, но туго (60%). В кузове — просто груз.
    /// </summary>
    public class WheelPart : Part
    {
        [Header("Подвеска")]
        [SerializeField] float radius = 0.4f;
        [Tooltip("Ход подвески, м: насколько шина может опуститься ниже места крепления.")]
        [SerializeField] float suspension = 0.25f;
        [SerializeField] float spring = 4000f;
        [SerializeField] float damper = 350f;

        [Header("Езда")]
        [Tooltip("Сколько тяги колесо может передать на дорогу, Н. Больше — лучше разгон.")]
        [SerializeField] float traction = 700f;
        [Tooltip("Боковое сцепление. Меньше — больше заносит.")]
        [SerializeField] float grip = 500f;
        [SerializeField] bool steerable = true;
        [SerializeField] float maxSteerAngle = 30f;
        [SerializeField] float rollingResistance = 3f;
        [Tooltip("Как гребёт в воде: доля тяги мотора. 0.5 — обычное колесо, больше 1 — спасательный круг.")]
        [SerializeField] float paddle = 0.5f;

        [SerializeField] Transform visual;
        internal Transform VisualRoot => visual;
        [Tooltip("Разворачивать модель с лицевой стороной +X наружу на обоих бортах.")]
        [SerializeField] bool faceOutward;

        /// <summary>Точка колеса стоит на столько снаружи борта (см. AddHullPoints). Тонкие колёса прижимаем к борту.</summary>
        const float MountOutset = 0.25f;
        const float BoardGap = 0.02f;
        /// <summary>Толщина боковины (ArmorPart) с запасом: шина на этой стороне встаёт снаружи неё.</summary>
        const float SideArmorThickness = 0.09f;
        [Tooltip("Полуширина модели шины (ставит сборщик сцены). 0 — мерить по мешам.")]
        [SerializeField] float modelHalfWidth;
        float halfWidth = -1f;
        Transform frameSpindle;
        GameObject spindleFrameVisual;

        public override SlotType NativeSlot => SlotType.Wheel;
        public override float AsSteering => 0.6f;   // колесо вместо руля: крутить можно, но туго

        public override float AsWheelRadius => radius;
        public override float AsWheelSuspension => suspension;
        public override float AsWheelSpring => spring;
        public override float AsWheelDamper => damper;
        public override float AsWheelTraction => traction * VehicleStats.TractionScale;
        public override float AsWheelGrip => grip;
        public override float AsWheelRollingResistance => rollingResistance * VehicleStats.RollingScale;
        public override float AsWheelMaxSteerAngle => steerable ? maxSteerAngle : 0f;
        public override float AsWheelPaddle => paddle;

        protected override void Awake()
        {
            base.Awake();
            if (modelHalfWidth > 0f) halfWidth = modelHalfWidth;
            else if (visual != null) halfWidth = MeasureHalfWidth();   // пока шина стоит прямо
        }

        public override Quaternion MountRotation(AttachPoint point)
        {
            if (!faceOutward || point == null || point.Slot != SlotType.Wheel || point.Owner == null)
                return Quaternion.identity;

            var hull = point.Owner.transform;
            float side = hull.InverseTransformPoint(point.transform.position).x;
            float heading = Vector3.Dot(point.transform.right, hull.right);
            return side * heading < -0.01f ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
        }

        public override void OnDetached()
        {
            base.OnDetached();
            // LateUpdate выключен вместе с деталью: шину — на место, без подвески и поворота.
            if (visual != null) { visual.localPosition = Vector3.zero; visual.localRotation = Quaternion.identity; }
            if (frameSpindle != null) frameSpindle.gameObject.SetActive(false);
            ResetWheelFx();
            WheelTracks.Break(trail);
        }

        protected override void LateUpdate()
        {
            if (visual == null) return;
            float spin = wheelSpin;
            if (faceOutward && Vehicle != null && Slot == SlotType.Wheel && Vector3.Dot(transform.right, Vehicle.transform.right) < 0f)
                spin = -spin;
            visual.localRotation = Quaternion.Euler(0f, wheelSteerAngle, 0f) * Quaternion.Euler(spin, 0f, 0f);

            // Шина опускается до земли: подвеска — это ход колеса, а не воздух под ним.
            // На авторитете луч уже посчитан в TickAsWheel — берём его, а не второй рейкаст.
            if (Vehicle != null && MountedOn != null && Slot == SlotType.Wheel)
            {
                Vector3 down = -Vehicle.transform.up;
                float travelRange = SuspensionTravel;
                float drop = travelRange;
                bool grounded;
                RaycastHit hit;
                if (wheelCastValid)
                {
                    grounded = wheelGrounded;
                    hit = wheelHit;
                }
                else grounded = GroundCast(transform.position, down, radius + travelRange, out hit);
                if (grounded) drop = Mathf.Clamp(hit.distance - radius, 0f, travelRange);
                Vector3 travel = transform.InverseTransformDirection(down) * drop;
                if (MountedOn.Owner is ChassisFrame frame)
                    SeatOnFrame(frame, travel);
                else
                    visual.localPosition = travel + InsetTowardHull();
                KickDust(grounded, hit);
            }
            else { visual.localPosition = Vector3.zero; ResetWheelFx(); WheelTracks.Break(trail); }
        }

        void SeatOnFrame(ChassisFrame frame, Vector3 travel)
        {
            if (halfWidth < 0f) halfWidth = MeasureHalfWidth();
            float side = Mathf.Sign(MountedOn.transform.localPosition.x);
            Vector3 outward = transform.InverseTransformDirection(frame.transform.right * side);
            Quaternion steer = Quaternion.Euler(0f, wheelSteerAngle, 0f);
            Vector3 hubAxis = steer * outward;

            // Точка рамы — торец оси. Ступица садится снаружи, а цапфа следует за ходом подвески.
            const float clearance = 0.035f;
            visual.localPosition = travel + outward * (halfWidth + clearance);
            Vector3 hub = visual.localPosition - hubAxis * Mathf.Max(0f, halfWidth - 0.025f);
            Vector3 start = -outward * 0.035f;
            Vector3 span = hub - start;

            if (frameSpindle == null)
            {
                var spindle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                spindle.name = "Цапфа колеса";
                var collider = spindle.GetComponent<Collider>();
                collider.enabled = false;
                Destroy(collider);
                frameSpindle = spindle.transform;
                frameSpindle.SetParent(transform, false);
            }
            GameObject frameVisual = frame.WheelHardwareVisual;
            if (spindleFrameVisual != frameVisual && frameVisual != null)
            {
                spindleFrameVisual = frameVisual;
                var renderers = frameVisual.GetComponentsInChildren<Renderer>();
                foreach (var renderer in renderers)
                {
                    if (renderer.sharedMaterial == null ||
                        renderer.name.IndexOf("Cast alloy", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                    frameSpindle.GetComponent<Renderer>().sharedMaterial = renderer.sharedMaterial;
                    break;
                }
            }
            frameSpindle.gameObject.SetActive(true);
            frameSpindle.localPosition = (start + hub) * 0.5f;
            frameSpindle.localRotation = Quaternion.FromToRotation(Vector3.up, span);
            frameSpindle.localScale = new Vector3(0.09f, span.magnitude * 0.5f, 0.09f);
        }

        Collider lastGround;
        bool lastGroundIsWater;

        /// <summary>Под колесом вода? Под колесом обычно одна и та же поверхность — запоминаем ответ.</summary>
        bool IsWater(Collider c)
        {
            if (c != lastGround) { lastGround = c; lastGroundIsWater = c.TryGetComponent<WaterZone>(out _); }
            return lastGroundIsWater;
        }

        void ResetWheelFx()
        {
            hasLastPos = hasFxPos = false;
            dustDebt = dustAccel = lastSpeed = wheelDriveSlip = 0f;
        }

        Vector3 lastPos;
        bool hasLastPos;
        float dustDebt, lastSpeed, dustAccel, fxElapsed;
        /// <summary>Пыль и следы — не каждый кадр: раз в 2–3 кадра или по пройденному расстоянию.</summary>
        int dustFrame;
        Vector3 lastFxPos;
        bool hasFxPos;
        readonly WheelTracks.Trail trail = new WheelTracks.Trail();

        /// <summary>Пыль из-под колеса: чем быстрее, тем гуще. Скорость — по сдвигу колеса (работает и у клиентов).</summary>
        void KickDust(bool grounded, RaycastHit hit)
        {
            Vector3 p = transform.position;
            float dt = Time.deltaTime;
            Vector3 vel = hasLastPos && dt > 1e-4f ? (p - lastPos) / dt : Vector3.zero;
            lastPos = p;
            hasLastPos = true;

            // Пыль/брызги/следы — недешёво: считаем раз в 3 кадра либо после 25 см пути.
            // Воду всё-таки проверяем каждый кадр — брызги должны появляться сразу.
            bool due = ++dustFrame % 3 == 0 || !hasFxPos || (p - lastFxPos).sqrMagnitude > 0.25f * 0.25f;

            bool world = GameSession.Mode == GameMode.OpenWorld;
            if (!hasFxPos || dt <= 0f) fxElapsed = 0f;
            fxElapsed += dt;
            if (!due || dt <= 0f) return;

            Vector3 wheelBottom = p - Vector3.up * radius * 0.6f;
            bool wet = WaterZone.TryGetDepth(wheelBottom, out float waterDepth);
            if (wet) WaterFx.WheelSpray(wheelBottom + Vector3.up * waterDepth, vel, radius, dt);

            // Integrate over the entire sampling interval, even at high frame rates.
            if (world && hasFxPos && fxElapsed > 0.0001f)
            {
                vel = (p - lastFxPos) / fxElapsed;
                dt = Mathf.Min(fxElapsed, 0.1f);
            }
            fxElapsed = 0f;
            lastFxPos = p;
            hasFxPos = true;

            float speed = vel.magnitude;
            if (!grounded || (world && wet) || hit.collider == null || IsWater(hit.collider) || speed > 80f ||
                (hit.collider.name.StartsWith("Дорога_", System.StringComparison.Ordinal) &&
                 RouteGenerator.Instance != null &&
                 RouteGenerator.Instance.ActiveRailway?.IsWoodenCrossing(hit.point) == true))
            {
                dustDebt = 0f;
                lastSpeed = speed > 80f ? 0f : speed;
                dustAccel = 0f;
                WheelTracks.Break(trail);
                return;
            }

            var flat = Vector3.ProjectOnPlane(vel, hit.normal);
            speed = flat.magnitude;
            var car = Vehicle.transform;
            var steering = Quaternion.AngleAxis(wheelSteerAngle, car.up);
            var forward = Vector3.ProjectOnPlane(steering * car.forward, hit.normal).normalized;
            float forwardSpeed = Vector3.Dot(flat, forward);
            float slideSpeed = (flat - forward * forwardSpeed).magnitude;
            float acceleration = dt > 1e-4f ? (speed - lastSpeed) / dt : 0f;
            lastSpeed = speed;
            float throttle = Vehicle.HasDriver ? Vehicle.Input.Throttle : 0f;
            bool braking = throttle * forwardSpeed < -0.5f ||
                (Vehicle.HasDriver && Vehicle.Input.Handbrake &&
                 car.InverseTransformPoint(p).z < Vehicle.Body.centerOfMass.z);
            float launch = Mathf.Max(0f, acceleration) * Mathf.Abs(throttle);
            dustAccel = Mathf.Lerp(dustAccel, launch, 1f - Mathf.Exp(-dt * 8f));

            float slide = Mathf.InverseLerp(1.1f, 5.5f, slideSpeed);
            float brake = braking ? Mathf.InverseLerp(1f, 8f, speed) : 0f;
            float action = WheelAction(dustAccel, slide, brake);
            float spinSlip = world && Vehicle.HasDriver && Mathf.Abs(throttle) > 0.05f ? wheelDriveSlip : 0f;
            action = Mathf.Max(action, spinSlip);
            if (speed < 0.55f && spinSlip < 0.1f) { dustDebt = 0f; return; }

            Color surface = WheelDust.SurfaceColor(hit);
            if (world && hit.collider is TerrainCollider && OpenWorldIsland.Active != null)
            {
                var biome = OpenWorldIsland.Active.Layout.Biome(new Vector2(hit.point.x, hit.point.z));
                surface = biome switch
                {
                    RaceBiome.Forest => new Color(0.51f, 0.57f, 0.32f),
                    RaceBiome.Snow => new Color(0.81f, 0.87f, 0.94f),
                    RaceBiome.Desert => new Color(0.84f, 0.63f, 0.38f),
                    _ => surface
                };
            }
            WheelTracks.Touch(trail, hit.point, hit.normal, flat, halfWidth > 0f ? halfWidth : radius * 0.4f, surface, action);
            float size = Mathf.Clamp(radius / 0.4f, 0.6f, 1.6f);
            bool grass = surface.g > surface.r * 1.1f && surface.g > surface.b;
            float cruise = Mathf.Clamp(speed - 3f, 0f, 18f) * 0.22f;
            if (world) cruise = Mathf.InverseLerp(0.55f, 13f, speed) * 8f;
            dustDebt += (cruise + action * (world ? 24f : 19f)) * size * (grass ? 0.35f : 1f) * dt;
            int count = Mathf.Min(6, Mathf.FloorToInt(dustDebt));
            if (count <= 0) return;
            dustDebt -= count;
            if (world) dustDebt = Mathf.Min(1f, dustDebt);
            bool stones = !grass && action > 0.5f && surface.r > surface.g * 1.12f;
            WheelDust.Emit(hit.point, flat, hit.normal, surface, count, stones, action);
        }

        static float WheelAction(float acceleration, float slide, float brake) =>
            Mathf.Max(Mathf.InverseLerp(1.2f, 8f, acceleration) * 0.88f, Mathf.Max(slide, brake * 0.8f));

        /// <summary>
        /// Сдвиг шины к корпусу: точка крепления — на MountOutset от борта, а тонкая шина (люк) туда не дотягивается
        /// и висит в воздухе. Сдвигаем только вид, подвеска считается от точки как раньше.
        /// </summary>
        Vector3 InsetTowardHull()
        {
            if (halfWidth < 0f) halfWidth = MeasureHalfWidth();
            float side = Vehicle.transform.InverseTransformPoint(transform.position).x;
            if (Mathf.Abs(side) < 0.01f) return Vector3.zero;
            // На этой стороне висит боковина — шина встаёт снаружи неё.
            float armor = Vehicle.HasSideArmor(side) ? SideArmorThickness : 0f;
            float toHull = GapToHull(side);
            float inset = (float.IsNaN(toHull) ? MountOutset - halfWidth : toHull) - BoardGap - armor;
            // Без модели корпуса — только к борту; по модели можно и наружу (корпус шире коробок).
            if (float.IsNaN(toHull) ? inset <= 0f : Mathf.Abs(inset) < 0.002f) return Vector3.zero;
            Vector3 inward = -Vehicle.transform.right * Mathf.Sign(side);
            return transform.InverseTransformDirection(inward) * inset;
        }

        AttachPoint gapPoint;
        Vector3 gapPointPos;
        float gapToHull = float.NaN;

        /// <summary>
        /// Зазор от внутренней грани шины до видимой модели корпуса (по вершинам), в полосе высоты и длины колеса.
        /// NaN — модели нет, тогда считаем, что борт на MountOutset от точки. Пересчёт — только когда сменилась точка.
        /// </summary>
        float GapToHull(float side)
        {
            var point = MountedOn;
            if (point == gapPoint && point != null && point.transform.localPosition == gapPointPos) return gapToHull;
            gapPoint = point;
            gapToHull = float.NaN;
            if (point == null) return gapToHull;
            gapPointPos = point.transform.localPosition;
            var pts = HullShape.Points(point.Owner, transform);
            if (pts.Count == 0) return gapToHull;
            // Колесо в своих координатах: ось — X. Коробка шины, к корпусу — по X внутрь.
            Vector3 inward = transform.InverseTransformDirection(-Vehicle.transform.right * Mathf.Sign(side));
            Vector3 axis = Mathf.Abs(inward.x) >= Mathf.Abs(inward.z) ? new Vector3(Mathf.Sign(inward.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(inward.z));
            Vector3 size = new Vector3(radius * 2f, radius * 2f, radius * 2f);
            if (axis.x != 0f) size.x = halfWidth * 2f; else size.z = halfWidth * 2f;
            if (HullShape.Gap(pts, new Bounds(Vector3.zero, size), axis, out float gap, 0.8f) && gap > -0.3f && gap < 0.8f)
                gapToHull = gap;
            return gapToHull;
        }

        /// <summary>Полуширина шины вдоль оси колеса (локальная X детали), по мешам вида.</summary>
        float MeasureHalfWidth()
        {
            float max = 0f;
            Matrix4x4 toLocal = transform.worldToLocalMatrix;
            foreach (var mf in visual.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                if (mf.sharedMesh.name.StartsWith("Fittings · ", System.StringComparison.Ordinal)) continue;
                Matrix4x4 m = toLocal * mf.transform.localToWorldMatrix;
                Bounds b = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    max = Mathf.Max(max, Mathf.Abs(m.MultiplyPoint3x4(c).x));
                }
            }
            return max > 0f ? max : MountOutset;
        }

        public override void DescribeStats(List<string> lines)
        {
            lines.Add($"Тяга до {traction:0} Н");
            lines.Add(grip >= 600f ? "Держит дорогу" : grip <= 350f ? "Скользкое" : "Сцепление среднее");
            if (paddle >= 1f) lines.Add("В воде гребёт отлично");
            if (radius >= 0.55f) lines.Add("Большое: машина стоит высоко");
            if (rollingResistance >= 6f) lines.Add("Мягкое: на дороге тормозит, нужен мотор помощнее");
            base.DescribeStats(lines);
        }
    }
}
