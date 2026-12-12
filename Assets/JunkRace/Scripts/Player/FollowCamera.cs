using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JunkRace
{
    /// <summary>
    /// Камера игрока. По умолчанию от первого лица, V — переключить на вид сзади.
    /// От первого лица: пешком мышь поворачивает самого игрока, деталь в руках висит перед глазами
    /// и следует за взглядом; за рулём камера сидит на сиденье и можно вертеть головой.
    /// </summary>
    public class FollowCamera : MonoBehaviour
    {

        [SerializeField] PlayerController player;

        [Header("Первое лицо")]
        [SerializeField] bool firstPerson = true;
        [Tooltip("Высота глаз над центром игрока, м.")]
        [SerializeField] float eyeHeight = 0.6f;   // игрок 1.7 м: центр капсулы на 0.85, глаза чуть ниже макушки
        [Tooltip("Насколько можно повернуть голову за рулём, градусы.")]
        [SerializeField] float driveLookLimit = 120f;

        [Header("Вид сзади")]
        [SerializeField] float distance = 7f;
        [SerializeField] float drivingDistanceMultiplier = 1.6f;
        [SerializeField] float height = 1.5f;
        [SerializeField] bool drivingLookAhead = true;
        [SerializeField] float drivingHeightBoost = 0.45f;
        [SerializeField] float drivingDistanceBoost = 1.35f;

        [Header("Чувствительность")]
        [SerializeField] float mouseSensitivity = 0.15f;
        [SerializeField] float stickSpeed = 140f;

        [Header("Приземление (камера за машиной)")]
        [Tooltip("Минимальное время в воздухе, с — иначе кочки и швы не дёргают камеру.")]
        [SerializeField] float _MinAirTime = 0.22f;
        [Tooltip("Минимальная скорость снижения до контакта, м/с.")]
        [SerializeField] float _MinFallSpeed = 3.5f;
        [Tooltip("Глубина толчка вниз при ровной посадке, м.")]
        [SerializeField] float _ImpulseDepth = 0.32f;
        [Tooltip("Максимальный наклон в сторону первого контакта, градусов.")]
        [SerializeField] float _SideTilt = 5f;
        [Tooltip("Длительность импульса, с.")]
        [SerializeField] float _ImpulseDuration = 0.34f;

        /// <summary>Идёт ли сейчас импульс посадки (для отладки).</summary>
        public bool LandingImpulseActive => _impulseActive;

        public bool FirstPerson => firstPerson;

        float yaw, pitch = 15f, currentDistance;
        float driveYaw;                 // поворот головы относительно машины
        bool wasDriving;
        float manualViewUntil, nextRouteLook, routeLook, currentRouteLook;
        PlayerCarry carry;
        Vector3 holdDefaultPos;
        Renderer[] bodyRenderers;
        bool bodyHidden;
        UiPainter crossPaint;   // прицел — через UGUI (IMGUI в Linear выбеливал)
        static readonly UiPainter.Style CrossStyle = new UiPainter.Style(22, new Color(1f, 1f, 1f, 0.8f), TextAnchor.MiddleCenter, wrap: false);
        /// <summary>Тёплый прицел, когда под ним деталь, которую можно взять.</summary>
        static readonly UiPainter.Style CrossHotStyle = new UiPainter.Style(24, new Color(1f, 0.78f, 0.35f, 0.95f), TextAnchor.MiddleCenter, wrap: false);

        // Импульс посадки: один на прыжок, плавный спад в PlaceCamera.
        bool _impulseActive;
        float _impulseStart;
        float _impulseAmount;   // 0..1 по скорости снижения
        float _impulseSide;     // −1…+1 относительно машины

        void Start()
        {
            Cursor.lockState = TouchControls.GameLock;
            currentDistance = distance;
            var cam = GetComponent<Camera>();
            if (cam) cam.nearClipPlane = 0.05f;
            if (player)
            {
                yaw = player.transform.eulerAngles.y;
                carry = player.GetComponent<PlayerCarry>();
                if (carry && carry.HoldPoint) holdDefaultPos = carry.HoldPoint.localPosition;
                // Своё тело от первого лица не рисуем, но тень оставляем.
                bodyRenderers = player.GetComponentsInChildren<Renderer>(true);
            }
            if (firstPerson) pitch = 5f;
            ApplyMode();
            Vehicle.GroundedChanged += OnVehicleGrounded;
        }

        /// <summary>
        /// Только машина локального игрока (чужие камеры не трясёт). Данные — с авторитета
        /// (соло/хост); у кооп-клиента FixedUpdate физики не идёт — см. ограничение в отчёте.
        /// </summary>
        void OnVehicleGrounded(Vehicle vehicle, bool grounded)
        {
            if (!grounded || player == null || vehicle == null) return;
            if (vehicle != player.CurrentVehicle) return;
            // Один импульс на прыжок: пока идёт анимация — новые контакты (окно колёс) не перезапускают.
            if (_impulseActive && Time.unscaledTime < _impulseStart + _ImpulseDuration * 0.55f) return;
            if (vehicle.LastLandingAirTime < _MinAirTime) return;
            if (vehicle.LastLandingFallSpeed < _MinFallSpeed) return;

            _impulseActive = true;
            _impulseStart = Time.unscaledTime;
            // 0 при пороге → 1 при ~14 м/с; ровная посадка всё равно получает минимум.
            float t = Mathf.InverseLerp(_MinFallSpeed, 14f, vehicle.LastLandingFallSpeed);
            _impulseAmount = Mathf.Lerp(0.4f, 1f, Mathf.Clamp01(t));
            _impulseSide = vehicle.LastLandingSide;
        }

        /// <summary>
        /// Короткий толчок вниз + наклон в сторону первого контакта. Только вид сзади;
        /// обычный вид и управление не меняются — сдвиг накладывается после PlaceCamera.
        /// </summary>
        void ApplyLandingImpulse()
        {
            if (!_impulseActive) return;
            float age = Time.unscaledTime - _impulseStart;
            if (age >= _ImpulseDuration || age < 0f)
            {
                _impulseActive = false;
                return;
            }
            if (firstPerson) return;   // толчок только в виде сзади, но таймер идёт — иначе флаг «застрянет»
            float u = age / _ImpulseDuration;
            // Быстрый удар, плавный возврат (smoothstep на затухании).
            float env = u < 0.18f ? u / 0.18f : 1f - (u - 0.18f) / 0.82f;
            env = Mathf.Clamp01(env);
            env = env * env * (3f - 2f * env);

            float depth = _ImpulseDepth * _impulseAmount * env;
            // Сторона: +1 право → крен вправо; вокруг forward положительный угол — крен влево, поэтому минус.
            float roll = -_SideTilt * _impulseAmount * _impulseSide * env;
            // Направление относительно машины: вверх камеры ≈ вверх машины при обычном виде.
            transform.position -= transform.up * depth;
            transform.rotation *= Quaternion.AngleAxis(roll, transform.forward);
        }

        UniversalAdditionalCameraData nitroCamera;
        Volume nitroVolume;
        MotionBlur nitroBlur;
        bool restorePostProcessing;
        Material nitroRadial;   // Hidden/JunkRace/NitroRadialBlur — шлейф от центра, как в GTA

        void SetNitroBlur(float bonus)
        {
            // Радиальное размытие (Resources/JR_NitroRadial): сила 0…~0.09 по NitroBonus.
            if (nitroRadial == null) nitroRadial = Resources.Load<Material>("JR_NitroRadial");
            if (nitroRadial != null && nitroRadial.HasProperty("_Strength"))
            {
                // bonus 0.15…0.25 → 0.045…0.075 — мягкий GTA-шный шлейф, не «каша».
                nitroRadial.SetFloat("_Strength", bonus > 0f ? Mathf.Clamp01(bonus * 0.3f) : 0f);
            }

            // Лёгкий URP MotionBlur — доворот камеры на руле; основной эффект — радиальный выше.
            if (bonus <= 0f)
            {
                if (nitroVolume != null && nitroVolume.enabled)
                {
                    nitroVolume.enabled = false;
                    if (restorePostProcessing && nitroCamera != null) nitroCamera.renderPostProcessing = false;
                }
                return;
            }

            if (nitroVolume == null)
            {
                nitroCamera = GetComponent<Camera>().GetUniversalAdditionalCameraData();
                nitroVolume = gameObject.AddComponent<Volume>();
                nitroVolume.isGlobal = true;
                nitroVolume.priority = 120f;
                nitroVolume.enabled = false;
                nitroVolume.sharedProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                nitroBlur = nitroVolume.sharedProfile.Add<MotionBlur>();
                nitroBlur.mode.Override(MotionBlurMode.CameraOnly);
                nitroBlur.quality.Override(TouchControls.TouchMode ? MotionBlurQuality.Low : MotionBlurQuality.Medium);
                nitroBlur.clamp.Override(0.06f);
            }

            if (!nitroVolume.enabled)
            {
                restorePostProcessing = !nitroCamera.renderPostProcessing;
                nitroCamera.renderPostProcessing = true;
                nitroVolume.enabled = true;
            }
            // Основной «скоростной» вид — радиальный шейдер; камерный blur только слегка помогает.
            nitroBlur.intensity.Override(Mathf.Clamp01(bonus * 1.2f));
        }

        internal event System.Action<Vector3, float> ViewChanged;
        Vector3 _LastMapPosition;
        float _LastMapHeading;

        void LateUpdate()
        {
            DrawCrosshair();
            bool finished = RaceTimer.Instance?.IsFinished == true;
            SetNitroBlur(player != null && player.IsDriving && !InGameMenu.Blocked && !finished
                ? player.CurrentVehicle?.NitroBonus ?? 0f : 0f);
            if (player == null || finished) return;
            if (Debug.isDebugBuild && UnityEngine.InputSystem.Keyboard.current != null
                && UnityEngine.InputSystem.Keyboard.current.f7Key.wasPressedThisFrame) DebugProbe();
            // Модель человечка ставится позже камеры — раз в полсекунды пересобираем список своих рендеров.
            rescanTimer -= Time.deltaTime;
            if (rescanTimer <= 0f) { rescanTimer = 0.5f; ApplyMode(true); }
            if (InGameMenu.Blocked) { PlaceCamera(); return; }

            if (player.Controls.ToggleView.WasPressedThisFrame())
            {
                firstPerson = !firstPerson;
                pitch = firstPerson ? 5f : 15f;
                if (!firstPerson && drivingLookAhead && player.CurrentVehicle is Vehicle vehicle)
                {
                    yaw = vehicle.transform.eulerAngles.y;
                    manualViewUntil = 0f;
                }
                ApplyMode();
            }

            // Сенсор: свайп вместо мыши (мышь в браузере телефона приходит эхом от касаний — её не берём).
            // Градусы на пиксель — от высоты экрана, чтобы на любом телефоне свайп на весь экран ≈ пол-оборота.
            Vector2 pointer = TouchControls.TouchMode
                ? TouchControls.LookDelta * (150f / Mathf.Max(200f, Screen.height)) * TouchControls.LookSensitivity
                : player.Controls.LookMouse.ReadValue<Vector2>() * mouseSensitivity;
            Vector2 stick = player.Controls.LookStick.ReadValue<Vector2>();
            Vector2 look = pointer + stick * (stickSpeed * Time.deltaTime);
            float dx = look.x, dy = look.y;

            bool driving = player.InVehicle;
            if (driving != wasDriving)
            {
                if (driving)
                {
                    driveYaw = 0f;
                    if (!firstPerson && drivingLookAhead && player.CurrentVehicle is Vehicle vehicle)
                    {
                        yaw = vehicle.transform.eulerAngles.y;
                        manualViewUntil = 0f;
                    }
                }
                else yaw = player.transform.eulerAngles.y;                   // вышли — смотрим туда же, куда машина
                wasDriving = driving;
            }

            if (firstPerson && driving)
            {
                driveYaw = Mathf.Clamp(driveYaw + dx, -driveLookLimit, driveLookLimit);
                pitch = Mathf.Clamp(pitch - dy, -60f, 70f);
            }
            else
            {
                yaw += dx;
                if (!firstPerson && driving && Mathf.Abs(dx) + Mathf.Abs(dy) > 0.05f)
                    manualViewUntil = Time.time + 1.45f;
                pitch = firstPerson ? Mathf.Clamp(pitch - dy, -80f, 80f) : Mathf.Clamp(pitch - dy, -10f, 70f);
            }

            // Пешком от первого лица игрок поворачивается вместе со взглядом —
            // в том же кадре, чтобы деталь в руках не отставала от камеры.
            if (firstPerson && !driving)
                player.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            PlaceHoldPoint();
            PlaceCamera();
            if (ViewChanged != null)
            {
                var position = player.transform.position;
                float heading = transform.eulerAngles.y;
                if ((position - _LastMapPosition).sqrMagnitude >= 1f ||
                    Mathf.Abs(Mathf.DeltaAngle(_LastMapHeading, heading)) >= 1f)
                {
                    _LastMapPosition = position;
                    _LastMapHeading = heading;
                    ViewChanged(position, heading);
                }
            }
        }

        void PlaceCamera()
        {
            if (firstPerson)
            {
                if (player.InVehicle)
                {
                    Transform seat = player.transform.parent != null ? player.transform.parent : player.transform;
                    Vector3 eye = player.transform.position + seat.up * eyeHeight;
                    transform.SetPositionAndRotation(eye, seat.rotation * Quaternion.Euler(pitch, driveYaw, 0f));
                }
                else
                {
                    Vector3 eye = player.transform.position + Vector3.up * eyeHeight;
                    transform.SetPositionAndRotation(eye, Quaternion.Euler(pitch, yaw, 0f));
                }
                return;
            }

            var vehicle = player.CurrentVehicle;
            bool followRoad = drivingLookAhead && vehicle != null;
            float wanted = player.InVehicle ? distance * drivingDistanceMultiplier : distance;
            if (followRoad) wanted += drivingDistanceBoost;
            Vector3 target = player.transform.position + Vector3.up * (height + (followRoad ? drivingHeightBoost : 0f));
            if (followRoad) UpdateDrivingLook(vehicle);
            Quaternion rot = Quaternion.Euler(pitch + (followRoad ? 2.5f : 0f), yaw, 0f);
            // Камера не проходит сквозь стены (ущелье, тоннель, скалы): если между игроком и камерой
            // препятствие — сразу встаём перед ним, а когда путь свободен — плавно отъезжаем обратно.
            float allowed = Obstacle(target, -(rot * Vector3.forward), wanted);
            currentDistance = allowed < currentDistance ? allowed : Mathf.Lerp(currentDistance, allowed, Time.deltaTime * 3f);
            var aim = followRoad ? Quaternion.AngleAxis(currentRouteLook, Vector3.up) * rot : rot;
            transform.SetPositionAndRotation(target - rot * Vector3.forward * currentDistance, aim);
            ApplyLandingImpulse();
        }

        void UpdateDrivingLook(Vehicle vehicle)
        {
            float factor = 1f - Mathf.Exp(-4.2f * Time.deltaTime);
            if (Time.time < manualViewUntil || InGameMenu.Blocked)
            {
                currentRouteLook = Mathf.Lerp(currentRouteLook, 0f, factor);
                return;
            }

            var forward = Vector3.ProjectOnPlane(vehicle.transform.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.16f) return;
            forward.Normalize();
            float heading = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            yaw = Mathf.LerpAngle(yaw, heading, factor);
            if (Time.time >= nextRouteLook)
            {
                nextRouteLook = Time.time + 0.11f;
                routeLook = DrivingRouteLook(vehicle, forward);
            }
            currentRouteLook = Mathf.Lerp(currentRouteLook, routeLook, factor);
        }

        static float DrivingRouteLook(Vehicle vehicle, Vector3 forward)
        {
            var map = RouteMap.Current;
            float speed = vehicle.ForwardSpeed;
            if (speed < 3f || map == null || !map.Nearest(vehicle.transform.position, true, out var hit) ||
                !hit.Path.BuildMesh || hit.Distance > hit.Sample.HalfWidth + 1f ||
                Mathf.Abs(hit.Below) > 3.5f || Vector3.Dot(forward, hit.Sample.Forward) < 0.65f) return 0f;

            float lookDistance = Mathf.Clamp(7f + speed * 0.65f, 9f, 24f);
            var ahead = hit.Path.At(hit.Along + lookDistance);
            if (!ahead.Road) return 0f;
            float curve = Vector3.SignedAngle(hit.Sample.Forward, ahead.Forward, Vector3.up);
            return Mathf.Clamp(curve * 0.31f, -7f, 7f) * Mathf.InverseLerp(3f, 10f, speed);
        }

        /// <summary>
        /// Отладка (F7, только редактор и Development Build): что под игроком и что в центре экрана —
        /// имя, путь в иерархии, коллайдер, материалы и текстуры. Пишет в консоль.
        /// </summary>
        void DebugProbe()
        {
            var sb = new System.Text.StringBuilder("[JunkRace] F7 —");
            void Describe(string label, Ray ray)
            {
                sb.Append("\n").Append(label).Append(": ");
                var hits = Physics.RaycastAll(ray, 200f, ~0, QueryTriggerInteraction.Ignore);
                System.Array.Sort(hits, (x, y) => x.distance.CompareTo(y.distance));
                int shown = 0;
                foreach (var h in hits)
                {
                    if (h.collider.transform.IsChildOf(player.transform)) continue;
                    if (shown++ >= 3) break;
                    var t = h.collider.transform;
                    string path = t.name;
                    for (var q = t.parent; q != null; q = q.parent) path = q.name + "/" + path;
                    sb.Append("\n  • ").Append(path).Append("  [").Append(h.collider.GetType().Name).Append("]  точка ").Append(h.point.ToString("F2"));
                    var r = t.GetComponent<Renderer>();
                    if (r == null) sb.Append("  (без рендера)");
                    else foreach (var m in r.sharedMaterials)
                        sb.Append("\n      материал «").Append(m != null ? m.name : "null").Append("» шейдер ")
                          .Append(m != null && m.shader != null ? m.shader.name : "-").Append(" текстура ")
                          .Append(m != null && m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null ? m.GetTexture("_BaseMap").name : "нет")
                          .Append(" цвет ").Append(m != null && m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor").ToString("F2") : m != null ? m.color.ToString("F2") : "-");
                }
                if (shown == 0) sb.Append("ничего");
            }
            Describe("Под ногами", new Ray(player.transform.position + Vector3.up * 0.5f, Vector3.down));
            Describe("В центре экрана", new Ray(transform.position, transform.forward));
            Debug.Log(sb.ToString());
        }

        const float CameraRadius = 0.3f;
        static readonly RaycastHit[] camHits = new RaycastHit[16];

        /// <summary>
        /// Насколько далеко камере можно отъехать от target в направлении dir (не дальше max): сфера-проба,
        /// своя машина, игроки и свободные детали не считаются.
        /// </summary>
        float Obstacle(Vector3 target, Vector3 dir, float max)
        {
            int n = Physics.SphereCastNonAlloc(target, CameraRadius, dir, camHits, max, ~0, QueryTriggerInteraction.Ignore);
            float best = max;
            var mine = player.InVehicle ? player.CurrentVehicle : null;
            for (int i = 0; i < n; i++)
            {
                var h = camHits[i];
                if (h.distance <= 0f) continue;   // проба началась внутри коллайдера (своя машина и т.п.)
                var c = h.collider;
                if (c is CharacterController) continue;
                var rb = c.attachedRigidbody;
                if (rb != null && !rb.isKinematic) continue;                       // свободные детали, машины на физике
                if (mine != null && c.GetComponentInParent<Vehicle>() == mine) continue;   // своя машина (у клиентов она кинематическая)
                if (c.transform.IsChildOf(player.transform)) continue;            // деталь в руках
                best = Mathf.Min(best, h.distance - 0.15f);
            }
            return Mathf.Max(0.6f, best);
        }

        /// <summary>
        /// От первого лица деталь в руках — перед глазами, чуть ниже, и ходит за взглядом вверх-вниз.
        /// Большие детали держим дальше, чтобы не закрывали весь экран.
        /// </summary>
        void PlaceHoldPoint()
        {
            if (carry == null || carry.HoldPoint == null) return;
            var hp = carry.HoldPoint;
            if (!firstPerson || player.InVehicle)
            {
                // Большое (корпус с деталями) держим подальше, чтобы не проходило сквозь игрока.
                hp.localPosition = carry.Held != null ? PlayerCarry.HoldOffset(carry.HeldRadius) : holdDefaultPos;
                hp.localRotation = Quaternion.identity;
                return;
            }
            // От первого лица — тоже у рук, но пониже центра экрана: прицел и дорога видны.
            float dist = PlayerCarry.HandReach + 0.1f + carry.HeldRadius;
            float holdPitch = Mathf.Clamp(pitch, -30f, 50f);
            hp.localPosition = Vector3.up * eyeHeight + Quaternion.Euler(holdPitch, 0f, 0f) * new Vector3(0f, -0.55f, dist);
            hp.localRotation = Quaternion.identity;   // деталь держим ровно: так проще сравнить с «призраком»
        }

        float rescanTimer;

        /// <summary>
        /// От первого лица своё тело не рисуем (только тень) — кроме рук: их видно на руле и с деталью в руках.
        /// Детали в руках — не тело, их не трогаем.
        /// </summary>
        void ApplyMode(bool rescan = false)
        {
            if (player == null) return;
            bool hide = firstPerson;
            if (!rescan && hide == bodyHidden) return;
            bodyRenderers = player.GetComponentsInChildren<Renderer>(true);
            foreach (var r in bodyRenderers)
            {
                if (!r) continue;
                // Деталь в руках (она под игроком) — не тело. Но если сам игрок сидит в машине, над ним тоже
                // есть Part (кресло, корпус) — это не повод его пропускать, иначе тело так и останется скрытым.
                var part = r.GetComponentInParent<Part>();
                if (part != null && part.transform.IsChildOf(player.transform)) continue;
                bool arm = IsArm(r.transform);
                r.shadowCastingMode = hide && !arm ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
            }
            bodyHidden = hide;
        }

        static bool IsArm(Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.name == "Рука_Л" || t.name == "Рука_П") return true;
            return false;
        }

        void DrawCrosshair()
        {
            crossPaint ??= new UiPainter("Прицел", 12);
            crossPaint.Begin();
            if (firstPerson && !InGameMenu.IsOpen && player != null && RaceTimer.Instance?.IsFinished != true)
            {
                bool hot = carry != null && carry.LookTarget != null;
                crossPaint.Label(new Rect(Screen.width / 2f - 20f, Screen.height / 2f - 20f, 40f, 40f), "+",
                    hot ? CrossHotStyle : CrossStyle);
            }
            crossPaint.End();
        }

        void OnDisable()
        {
            SetNitroBlur(0f);
            _impulseActive = false;
        }

        void OnDestroy()
        {
            Vehicle.GroundedChanged -= OnVehicleGrounded;
            if (nitroVolume != null) Destroy(nitroVolume.sharedProfile);
            crossPaint?.Destroy();
        }
    }
}
