using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    sealed partial class OpenWorldRailway
    {
        void BuildCircuitRailway(OpenWorldIsland island, OpenWorldSave world)
        {
            var ballast = island.MaterialFor(new Color(0.39f, 0.28f, 0.20f));
            var steel = island.MaterialFor(new Color(0.61f, 0.65f, 0.65f));
            var bridge = island.MaterialFor(new Color(0.40f, 0.39f, 0.36f));
            var livery = island.MaterialFor(Color.white);
            livery.mainTexture = Resources.Load<Texture2D>("Railway/Textures/colormap");
            _Trains.Clear();
            PlanSwitches();
            _Crossings.Clear();

            for (int route = 0; route < _Layout.RailCircuits.Count; route++)
            {
                var circuit = _Layout.RailCircuits[route];
                BuildCircuitStrips(island, circuit, route, ballast, steel, bridge);
                // Короткие съезды между кольцами не являются самостоятельными линиями.
                if (!circuit.Closed && (circuit.StartRingTrack != 1 || circuit.EndRingTrack != 1)) continue;
                int copies = circuit.Closed ? 2 : 1;
                for (int i = 0; i < copies; i++)
                {
                    var train = new Train
                    {
                        HomeRoute = route, PairSide = circuit.Closed ? i : route % 2,
                        Route = route, Phase = ServicePhase(route, i)
                    };
                    train.MainDist = ServiceDistance(train);
                    CreateRailCars(world, livery, train, _Trains.Count, route < 2 ? 5 : 3);
                    _Trains.Add(train);
                }
            }

            if (_Layout.PairedSwitches)
            {
                PlanCrossovers();
                foreach (var train in _Trains)
                {
                    train.MainDist = ServiceDistance(train);
                    for (int i = 0; i < train.Cars.Count; i++)
                    {
                        TrainPose(train, i, out var pos, out var rot);
                        train.Cars[i].position = pos;
                        train.Cars[i].rotation = rot;
                    }
                }
            }

            foreach (var (route, distance, _) in _Layout.CircuitRoadCrossings) _Crossings.Add((route, distance));
            _Signals = new Renderer[_Crossings.Count * 2];
            _Warnings = new AudioSource[_Crossings.Count];
            BuildRailSignals(island, steel);
        }

        void BuildCircuitStrips(OpenWorldIsland island, IslandLayout.RailCircuit circuit, int route,
            Material ballast, Material steel, Material bridge)
        {
            var track = circuit.Points;
            int last = track.Length - 1;
            var bed = new List<Vector3>(track.Length);
            var left = new List<Vector3>(track.Length);
            var right = new List<Vector3>(track.Length);
            var deck = new List<Vector3>();
            int tunnelStart = -1;
            const float pierSpacing = 19f;
            float sincePier = pierSpacing;
            for (int i = 0; i <= last; i++)
            {
                var p = track[i];
                int current = circuit.Closed ? i % last : i;
                int before = circuit.Closed ? (current + last - 1) % last : Mathf.Max(0, current - 1);
                int after = circuit.Closed ? (current + 1) % last : Mathf.Min(last, current + 1);
                var tangent = track[after] - track[before];
                tangent.y = 0f;
                var offset = Vector3.Cross(Vector3.up, tangent.normalized) * 0.64f;
                bed.Add(p + Vector3.up * 0.075f);
                left.Add(p + offset + Vector3.up * 0.15f);
                right.Add(p - offset + Vector3.up * 0.15f);

                var plan = new Vector2(p.x, p.z);
                float ground = island.GroundPoint(plan).y;
                float gap = p.y - ground;
                bool elevated = _Layout.InRiver(plan) || gap > 2.4f;
                Vector2 normal = new(offset.x, offset.z);
                normal = normal.normalized * 25f;
                bool rockCut = !elevated && _Layout.RoadDistance(plan, out _) > 31f &&
                    !_Layout.RailSupportBlocked(plan, p.y) &&
                    Mathf.Min(island.GroundPoint(plan + normal).y, island.GroundPoint(plan - normal).y) > p.y + 9f;
                if (rockCut && tunnelStart < 0) tunnelStart = i;
                if ((!rockCut || i == last) && tunnelStart >= 0)
                {
                    int tunnelEnd = rockCut ? i : i - 1;
                    if (tunnelEnd - tunnelStart >= 5)
                        BuildCircuitTunnel(island, track, tunnelStart, tunnelEnd, bridge);
                    tunnelStart = -1;
                }
                if (elevated)
                {
                    if (deck.Count == 0 && i > 0) deck.Add(track[i - 1] - Vector3.up * 0.06f);
                    deck.Add(p - Vector3.up * 0.06f);
                    if (i > 0) sincePier += Vector3.Distance(track[i - 1], p);
                    // Only clear positions reset the spacing. A crossing shifts the next
                    // pier along the span instead of deleting its scheduled support.
                    if (sincePier >= pierSpacing && gap > 1.6f && _Layout.RoadDistance(plan, out _) > 13f &&
                        !_Layout.RailSupportBlocked(plan, p.y))
                    {
                        const float embed = 1.35f;
                        island.MakeBox("Опора ж/д моста", new Vector3(p.x, ground + (gap - embed) * 0.5f, p.z),
                            new Vector3(1.8f, gap + embed - 0.12f, 1.8f), bridge);
                        sincePier = 0f;
                    }
                }
                else if (deck.Count > 0)
                {
                    deck.Add(p - Vector3.up * 0.06f);
                    FlushDeck();
                }
            }
            FlushDeck();
            island.MakeStrip($"Основание ж/д {route + 1}", bed, 1.12f, ballast, collision: false);
            island.MakeStrip($"Рельс ж/д {route + 1} A", left, 0.08f, steel, collision: false);
            island.MakeStrip($"Рельс ж/д {route + 1} B", right, 0.08f, steel, collision: false);

            void FlushDeck()
            {
                if (deck.Count > 1)
                {
                    island.MakeStrip("Настил ж/д моста", deck, 1.85f, bridge, collision: true);
                    BuildBridgeGirders(island, deck, bridge);
                }
                deck.Clear();
                sincePier = pierSpacing;
            }
        }

        static void BuildBridgeGirders(OpenWorldIsland island, List<Vector3> deck, Material material)
        {
            const float width = 1.80f;
            const float depth = 0.92f;
            var vertices = new Vector3[deck.Count * 4];
            var triangles = new int[(deck.Count - 1) * 18];
            for (int i = 0; i < deck.Count; i++)
            {
                var direction = deck[Mathf.Min(i + 1, deck.Count - 1)] - deck[Mathf.Max(i - 1, 0)];
                var side = Vector3.Cross(Vector3.up, direction).normalized * width;
                int v = i * 4;
                vertices[v] = deck[i] - side;
                vertices[v + 1] = vertices[v] - Vector3.up * depth;
                vertices[v + 3] = deck[i] + side;
                vertices[v + 2] = vertices[v + 3] - Vector3.up * depth;
                if (i == deck.Count - 1) continue;
                for (int face = 0; face < 3; face++)
                {
                    int start = v + face, t = (i * 3 + face) * 6;
                    triangles[t] = start;
                    triangles[t + 1] = start + 1;
                    triangles[t + 2] = start + 4;
                    triangles[t + 3] = start + 1;
                    triangles[t + 4] = start + 5;
                    triangles[t + 5] = start + 4;
                }
            }

            var mesh = island.OwnRailMesh(new Mesh { name = "Балка ж/д моста", vertices = vertices, triangles = triangles });
            mesh.RecalculateNormals();
            var node = new GameObject(mesh.name);
            node.transform.SetParent(island.transform, false);
            node.AddComponent<MeshFilter>().sharedMesh = mesh;
            node.AddComponent<MeshRenderer>().sharedMaterial = material;
            node.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        void BuildCircuitTunnel(OpenWorldIsland island, Vector3[] track, int first, int last, Material material)
        {
            // The terrain cut supplies the floor. This mesh closes the cut with
            // an arch, leaving a continuous opening at both ends.
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            const int archEdges = 8;
            for (int i = first; i <= last; i++)
            {
                Vector3 forward = track[Mathf.Min(i + 1, track.Length - 1)] - track[Mathf.Max(0, i - 1)];
                forward.y = 0f;
                var side = Vector3.Cross(Vector3.up, forward.normalized);
                for (int wall = 0; wall < 2; wall++)
                for (int j = 0; j <= archEdges; j++)
                {
                    float angle = Mathf.PI * j / archEdges;
                    float width = wall == 0 ? 3.4f : 4.7f;
                    float peak = wall == 0 ? 4.8f : 6.4f;
                    vertices.Add(track[i] + side * (Mathf.Cos(angle) * width) +
                        Vector3.up * (Mathf.Sin(angle) * peak - 0.25f));
                }
                int row = (i - first) * (archEdges + 1) * 2;
                for (int j = 0; j < archEdges; j++)
                {
                    const int outer = archEdges + 1;
                    const int stride = outer * 2;
                    if (i > first)
                    {
                        Quad(row + j - stride, row + j, row + j + 1 - stride, row + j + 1);
                        Quad(row + outer + j, row + outer + j - stride, row + outer + j + 1, row + outer + j + 1 - stride);
                    }
                    if (i == first) Quad(row + j, row + outer + j, row + j + 1, row + outer + j + 1);
                    if (i == last) Quad(row + outer + j, row + j, row + outer + j + 1, row + j + 1);
                }
            }

            var mesh = new Mesh { name = "Горный тоннель ж/д" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            var node = new GameObject(mesh.name);
            node.transform.SetParent(island.transform, false);
            node.AddComponent<MeshFilter>().sharedMesh = island.OwnRailMesh(mesh);
            node.AddComponent<MeshRenderer>().sharedMaterial = material;
            node.AddComponent<MeshCollider>().sharedMesh = mesh;

            void Quad(int a, int b, int c, int d)
            {
                indices.Add(a); indices.Add(b); indices.Add(c);
                indices.Add(c); indices.Add(b); indices.Add(d);
            }
        }

        float RingLength => _Layout.RailCircuits[0].Length;
        float CircuitClockLength => RingLength * (_Layout.HasRailTurnouts ? 4 : 1);

        // Две пары поочерёдно меняются заданиями с парой внутреннего кольца.
        // Решение принимается на общем участке, когда все четыре хвоста уже за стрелками.
        // Фаза расписания входит в Distance, поэтому загрузка и подключение не требуют истории.
        readonly float[] switchAt = new float[2];

        void PlanSwitches()
        {
            if (!_Layout.HasRailTurnouts) return;
            var ring = _Layout.RailCircuits[1];
            for (int pair = 0; pair < 2; pair++)
            {
                int first = 2 + pair * 2;
                float best = 60f;
                switchAt[pair] = -1;
                if (first + 1 >= _Layout.RailCircuits.Count) continue;
                for (int step = 0; step < 512; step++)
                {
                    float clock = step / 512f;
                    float clearance = ring.Length;
                    for (int side = 0; side < 2; side++)
                    {
                        int route = first + side;
                        var lane = _Layout.RailCircuits[route];
                        if (lane.StartRingTrack != 1 || lane.EndRingTrack != 1) { clearance = 0; break; }
                        float entry = ring.DistanceAtPoint(lane.RingStart);
                        float exit = ring.DistanceAtPoint(lane.RingEnd);
                        float back = Mathf.Repeat(entry - exit, ring.Length);
                        for (int group = 0; group < 2; group++)
                        {
                            float phase = group == 0 ? ServicePhase(1, side) : ServicePhase(route, 0);
                            float d = Mathf.Repeat((clock + phase) * ring.Length - exit, ring.Length);
                            clearance = Mathf.Min(clearance, Mathf.Min(d, back - d));
                        }
                    }
                    if (clearance <= best) continue;
                    best = clearance;
                    switchAt[pair] = clock;
                }
            }
        }

        int ScheduledRoute(Train train, float clock)
        {
            if (!_Layout.HasRailTurnouts || train.HomeRoute == 0) return train.HomeRoute;
            int pair = clock < 2f ? 0 : 1;
            float since = clock - pair * 2f - switchAt[pair];
            if (switchAt[pair] < 0 || since < 0 || since >= 1f) return train.HomeRoute;
            int branch = 2 + pair * 2 + train.PairSide;
            if (train.HomeRoute == 1) return branch;
            return train.HomeRoute == branch ? 1 : train.HomeRoute;
        }

        // Два состава на кольцо. У поперечной линии по одному на каждую встречную ветку.
        // Шесть разных фаз внутреннего кольца сохраняют интервалы при слиянии путей.
        static float ServicePhase(int route, int copy) =>
            route < 2 ? copy * .5f : (route / 2) / 6f + (route % 2) * .5f;

        // На ветке заменяем пропущенную дугу кольца проездом через остров за то же время.
        // MainDist измеряется в реальных метрах, поэтому сцепка не растягивается на стрелке.
        sealed class Crossover
        {
            public int Ring;
            public float Start, Span, OppositeStart, OppositeSpan;
            public IslandLayout.RailCircuit Path;
        }

        readonly Crossover[] bypasses = new Crossover[2];

        void PlanCrossovers()
        {
            var tracks = _Layout.RailCircuits;
            // Each pair has a departure, a stretch of opposing rail and a return.
            // Outer traffic runs against the sample order of the connectors.
            for (int ring = 0; ring < 2; ring++)
            {
                int first = tracks.Count - 4 + ring * 2;
                var a = tracks[first];
                var b = tracks[first + 1];
                var home = tracks[ring];
                var opposite = tracks[1 - ring];
                if (a.StartRingTrack != ring || b.EndRingTrack != ring) continue;
                var path = new List<Vector3>(a.Points);
                int n = opposite.Points.Length - 1;
                int step = ring == 0 ? 1 : -1;
                for (int i = a.RingEnd; i != b.RingStart;)
                {
                    i = (i + step + n) % n;
                    path.Add(opposite.Points[i]);
                }
                for (int i = 1; i < b.Points.Length; i++) path.Add(b.Points[i]);
                if (ring == 0) path.Reverse();
                float start = home.DistanceAtPoint(ring == 0 ? b.RingEnd : a.RingStart);
                float end = home.DistanceAtPoint(ring == 0 ? a.RingStart : b.RingEnd);
                // Reserve the entire parallel section, including the converging ends.
                int count = home.Points.Length - 1;
                float otherStart = opposite.DistanceAtPoint((count - (ring == 0 ? a.RingStart : b.RingEnd)) % count);
                float otherEnd = opposite.DistanceAtPoint((count - (ring == 0 ? b.RingEnd : a.RingStart)) % count);
                bypasses[ring] = new Crossover {
                    Ring = ring, Path = new IslandLayout.RailCircuit(path.ToArray(), closed:false),
                    Start = start, Span = Mathf.Repeat(end - start, home.Length),
                    OppositeStart = otherStart, OppositeSpan = Mathf.Repeat(otherEnd - otherStart, opposite.Length)
                };
            }

            // All traffic shares one deterministic clock. Reserve four laps in advance,
            // so clients joining mid-manoeuvre reach the same decision as the host.
            foreach (var train in _Trains)
            {
                int ring = train.HomeRoute == 0 ? 0 : 1;
                var link = bypasses[ring];
                if (link == null) continue;
                float length = tracks[ring].Length;
                for (int lap = 0; lap < 4; lap++)
                {
                    float clock = Mathf.Repeat(lap + link.Start / length - train.Phase, 4f);
                    float duration = (link.Span + (train.Cars.Count - 1) * Spacing + 12f) / length;
                    if (ScheduledRoute(train, clock) != ring ||
                        ScheduledRoute(train, Mathf.Repeat(clock + duration, 4f)) != ring) continue;
                    if (ClearForPass(link, clock, duration)) train.PassMask |= 1 << lap;
                }
            }
        }

        bool ClearForPass(Crossover link, float clock, float duration)
        {
            float length = _Layout.RailCircuits[1 - link.Ring].Length;
            foreach (var other in _Trains)
            {
                if ((other.HomeRoute == 0) == (link.Ring == 0)) continue;
                // Even a train currently on a branch retains its merge slot on the ring.
                float nose = Mathf.Repeat(clock + other.Phase, 1f) * length;
                float tail = (other.Cars.Count - 1) * Spacing;
                float gap = Mathf.Repeat(link.OppositeStart - nose + link.OppositeSpan + tail + SwitchWindow, length);
                if (gap <= link.OppositeSpan + tail + 2 * SwitchWindow + duration * length) return false;
            }
            return true;
        }

        void TrainPose(Train train, int car, out Vector3 position, out Quaternion rotation)
        {
            float distance = train.MainDist - car * Spacing;
            if (train.Route < 2 && train.PassMask != 0)
            {
                var link = bypasses[train.Route];
                float length = _Layout.RailCircuits[train.Route].Length;
                float along = Mathf.Repeat(distance - link.Start, length);
                int lap = Mathf.RoundToInt(Distance / RingLength + train.Phase -
                    (car * Spacing + link.Start + along) / length) & 3;
                if (along <= link.Span && (train.PassMask & (1 << lap)) != 0)
                {
                    float d = along * link.Path.Length / link.Span;
                    position = link.Path.Position(d) + Vector3.up * .17f;
                    rotation = Quaternion.LookRotation(link.Path.Position(d + 1.8f) - link.Path.Position(d - 1.8f));
                    return;
                }
            }
            CircuitPose(train.Route, distance, out position, out rotation, forTrain:true);
        }

        float ServiceDistance(Train train)
        {
            float clock = Distance / RingLength;
            train.Route = ScheduledRoute(train, clock);
            var line = _Layout.RailCircuits[train.Route];
            float phase = Mathf.Repeat(clock + train.Phase, 1f);
            if (line.Closed) return phase * line.Length;
            var ring = _Layout.RailCircuits[1];
            float entry = ring.DistanceAtPoint(line.RingStart);
            float skipped = Mathf.Repeat(ring.DistanceAtPoint(line.RingEnd) - entry, ring.Length);
            float d = Mathf.Repeat(phase * ring.Length - entry, ring.Length);
            return d < skipped ? line.Length * (d / skipped) : line.Length + d - skipped;
        }

        Vector3 CircuitPoint(int route, float distance, bool forTrain)
        {
            var line = _Layout.RailCircuits[route];
            if (!forTrain || line.Closed || (distance >= 0 && distance <= line.Length))
                return line.Position(distance);
            var ring = _Layout.RailCircuits[1];
            return distance < 0 ? ring.Position(ring.DistanceAtPoint(line.RingStart) + distance)
                : ring.Position(ring.DistanceAtPoint(line.RingEnd) + distance - line.Length);
        }

        void CircuitPose(int route, float distance, out Vector3 position, out Quaternion rotation, bool forTrain = false)
        {
            position = CircuitPoint(route, distance, forTrain) + Vector3.up * 0.17f;
            rotation = Quaternion.LookRotation(CircuitPoint(route, distance + 1.8f, forTrain) -
                CircuitPoint(route, distance - 1.8f, forTrain));
        }

        void PlaceCircuitTrains(bool immediate)
        {
            foreach (var train in _Trains)
            {
                train.MainDist = ServiceDistance(train);
                for (int i = 0; i < train.Cars.Count; i++)
                {
                    var car = train.Cars[i];
                    TrainPose(train, i, out var position, out var rotation);
                    if (immediate)
                    {
                        car.position = position;
                        car.rotation = rotation;
                        car.gameObject.SetActive(true);
                    }
                    else
                    {
                        car.MovePosition(position);
                        car.MoveRotation(rotation);
                    }
                }
            }
        }

        bool CircuitCrossingOccupied((int branch, float distance) crossing)
        {
            var crossingLine = _Layout.RailCircuits[crossing.branch];
            // Treat a crossing across the two close tracks as one protected area.
            if (_Layout.PairedSwitches && (crossing.branch < 2 || crossingLine.StartRingTrack != crossingLine.EndRingTrack))
            {
                var point = crossingLine.Position(crossing.distance);
                foreach (var train in _Trains)
                {
                    if (train.Route > 1 || train.PassMask == 0) continue;
                    var ring = _Layout.RailCircuits[train.Route];
                    var link = bypasses[train.Route];
                    float ahead = DeltaAlong(ring.Length, train.MainDist, link.Start);
                    if (ahead > 110f || ahead < -link.Span - 45f) continue;
                    if ((ring.Position(train.MainDist) - point).sqrMagnitude < 110f * 110f) return true;
                }
            }
            foreach (var train in _Trains)
            {
                var line = _Layout.RailCircuits[train.Route];
                float length = line.Length, along = crossing.distance;
                float speed = Speed * length / RingLength;
                if (line.Closed)
                {
                    if (train.Route != crossing.branch) continue;
                }
                else
                {
                    if (crossing.branch != train.Route && crossing.branch != 1) continue;
                    var ring = _Layout.RailCircuits[1];
                    float exit = ring.DistanceAtPoint(line.RingEnd);
                    float back = Mathf.Repeat(ring.DistanceAtPoint(line.RingStart) - exit, ring.Length);
                    length += back;
                    if (crossing.branch == 1)
                    {
                        float offset = Mathf.Repeat(crossing.distance - exit, ring.Length);
                        if (offset > back + .02f) continue;
                        along = line.Length + offset;
                    }
                    speed = Speed * ring.Length / RingLength * Mathf.Max(1f, line.Length / (ring.Length - back));
                }
                float remaining = DeltaAlong(length, train.MainDist, along);
                if (remaining >= -(train.Cars.Count - 1) * Spacing - 5f && remaining <= speed * 4f) return true;
            }
            return false;
        }
    }
}
