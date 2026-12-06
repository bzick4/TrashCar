using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    [Serializable]
    public sealed class OpenWorldResult
    {
        public string Event;
        public string Player;
        public float Seconds;
        public float Meters;
    }

    sealed class OpenWorldActivities : MonoBehaviour
    {
        public static readonly string[] Names = { "Спринт", "Кольцо", "Свободный маршрут", "Кросс-кантри" };
        const int LapCount = 2;
        const float JoinRadius = 28f;
        /// <summary>Сколько секунд можно не проезжать ворота, прежде чем считать заезд брошенным.</summary>
        const double StalledSeconds = 120d;
        /// <summary>Через сколько секунд само закрывается всплывающее сообщение (прыжок, статус заезда).</summary>
        const float MessageSeconds = 3f;
        readonly List<OpenWorldGate>[] _Routes = new List<OpenWorldGate>[4];
        readonly Dictionary<ulong, int> _Progress = new();
        readonly Dictionary<ulong, double> _ActivityAt = new();
        readonly Dictionary<Vehicle, Jump> _Jumps = new();
        OpenWorldSave _World;
        UiText _Hud;
        int _Race = -1;
        int _RaceToken;
        double _Start;
        bool _Racing;
        public string Message { get; private set; }
        /// <summary>Когда гаснет всплывающее сообщение, с (unscaled). 0 — показывать не нужно.</summary>
        Coroutine _MessageExpiry;

        readonly struct Jump
        {
            public readonly string Name;
            public readonly Vector3 Start;
            public readonly double AirborneAt;
            /// <summary>Прыжок с трамплина (считается с 0.2 с) или свободный (с 0.6 с).</summary>
            public readonly bool FromLip;

            public Jump(string name, Vector3 start, double airborneAt, bool fromLip = false)
            {
                Name = name;
                Start = start;
                AirborneAt = airborneAt;
                FromLip = fromLip;
            }
        }

        public event Action Changed;

        public void Build(OpenWorldIsland island, OpenWorldSave world)
        {
            _World = world;
            _World.Results ??= new List<OpenWorldResult>();
            var gateMaterial = island.MaterialFor(new Color(0.82f, 0.53f, 0.18f));
            var layout = island.Layout;
            Vector3 Road(float x, float z) => new Vector3(x, IslandLayout.RoadElevation(new Vector2(x, z).magnitude) + 0.1f, z);
            Vector3 Ground(float x, float z) => new Vector3(x, layout.Height(new Vector2(x, z)), z);
            if (layout.Natural)
            {
                for (int i = 0; i < _Routes.Length; i++)
                    BuildRoute(i, layout.NaturalRace(i), gateMaterial, island);
            }
            else
            {
                BuildRoute(0, new[] { Road(0, 0), Road(100, 0), Road(310, 0), Road(480, 0), Road(650, 0) }, gateMaterial, island);
                BuildRoute(1, new[] { Road(380, 0), Road(0, 380), Road(-380, 0), Road(0, -380), Road(380, 0) }, gateMaterial, island);
                BuildRoute(2, new[] { Road(0, -40), Road(0, -650) }, gateMaterial, island);
                BuildRoute(3, new[] { Road(-650, 0), Ground(-720, -80), Ground(-815, -150), Ground(-900, -245), Ground(-980, -260) }, gateMaterial, island);
            }
            BuildJump(island, gateMaterial);
            foreach (var (at, dir, name) in island.Layout.StuntSites())
                BuildStuntRamp(island, gateMaterial, name, at, dir);
            Vehicle.GroundedChanged += GroundedChanged;
            var canvas = Ui.Canvas("События открытого мира", 5, transform);
            var hud = Ui.Node("Результат", canvas);
            hud.anchorMin = hud.anchorMax = new Vector2(0.5f, 0.90f);
            hud.sizeDelta = new Vector2(860f, 85f);
            Ui.Column(hud, 4f, align: TextAnchor.MiddleCenter);
            _Hud = Ui.Label(hud, "", 24, Ui.Cream, true, TextAnchor.MiddleCenter, shadow: true);
        }

        void BuildRoute(int route, Vector3[] points, Material material, OpenWorldIsland island)
        {
            var gates = new List<OpenWorldGate>(points.Length);
            for (int i = 0; i < points.Length; i++)
            {
                Vector3 forward = i + 1 == points.Length ? points[i] - points[i - 1] : points[i + 1] - points[i];
                forward.y = 0f;
                Quaternion rotation = Quaternion.LookRotation(forward);
                var node = new GameObject($"{Names[route]} · {i + 1}");
                node.transform.SetParent(transform, false);
                node.transform.SetPositionAndRotation(points[i] + Vector3.up * 1.8f, rotation);
                var box = node.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = new Vector3(14f, 5f, 5f);
                var gate = node.AddComponent<OpenWorldGate>();
                gate.Initialize(this, route, i);
                gates.Add(gate);

                if (i != 0 && i < points.Length - 1) continue;
                if (i == points.Length - 1 && points[i] == points[0]) continue;
                for (int side = -1; side <= 1; side += 2)
                    island.MakeBox(node.name, points[i] + node.transform.right * (side * 7.3f) + Vector3.up * 1.3f,
                        new Vector3(0.22f, 2.6f, 0.22f), material);
            }
            _Routes[route] = gates;
        }

        void BuildJump(OpenWorldIsland island, Material material)
        {
            Vector2 q = IslandLayout.Quarry;
            var run = new List<Vector3>
            {
                new(q.x, IslandLayout.QuarryFloor + 0.10f, q.y - 20f),
                new(q.x, IslandLayout.QuarryFloor + 0.15f, q.y - 9f),
                new(q.x, IslandLayout.QuarryFloor + 3.5f, q.y + 1f),
            };
            island.MakeStrip("Трамплин карьера", run, 5f, material);
            var lip = new GameObject("Вылет с трамплина");
            lip.transform.SetParent(transform, false);
            lip.transform.position = run[^1] + Vector3.up * 1.35f;
            var trigger = lip.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(10f, 5f, 3f);
            lip.AddComponent<OpenWorldGate>().Initialize(this, -1, 0);
        }

        /// <summary>
        /// Трамплин по шаблону карьера: пологий разгон, трамплин, зона приземления и выезд.
        /// at — точка вылета, dir — направление прыжка (по нему считается дальность).
        /// Высота берётся из рельефа острова, чтобы площадка лежала на местности.
        /// </summary>
        void BuildStuntRamp(OpenWorldIsland island, Material material, string name, Vector2 at, Vector2 dir)
        {
            if (dir.sqrMagnitude < 1e-4f) dir = Vector2.up;
            dir.Normalize();
            float ground = island.Layout.Height(at);
            // Разгон против направления прыжка, трамплин — в точке at.
            var run = new List<Vector3>
            {
                new(at.x - dir.x * 22f, island.Layout.Height(at - dir * 22f) + 0.10f, at.y - dir.y * 22f),
                new(at.x - dir.x * 11f, island.Layout.Height(at - dir * 11f) + 0.15f, at.y - dir.y * 11f),
                new(at.x, ground + 2.6f, at.y),
            };
            Vector3 takeoff = run[^1];
            bool authoredRamp = name == "Пустынный каньон" && island.PlaceJumpRamp(run[1], takeoff, 9f, desert: true);
            if (authoredRamp) run.RemoveAt(run.Count - 1);
            island.MakeStrip($"{name} · разгон", run, 4.5f, material);

            var lip = new GameObject($"{name} · вылет");
            lip.transform.SetParent(transform, false);
            lip.transform.position = takeoff + Vector3.up * 1.2f;
            if (authoredRamp) lip.transform.rotation = Quaternion.LookRotation(new Vector3(dir.x, 0f, dir.y));
            var trigger = lip.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(9f, 5f, 3f);
            lip.AddComponent<OpenWorldGate>().Initialize(this, -1, 0);

            // Зона приземления и выезд — ровная полоса по направлению прыжка.
            var landing = new List<Vector3>
            {
                new(at.x + dir.x * 6f, island.Layout.Height(at + dir * 6f) + 0.12f, at.y + dir.y * 6f),
                new(at.x + dir.x * 18f, island.Layout.Height(at + dir * 18f) + 0.12f, at.y + dir.y * 18f),
                new(at.x + dir.x * 34f, island.Layout.Height(at + dir * 34f) + 0.12f, at.y + dir.y * 34f),
            };
            island.MakeStrip($"{name} · приземление", landing, 4.5f, material);
        }

        public bool RequestRace(int route, IAvatar caller)
        {
            if (!Authority.IsAuthority || route < 0 || route >= _Routes.Length || _Race >= 0 ||
                caller?.Driving == null || !NearStart(caller.Driving, route)) return false;
            _Progress.Clear();
            _ActivityAt.Clear();
            double joinedAt = Time.timeAsDouble;
            foreach (var avatar in World.All())
                if (avatar.Driving != null && NearStart(avatar.Driving, route))
                {
                    _Progress[avatar.ClientId] = 1;
                    _ActivityAt[avatar.ClientId] = joinedAt;
                }
            _Race = route;
            StartCoroutine(RaceClock(++_RaceToken));
            return true;
        }

        bool NearStart(Vehicle vehicle, int route) =>
            (vehicle.Body.position - _Routes[route][0].transform.position).sqrMagnitude <= JoinRadius * JoinRadius;

        IEnumerator RaceClock(int token)
        {
            for (int i = 3; i > 0; i--)
            {
                SetMessage($"{Names[_Race]} · старт через {i}");
                yield return new WaitForSecondsRealtime(1f);
            }
            _Start = Time.timeAsDouble;
            _Racing = true;
            SetMessage($"{Names[_Race]} · старт!");
            var wait = new WaitForSecondsRealtime(5f);
            while (_Racing && token == _RaceToken)
            {
                yield return wait;
                if (!_Racing || token != _RaceToken) break;
                if (Time.timeAsDouble - _Start >= 600d)
                {
                    EndRace("Время заезда истекло");
                    break;
                }
                List<ulong> dropped = null;
                foreach (var entry in _Progress)
                {
                    if (World.Get(entry.Key) == null) { (dropped ??= new List<ulong>()).Add(entry.Key); continue; }
                    // Игрок бросил заезд (уехал с маршрута, застрял) — снимаем, иначе заезд зависнет до таймаута.
                    if (_ActivityAt.TryGetValue(entry.Key, out double at) && Time.timeAsDouble - at > StalledSeconds)
                        (dropped ??= new List<ulong>()).Add(entry.Key);
                }
                if (dropped != null)
                    foreach (ulong id in dropped) { _Progress.Remove(id); _ActivityAt.Remove(id); }
                if (_Progress.Count == 0) EndRace("Заезд завершён");
            }
        }

        public void Enter(int route, int gate, Vehicle vehicle)
        {
            if (!Authority.IsAuthority || vehicle == null || !vehicle.HasDriver) return;
            var driver = World.DriverOf(vehicle);
            if (driver == null) return;
            if (route < 0)
            {
                if (_Jumps.ContainsKey(vehicle)) return;
                string player = driver.DisplayName;
                _Jumps[vehicle] = new Jump(player, vehicle.Body.position, vehicle.IsGrounded ? -1d : Time.timeAsDouble);
                return;
            }
            if (!_Racing || _Race != route || !_Progress.TryGetValue(driver.ClientId, out int expected)) return;
            int gatesPerLap = _Routes[route].Count - 1;
            if ((expected - 1) % gatesPerLap + 1 != gate) return;
            int total = gatesPerLap * (route == 1 ? LapCount : 1);
            if (expected < total)
            {
                _Progress[driver.ClientId] = expected + 1;
                _ActivityAt[driver.ClientId] = Time.timeAsDouble;
                SetMessage($"{driver.DisplayName} · {Names[route]} · {expected}/{total}");
                return;
            }
            float seconds = (float)(Time.timeAsDouble - _Start);
            Record(new OpenWorldResult { Event = Names[route], Player = driver.DisplayName, Seconds = seconds });
            _Progress.Remove(driver.ClientId);
            string result = $"{driver.DisplayName} · {Names[route]} · {seconds:F1} с";
            if (_Progress.Count == 0) EndRace(result);
            else SetMessage(result);
        }

        void EndRace(string message)
        {
            _Racing = false;
            _Race = -1;
            _Progress.Clear();
            _ActivityAt.Clear();
            SetMessage(message);
        }

        void GroundedChanged(Vehicle vehicle, bool grounded)
        {
            if (!Authority.IsAuthority || vehicle == null) return;

            if (!grounded)
            {
                // Взлёт: начало прыжка. С трамплина запись уже есть (просто обновляем старт),
                // свободный прыжок — заводим сами, чтобы считался и без ивента.
                if (_Jumps.TryGetValue(vehicle, out var ongoing))
                    _Jumps[vehicle] = new Jump(ongoing.Name, vehicle.Body.position, Time.timeAsDouble, ongoing.FromLip);
                else
                {
                    var driver = World.DriverOf(vehicle);
                    if (driver == null) return;
                    _Jumps[vehicle] = new Jump(driver.DisplayName, vehicle.Body.position, Time.timeAsDouble);
                }
                return;
            }

            if (!_Jumps.TryGetValue(vehicle, out var jump)) return;
            _Jumps.Remove(vehicle);
            if (jump.AirborneAt < 0d) return;
            float seconds = (float)(Time.timeAsDouble - jump.AirborneAt);
            // Свободные прыжки: короткие подбросы на кочках не считаем.
            if (jump.FromLip ? seconds < 0.2f : seconds < 0.6f) return;
            Vector3 delta = vehicle.Body.position - jump.Start;
            float meters = new Vector2(delta.x, delta.z).magnitude;
            if (!jump.FromLip && meters < 2f) return;
            Record(new OpenWorldResult { Event = jump.FromLip ? "Карьер" : "Прыжок", Player = jump.Name, Meters = meters, Seconds = seconds });
            SetMessage($"{jump.Name} · прыжок {meters:F1} м · {seconds:F1} с");
        }

        void Record(OpenWorldResult result)
        {
            _World.Results.Add(result);
            if (_World.Results.Count > 64) _World.Results.RemoveAt(0);
        }

        public void ApplyMessage(string message)
        {
            Message = message;
            if (_Hud != null) _Hud.text = message;
            // Всплывающее сообщение гаснет через 3 с (результат прыжка, отсчёт и т.п.).
            // Unscaled: не зависят от паузы (timeScale = 0) и надёжнее Invoke.
            if (_MessageExpiry != null) StopCoroutine(_MessageExpiry);
            _MessageExpiry = string.IsNullOrEmpty(message) ? null : StartCoroutine(ExpireMessage());
        }

        IEnumerator ExpireMessage()
        {
            yield return new WaitForSecondsRealtime(MessageSeconds);
            _MessageExpiry = null;
            if (Message == null && (_Hud == null || string.IsNullOrEmpty(_Hud.text))) yield break;
            Message = null;
            if (_Hud != null) _Hud.text = "";
            // Кооп: убрать сообщение и у клиентов.
            Changed?.Invoke();
        }

        void SetMessage(string message)
        {
            ApplyMessage(message);
            Changed?.Invoke();
        }

        void OnDestroy() => Vehicle.GroundedChanged -= GroundedChanged;
    }
}
