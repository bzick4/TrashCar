using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    sealed partial class OpenWorldRailway : MonoBehaviour
    {
        const float Speed = 24f;
        const float Spacing = 5.2f;
        const float Scale = 2.6f;
        /// <summary>Окно стрелки: м от входа/выхода, в котором поезд ждёт свободный путь.</summary>
        const float SwitchWindow = 38f;
        /// <summary>Запас поезда на ветке до возврата на кольцо.</summary>
        const float BranchClearance = 14f;

        IslandLayout _Layout;
        float LoopLength => _Layout.HasPerimeterRail ? CircuitClockLength : _Layout.RailLength;
        // Branch -1 denotes the main ring. Distance is measured along that route.
        readonly List<(int branch, float distance)> _Crossings = new();
        readonly List<Rigidbody> _Cars = new(12);
        /// <summary>Поезда: 0 — всегда кольцо; 1 — долина; 2 — горный отрог.</summary>
        readonly List<Train> _Trains = new(3);
        Renderer[] _Signals;
        AudioSource[] _Warnings;
        AudioClip _WarningSound, _TrainSound;
        AudioSource _TrainAudio;
        Material _SignalOn;
        Material _SignalOff;
        public float Distance { get; private set; }
        double _NetworkEpoch;
        float _NetworkDistance;
        bool _HasNetworkPose;
        int _LastSignalTick = -1;

        /// <summary>Один состав: вагоны + маршрут (0 кольцо, 1/2 ветки) + фаза вдоль пути.</summary>
        sealed class Train
        {
            public readonly List<Rigidbody> Cars = new(4);
            public int Route;          // 0 = main loop, 1.. = index into RailBranches
            public float Phase;        // сдвиг вдоль кольца/маршрута
            public float MainDist;     // дистанция на основном кольце (для занятости стрелки)
            public int BranchIndex = -1; // -1 = на кольце; >=0 = на ветке
            public float BranchDist;
            public bool Waiting;
            public bool ExitReserved;
        }

        public void SetNetworkAnchor(float distance, double serverTime)
        {
            _NetworkDistance = distance;
            _NetworkEpoch = serverTime;
            if (_HasNetworkPose) return;
            _HasNetworkPose = true;
            // Якорь — только ведущий поезд (Route 0); остальные считаем локально из Distance.
            if (_Layout.HasPerimeterRail)
            {
                Distance = Mathf.Repeat(distance, LoopLength);
                PlaceCircuitTrains(immediate: true);
                return;
            }
            if (_Trains.Count > 0)
            {
                var lead = _Trains[0];
                lead.MainDist = distance;
                for (int i = 0; i < lead.Cars.Count; i++)
                {
                    float along = distance - Spacing * i;
                    lead.Cars[i].transform.SetPositionAndRotation(Pose(along), Rotation(along));
                    lead.Cars[i].gameObject.SetActive(true);
                }
            }
        }

        public void Build(OpenWorldIsland island, OpenWorldSave world)
        {
            _Layout = island.Layout;
            if (_Layout.HasRailTurnouts) BuildTurnoutService();
            Distance = Mathf.Repeat(world.TrainDistance, LoopLength);
            if (_Layout.HasPerimeterRail) { BuildCircuitRailway(island, world); return; }
            BuildCrossingList();
            _Signals = new Renderer[_Crossings.Count * 2];
            _Warnings = new AudioSource[_Crossings.Count];
            var sleeper = island.MaterialFor(new Color(0.39f, 0.28f, 0.20f));
            var steel = island.MaterialFor(new Color(0.61f, 0.65f, 0.65f));
            BuildTrack(island, 0f, 1.15f, 0.075f, sleeper, "Основание железной дороги");
            BuildTrack(island, -0.64f, 0.08f, 0.15f, steel, "Внутренний рельс");
            BuildTrack(island, 0.64f, 0.08f, 0.15f, steel, "Внешний рельс");

            // Ветки v6: рельсы/настил/опоры — одна траектория (MakeStrip по Points).
            var branches = _Layout.RailBranches;
            if (_Layout.RevisedCorridors)
                BuildCurvedDeck(island, EnumerableMainRail(), sleeper);
            for (int b = 0; b < branches.Count; b++)
            {
                if (_Layout.RevisedCorridors) BuildCurvedDeck(island, branches[b].Points, sleeper);
                BuildBranchTrack(island, branches[b], 0f, 1.15f, 0.075f, sleeper, $"Основание ветки {b + 1}");
                BuildBranchTrack(island, branches[b], -0.64f, 0.08f, 0.15f, steel, $"Внутренний рельс ветки {b + 1}");
                BuildBranchTrack(island, branches[b], 0.64f, 0.08f, 0.15f, steel, $"Внешний рельс ветки {b + 1}");
            }

            BuildTunnel(island, sleeper);

            BuildRailSignals(island, steel);

            for (int i = 0; i < 2; i++)
            {
                float angle = (i == 0 ? 0.25f : 1.25f) * Mathf.PI;
                float distance = _Layout.RailDistanceAt(angle);
                Vector3 p = Pose(distance);
                Quaternion rotation = Rotation(distance);
                Vector3 outwards = rotation * Vector3.right;
                var platform = island.MakeBox($"Станция {i + 1}", p + outwards * 3f - Vector3.up * 0.05f,
                    new Vector3(2.4f, 0.24f, 13f), sleeper);
                platform.transform.rotation = rotation;
                OpenWorldIdentity.Assign(platform, OpenWorldIdentity.PlacementId(world, $"rail/station/{i}"));
            }

            var livery = island.MaterialFor(Color.white);
            livery.mainTexture = Resources.Load<Texture2D>("Railway/Textures/colormap");

            // Три поезда, разведённые по маршрутам: кольцо / долина / горный отрог.
            _Trains.Clear();
            int[] routes = { 0, branches.Count > 0 ? 1 : 0, branches.Count > 1 ? 2 : 0 };
            float[] phases = { 0f, LoopLength * 0.33f, LoopLength * 0.66f };
            for (int t = 0; t < 3; t++)
            {
                var train = new Train { Route = routes[t], Phase = phases[t] };
                train.MainDist = Mathf.Repeat(Distance + train.Phase, LoopLength);
                CreateRailCars(world, livery, train, t, t == 0 ? 5 : 3);
                _Trains.Add(train);
            }
        }

        void BuildRailSignals(OpenWorldIsland island, Material steel)
        {
            _SignalOn = island.MaterialFor(new Color(1f, 0.12f, 0.04f));
            _SignalOff = island.MaterialFor(new Color(0.30f, 0.16f, 0.10f));
            _WarningSound = CreateWarning();
            _TrainSound = CreateTrainSound();
            for (int i = 0; i < _Crossings.Count; i++)
            {
                var (branch, distance) = _Crossings[i];
                Vector3 crossing;
                Quaternion rotation;
                if (_Layout.HasPerimeterRail) CircuitPose(branch, distance, out crossing, out rotation);
                else
                {
                    crossing = Pose(distance);
                    rotation = Rotation(distance);
                    if (branch >= 0 && _Layout.RailBranchPose(_Layout.RailBranches[branch], distance, out var point, out var tangent))
                    {
                        crossing = new Vector3(point.x, crossing.y, point.y);
                        rotation = Quaternion.LookRotation(new Vector3(tangent.x, 0f, tangent.y));
                    }
                }
                Vector3 along = rotation * Vector3.right;
                Vector3 side = rotation * Vector3.forward;
                for (int j = 0; j < 2; j++)
                {
                    Vector3 marker = crossing + (along * 5f + side * 4f) * (j == 0 ? 1f : -1f);
                    island.MakeBox("Стойка переезда", marker + Vector3.up * 0.9f, new Vector3(0.14f, 1.8f, 0.14f), steel);
                    _Signals[i * 2 + j] = island.MakeBox("Сигнал переезда", marker + Vector3.up * 1.85f,
                        new Vector3(0.29f, 0.24f, 0.29f), _SignalOff).GetComponent<Renderer>();
                }
                var warning = new GameObject("Звук переезда").AddComponent<AudioSource>();
                warning.transform.SetParent(transform);
                warning.transform.position = crossing;
                warning.playOnAwake = false;
                warning.clip = _WarningSound;
                warning.loop = true;
                warning.spatialBlend = 1f;
                warning.volume = 0.18f * GameAudio.Effects;
                warning.minDistance = 6f;
                warning.maxDistance = 80f;
                _Warnings[i] = warning;
            }

        }

        void CreateRailCars(OpenWorldSave world, Material livery, Train train, int t, int cars)
        {
            for (int i = 0; i < cars; i++)
            {
                var model = Resources.Load<GameObject>(i == 0 ? "Railway/train-locomotive-a" : "Railway/train-carriage-coal");
                if (model == null) break;
                var car = Instantiate(model, transform);
                car.SetActive(false);
                car.name = t == 0 && i == 0 ? "Тепловоз" : $"Поезд{t + 1} вагон {i}";
                float along = train.MainDist - i * Spacing;
                Vector3 position;
                Quaternion rotation;
                if (_Layout.HasPerimeterRail)
                    CircuitPose(train.Route, along, out position, out rotation, forTrain: true);
                else
                {
                    position = Pose(along);
                    rotation = Rotation(along);
                }
                car.transform.SetPositionAndRotation(position, rotation);
                car.transform.localScale = Vector3.one * Scale;
                var box = car.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, 0.37f, 0f);
                box.size = new Vector3(0.75f, 0.75f, 1.75f);
                foreach (var renderer in car.GetComponentsInChildren<Renderer>(true))
                {
                    var materials = renderer.sharedMaterials;
                    for (int m = 0; m < materials.Length; m++) materials[m] = livery;
                    renderer.sharedMaterials = materials;
                }
                var body = car.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.detectCollisions = Authority.IsAuthority;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                OpenWorldIdentity.Assign(car, OpenWorldIdentity.PlacementId(world, $"rail/car/{t}/{i}"));
                train.Cars.Add(body);
                _Cars.Add(body);
                if (t == 0 && i == 0)
                {
                    _TrainAudio = car.AddComponent<AudioSource>();
                    _TrainAudio.clip = _TrainSound;
                    _TrainAudio.loop = true;
                    _TrainAudio.spatialBlend = 1f;
                    _TrainAudio.rolloffMode = AudioRolloffMode.Linear;
                    _TrainAudio.minDistance = 7f;
                    _TrainAudio.maxDistance = 95f;
                    _TrainAudio.dopplerLevel = 0.2f;
                    _TrainAudio.volume = 0.33f * GameAudio.Effects;
                }
                car.SetActive(Authority.IsAuthority);
            }
        }

        void BuildTunnel(OpenWorldIsland island, Material material)
        {
            const float angle = 3.58f;
            float distance = _Layout.RailDistanceAt(angle);
            Vector3 center = Pose(distance);
            Quaternion rotation = Rotation(distance);
            for (int side = -1; side <= 1; side += 2)
            {
                var wall = island.MakeBox("Стенка тоннеля",
                    center + rotation * new Vector3(side * 3.1f, 1.8f, 0f),
                    new Vector3(1.6f, 4f, 21f), material);
                wall.transform.rotation = rotation;
            }
            var roof = island.MakeBox("Перекрытие тоннеля", center + Vector3.up * 4.1f,
                new Vector3(7.8f, 1.0f, 21f), material);
            roof.transform.rotation = rotation;
        }

        Vector2[] EnumerableMainRail()
        {
            var points = new Vector2[IslandLayout.RailSteps + 1];
            for (int i = 0; i < points.Length; i++) points[i] = _Layout.RailPoint(i);
            return points;
        }

        void BuildCurvedDeck(OpenWorldIsland island, IReadOnlyList<Vector2> path, Material material)
        {
            var span = new List<Vector3>();
            float height = IslandLayout.RoadElevation(IslandLayout.RailRadius);
            for (int i = 0; i < path.Count; i++)
            {
                Vector2 point = path[i];
                if ((_Layout.HasRiverNetwork ? _Layout.RiverDistance(point) : Mathf.Abs(point.y - _Layout.RiverZ(point.x))) < 30f)
                {
                    if (span.Count == 0 && i > 0) Append(path[i - 1]);
                    Append(point);
                }
                else if (span.Count > 0)
                {
                    Append(point);
                    island.MakeStrip("Криволинейный настил ж/д моста", span, 1.9f, material);
                    span.Clear();
                }
            }
            if (span.Count > 1) island.MakeStrip("Криволинейный настил ж/д моста", span, 1.9f, material);

            void Append(Vector2 point) => span.Add(new Vector3(point.x, height + 0.02f, point.y));
        }

        void BuildTrack(OpenWorldIsland island, float offset, float width, float level, Material material, string label)
        {
            var points = new List<Vector3>(IslandLayout.RailSteps + 1);
            for (int i = 0; i <= IslandLayout.RailSteps; i++)
            {
                Vector2 point = _Layout.RailPoint(i);
                Vector2 tangent = (_Layout.RailPoint(i + 1) - _Layout.RailPoint(i - 1)).normalized;
                point += new Vector2(tangent.y, -tangent.x) * offset;
                points.Add(new Vector3(point.x, IslandLayout.RoadElevation(IslandLayout.RailRadius) + level, point.y));
            }
            island.MakeStrip(label, points, width, material, collision: false);
        }

        /// <summary>Рельсы/настил ветки: та же высота кольца, та же MakeStrip-траектория.</summary>
        void BuildBranchTrack(OpenWorldIsland island, IslandLayout.RailBranch branch,
            float offset, float width, float level, Material material, string label)
        {
            if (branch.Points == null || branch.Points.Length < 2) return;
            var points = new List<Vector3>(branch.Points.Length);
            for (int i = 0; i < branch.Points.Length; i++)
            {
                Vector2 point = branch.Points[i];
                Vector2 prev = branch.Points[Mathf.Max(0, i - 1)];
                Vector2 next = branch.Points[Mathf.Min(branch.Points.Length - 1, i + 1)];
                Vector2 tangent = (next - prev).normalized;
                if (tangent.sqrMagnitude < 1e-6f) tangent = Vector2.right;
                point += new Vector2(tangent.y, -tangent.x) * offset;
                points.Add(new Vector3(point.x, IslandLayout.RoadElevation(IslandLayout.RailRadius) + level, point.y));
            }
            island.MakeStrip(label, points, width, material, collision: false);
        }

        void FixedUpdate()
        {
            if (_Trains.Count == 0) return;
            if (Authority.IsAuthority)
                Distance = Mathf.Repeat(Distance + Speed * Time.fixedDeltaTime, LoopLength);
            else
            {
                var network = Unity.Netcode.NetworkManager.Singleton;
                if (!_HasNetworkPose || network == null || !network.IsListening) return;
                Distance = Mathf.Repeat(_NetworkDistance + (float)(network.ServerTime.Time - _NetworkEpoch) * Speed, LoopLength);
            }

            // Все поезда — функция одного Distance (детерминированно для хоста и клиентов).
            if (_Layout.HasPerimeterRail) PlaceCircuitTrains(immediate: false);
            else ResolveAndPlaceTrains();

            int signalTick = Mathf.FloorToInt(Distance / (Speed * 0.25f));
            if (signalTick == _LastSignalTick) return;
            _LastSignalTick = signalTick;
            float effectsVolume = GameAudio.Effects;
            if (_TrainAudio != null)
            {
                _TrainAudio.volume = 0.33f * effectsVolume;
                if (!_TrainAudio.isPlaying) _TrainAudio.Play();
            }
            for (int crossing = 0; crossing < _Warnings.Length; crossing++)
            {
                _Warnings[crossing].volume = 0.18f * effectsVolume;
                bool near = _Layout.HasPerimeterRail
                    ? CircuitCrossingOccupied(_Crossings[crossing])
                    : CrossingOccupied(_Crossings[crossing]);
                Material light = near && signalTick % 2 == 0 ? _SignalOn : _SignalOff;
                _Signals[crossing * 2].sharedMaterial = light;
                _Signals[crossing * 2 + 1].sharedMaterial = light;
                if (near && !_Warnings[crossing].isPlaying) _Warnings[crossing].Play();
                else if (!near && _Warnings[crossing].isPlaying) _Warnings[crossing].Stop();
            }
        }

        void BuildCrossingList()
        {
            _Crossings.Clear();
            IReadOnlyList<float> ring = _Layout.Natural
                ? _Layout.RailCrossings
                : new[] { 0f, LoopLength * 0.25f, LoopLength * 0.5f, LoopLength * 0.75f };
            foreach (float distance in ring) _Crossings.Add((-1, distance));
            if (!_Layout.RevisedCorridors) return;

            for (int b = 0; b < _Layout.RailBranches.Count; b++)
            {
                var branch = _Layout.RailBranches[b];
                var distances = new List<float>();
                for (int i = 1; i < branch.Points.Length; i++)
                {
                    Vector2 a = branch.Points[i - 1], delta = branch.Points[i] - a;
                    if (_Layout.RoadDistance(a + delta * 0.5f, out _) > delta.magnitude * 0.5f + 1f) continue;
                    foreach (var road in _Layout.Roads)
                    for (int j = 1; j < road.Length; j++)
                    {
                        var offset = road[j - 1] - a;
                        var roadDirection = road[j] - road[j - 1];
                        if (offset.sqrMagnitude > 30f * 30f) continue;
                        float determinant = Cross(delta, roadDirection);
                        if (Mathf.Abs(determinant) < 0.001f) continue;
                        float railT = Cross(offset, roadDirection) / determinant;
                        float roadT = Cross(offset, delta) / determinant;
                        if (railT < 0f || railT > 1f || roadT < 0f || roadT > 1f) continue;
                        float distance = Mathf.Lerp(branch.CumDist[i - 1], branch.CumDist[i], railT);
                        if (distance < 12f || distance > branch.Length - 12f ||
                            distances.Exists(other => Mathf.Abs(other - distance) < 10f)) continue;
                        distances.Add(distance);
                        _Crossings.Add((b, distance));
                    }
                }
            }

            static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        }

        bool CrossingOccupied((int branch, float distance) crossing)
        {
            foreach (var train in _Trains)
            {
                float tail = (train.Cars.Count - 1) * Spacing + 5f;
                float until;
                if (crossing.branch >= 0)
                {
                    if (train.BranchIndex != crossing.branch) continue;
                    until = crossing.distance - train.BranchDist;
                }
                else
                {
                    float ringDistance = train.MainDist;
                    if (train.BranchIndex >= 0)
                    {
                        var branch = _Layout.RailBranches[train.BranchIndex];
                        if (train.BranchDist <= tail)
                        {
                            float sinceEntry = Mathf.Repeat(branch.EnterDist - crossing.distance, LoopLength);
                            if (sinceEntry + train.BranchDist < tail) return true;
                        }
                        ringDistance = branch.ExitDist + train.BranchDist - branch.Length;
                    }
                    until = DeltaAlong(LoopLength, ringDistance, crossing.distance);
                }
                if (until >= -tail && until <= Speed * 4f) return true;
            }
            return false;
        }

        /// <summary>
        /// Прогресс каждого поезда из общего Distance. Ведущий (Route 0) всегда на кольце;
        /// ветки — по очереди: ждём, если стрелка/ветка занята. Без скачка: переход
        /// main→branch в точке EnterDist с BranchDist=0.
        /// </summary>
        void ResolveAndPlaceTrains()
        {
            var branches = _Layout.RailBranches;
            float dt = Time.fixedDeltaTime;

            // 1) Движение: кольцо — из Distance; ветка — вперёд, только если не ждём.
            for (int t = 0; t < _Trains.Count; t++)
            {
                var train = _Trains[t];
                if (train.BranchIndex >= 0)
                {
                    if (!train.Waiting)
                        train.BranchDist += Speed * dt;
                }
                else if (train.Route <= 0 && !train.Waiting)
                {
                    train.MainDist = Mathf.Repeat(Distance + train.Phase, LoopLength);
                }
                else if (train.Route > 0 && !train.Waiting)
                {
                    // На кольце до стрелки: едем по фазе.
                    train.MainDist = Mathf.Repeat(Distance + train.Phase, LoopLength);
                }
                // Waiting на кольце: MainDist заморожен (стоим перед стрелкой).
            }

            // 2) Стрелки: вход на ветку / возврат на кольцо.
            for (int t = 0; t < _Trains.Count; t++)
            {
                var train = _Trains[t];
                if (train.Route <= 0 || train.Route > branches.Count) continue;
                var branch = branches[train.Route - 1];

                if (train.BranchIndex < 0)
                {
                    if (train.Waiting)
                    {
                        // Стоим замороженными у стрелки; как только свободно — входим.
                        if (BranchFree(train, branch))
                        {
                            train.BranchIndex = train.Route - 1;
                            train.BranchDist = 0f;
                            train.MainDist = branch.EnterDist;
                            train.Waiting = false;
                        }
                    }
                    else
                    {
                        float toEnter = DeltaAlong(LoopLength, train.MainDist, branch.EnterDist);
                        if (toEnter >= 0f && toEnter < SwitchWindow)
                        {
                            if (BranchFree(train, branch))
                            {
                                train.BranchIndex = train.Route - 1;
                                train.BranchDist = 0f;
                                train.MainDist = branch.EnterDist;
                            }
                            else
                            {
                                train.Waiting = true;
                                train.MainDist = Mathf.Repeat(branch.EnterDist - SwitchWindow * 0.4f, LoopLength);
                            }
                        }
                        else
                            train.MainDist = Mathf.Repeat(Distance + train.Phase, LoopLength);
                    }
                }
                else if (_Layout.RevisedCorridors)
                {
                    if (train.BranchDist < branch.Length - BranchClearance) continue;
                    train.ExitReserved |= ExitFree(train, branch);
                    train.Waiting = !train.ExitReserved;
                    if (train.Waiting) continue;
                    train.MainDist = Mathf.Repeat(branch.ExitDist + Mathf.Max(0f, train.BranchDist - branch.Length), LoopLength);
                    if (train.BranchDist < branch.Length + (train.Cars.Count - 1) * Spacing) continue;
                    train.Phase = Mathf.Repeat(train.MainDist - Distance, LoopLength);
                    train.BranchIndex = -1;
                    train.ExitReserved = false;
                }
                else
                {
                    if (train.BranchDist >= branch.Length - BranchClearance)
                    {
                        if (ExitFree(train, branch))
                        {
                            train.MainDist = branch.ExitDist;
                            train.BranchIndex = -1;
                            train.Waiting = false;
                        }
                        else
                            train.Waiting = true;
                    }
                    else
                        train.Waiting = false;
                }
            }

            // 3) Размещение.
            for (int t = 0; t < _Trains.Count; t++)
                PlaceTrain(_Trains[t]);
        }

        /// <summary>Свободна ли ветка: нет другого поезда на ней и нет кольца у входа.</summary>
        bool BranchFree(Train self, IslandLayout.RailBranch branch)
        {
            int want = self.Route - 1;
            for (int i = 0; i < _Trains.Count; i++)
            {
                var other = _Trains[i];
                if (ReferenceEquals(other, self)) continue;
                if (other.BranchIndex == want)
                    return false; // уже на этой ветке
                if (other.BranchIndex < 0)
                {
                    float d = DeltaAlong(LoopLength, other.MainDist, branch.EnterDist);
                    if (Mathf.Abs(d) < SwitchWindow) return false;
                }
            }
            return true;
        }

        bool ExitFree(Train self, IslandLayout.RailBranch branch)
        {
            for (int i = 0; i < _Trains.Count; i++)
            {
                var other = _Trains[i];
                if (ReferenceEquals(other, self)) continue;
                if (other.BranchIndex < 0 || _Layout.RevisedCorridors && other.ExitReserved)
                {
                    float d = DeltaAlong(LoopLength, other.MainDist, branch.ExitDist);
                    if (Mathf.Abs(d) < SwitchWindow) return false;
                }
            }
            return true;
        }

        /// <summary>Расстояние вдоль кольца from → to (кратчайшее, ±loop/2).</summary>
        static float DeltaAlong(float loop, float from, float to)
        {
            float d = Mathf.Repeat(to - from, loop);
            if (d > loop * 0.5f) d -= loop;
            return d;
        }

        void PlaceTrain(Train train)
        {
            if (train.Cars.Count == 0) return;
            var branches = _Layout.RailBranches;

            for (int i = 0; i < train.Cars.Count; i++)
            {
                Vector3 pos;
                Quaternion rot;
                float along = train.BranchIndex >= 0
                    ? train.BranchDist - i * Spacing
                    : train.MainDist - i * Spacing;

                if (train.BranchIndex >= 0 && along >= 0f)
                {
                    var branch = branches[train.BranchIndex];
                    if (_Layout.RevisedCorridors && along > branch.Length)
                    {
                        float exitAlong = branch.ExitDist + along - branch.Length;
                        train.Cars[i].MovePosition(Pose(exitAlong));
                        train.Cars[i].MoveRotation(Rotation(exitAlong));
                        continue;
                    }
                    if (_Layout.RailBranchPose(branch, along, out var bp, out var bt))
                    {
                        float y = IslandLayout.RoadElevation(IslandLayout.RailRadius) + 0.17f;
                        pos = new Vector3(bp.x, y, bp.y);
                        rot = Quaternion.LookRotation(new Vector3(bt.x, 0f, bt.y));
                        train.Cars[i].MovePosition(pos);
                        train.Cars[i].MoveRotation(rot);
                        continue;
                    }
                }

                // Кольцо или хвост ещё на кольце у входа ветки — без скачка.
                float mainAlong = train.BranchIndex >= 0
                    ? Mathf.Repeat(branches[train.BranchIndex].EnterDist + along, LoopLength)
                    : along;
                pos = Pose(mainAlong);
                rot = Rotation(mainAlong);
                train.Cars[i].MovePosition(pos);
                train.Cars[i].MoveRotation(rot);
            }
        }

        Vector3 Pose(float distance)
        {
            Vector2 point = _Layout.RailPosition(distance);
            return new Vector3(point.x, IslandLayout.RoadElevation(IslandLayout.RailRadius) + 0.17f, point.y);
        }

        Quaternion Rotation(float distance)
        {
            Vector2 tangent = _Layout.RailDirection(distance);
            return Quaternion.LookRotation(new Vector3(tangent.x, 0f, tangent.y));
        }

        static AudioClip CreateWarning()
        {
            const int rate = 22050;
            var samples = new float[rate];
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / rate;
                if (t < 0.32f)
                    samples[i] = Mathf.Sin(t * 620f * 2f * Mathf.PI) * Mathf.Sin(t / 0.32f * Mathf.PI) * 0.6f;
            }
            var clip = AudioClip.Create("Сигнал переезда", rate, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        static AudioClip CreateTrainSound()
        {
            const int rate = 22050;
            const int seconds = 4;
            var samples = new float[rate * seconds];
            var noise = new System.Random(472);
            float rumble = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / rate;
                float cycle = 2f * Mathf.PI * t;
                rumble = Mathf.Lerp(rumble, (float)noise.NextDouble() * 2f - 1f, 0.08f);
                float chuff = 0.52f + 0.48f * Mathf.Cos(cycle * 7f);
                float rail = Mathf.Pow(0.5f + 0.5f * Mathf.Cos(cycle * 4f), 16f);
                float seam = Mathf.Clamp01(Mathf.Min(i, samples.Length - 1 - i) / 384f);
                samples[i] = 0.24f * Mathf.Sin(cycle * 47f)
                    + 0.11f * Mathf.Sin(cycle * 94f) * chuff
                    + rumble * seam * (0.23f + 0.21f * rail);
            }
            var clip = AudioClip.Create("Движение состава", samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        void OnDestroy()
        {
            if (_WarningSound != null) Destroy(_WarningSound);
            if (_TrainSound != null) Destroy(_TrainSound);
        }
    }
}
