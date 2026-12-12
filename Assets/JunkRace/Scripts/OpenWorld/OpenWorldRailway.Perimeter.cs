using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    sealed partial class OpenWorldRailway
    {
        IslandLayout.RailCircuit _TurnoutService;
        readonly List<(int route, float start, float end, float trackStart)> _ServiceSpans = new();

        void BuildCircuitRailway(OpenWorldIsland island, OpenWorldSave world)
        {
            var ballast = island.MaterialFor(new Color(0.39f, 0.28f, 0.20f));
            var steel = island.MaterialFor(new Color(0.61f, 0.65f, 0.65f));
            var bridge = island.MaterialFor(new Color(0.40f, 0.39f, 0.36f));
            var livery = island.MaterialFor(Color.white);
            livery.mainTexture = Resources.Load<Texture2D>("Railway/Textures/colormap");
            _Trains.Clear();
            _Crossings.Clear();

            for (int route = 0; route < _Layout.RailCircuits.Count; route++)
            {
                var circuit = _Layout.RailCircuits[route];
                BuildCircuitStrips(island, circuit, route, ballast, steel, bridge);
                if (_Layout.HasRailTurnouts && route >= 2) continue;
                var service = GetTrainCircuit(route);
                float phase = _TurnoutService == null ? route * 0.23f * service.Length
                    : route == 1 ? _ServiceSpans.Find(span => span.route >= 2).start - 80f : 0f;
                var train = new Train
                {
                    Route = route,
                    Phase = phase,
                    MainDist = Mathf.Repeat(Distance / LoopLength * CircuitLaps(route) * service.Length + phase, service.Length),
                };
                CreateRailCars(world, livery, train, route, route < 2 ? 5 : 3);
                _Trains.Add(train);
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
                    island.MakeStrip("Настил ж/д моста", deck, 1.85f, bridge);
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

        IslandLayout.RailCircuit GetTrainCircuit(int route) =>
            route == 1 && _TurnoutService != null ? _TurnoutService : _Layout.RailCircuits[route];

        float CircuitClockLength => _Layout.HasRailTurnouts && _TurnoutService != null
            ? _TurnoutService.Length : _Layout.RailCircuits[0].Length;

        int CircuitLaps(int route) => _TurnoutService != null && route == 0
            ? Mathf.Max(1, Mathf.RoundToInt(_TurnoutService.Length / _Layout.RailCircuits[0].Length)) : 1;

        void CircuitPose(int route, float distance, out Vector3 position, out Quaternion rotation, bool forTrain = false)
        {
            var circuit = forTrain ? GetTrainCircuit(route) : _Layout.RailCircuits[route];
            position = circuit.Position(distance) + Vector3.up * 0.17f;
            rotation = Quaternion.LookRotation(circuit.Position(distance + 1.8f) - circuit.Position(distance - 1.8f));
        }

        void PlaceCircuitTrains(bool immediate)
        {
            foreach (var train in _Trains)
            {
                var circuit = GetTrainCircuit(train.Route);
                train.MainDist = Mathf.Repeat(Distance / LoopLength * CircuitLaps(train.Route) * circuit.Length + train.Phase, circuit.Length);
                for (int i = 0; i < train.Cars.Count; i++)
                {
                    var car = train.Cars[i];
                    CircuitPose(train.Route, train.MainDist - i * Spacing, out var position, out var rotation, forTrain: true);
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

        void BuildTurnoutService()
        {
            var ring = _Layout.RailCircuits[1];
            int count = ring.Points.Length - 1;
            var points = new List<Vector3>(ring.Points.Length * 4) { ring.Points[0] };
            _ServiceSpans.Clear();
            float length = 0f;
            int cursor = 0;

            // Make one full lap before alternating through the two corridors.
            RingTo(0, fullLap: true);
            for (int route = 2; route < _Layout.RailCircuits.Count; route++)
            {
                var lane = _Layout.RailCircuits[route];
                if (lane.StartRingTrack != 1 || lane.EndRingTrack != 1) continue;
                RingTo(lane.RingStart);
                float start = length;
                for (int i = 1; i < lane.Points.Length; i++) Append(lane.Points[i]);
                _ServiceSpans.Add((route, start, length, 0f));
                cursor = lane.RingEnd;
            }
            RingTo(0);
            _TurnoutService = new IslandLayout.RailCircuit(points.ToArray());

            void RingTo(int target, bool fullLap = false)
            {
                if (cursor == target && !fullLap) return;
                float from = length;
                float trackStart = ring.DistanceAtPoint(cursor);
                do
                {
                    cursor = (cursor + 1) % count;
                    Append(ring.Points[cursor]);
                }
                while (cursor != target);
                _ServiceSpans.Add((1, from, length, trackStart));
            }

            void Append(Vector3 p)
            {
                length += Vector3.Distance(points[^1], p);
                points.Add(p);
            }
        }

        bool CircuitCrossingOccupied((int branch, float distance) crossing)
        {
            if (_TurnoutService != null && crossing.branch > 0)
            {
                var train = _Trains[1];
                float trackLength = _Layout.RailCircuits[crossing.branch].Length;
                foreach (var span in _ServiceSpans)
                {
                    if (span.route != crossing.branch) continue;
                    float along = span.start + Mathf.Repeat(crossing.distance - span.trackStart, trackLength);
                    if (along <= span.end + 0.02f && NearTrain(train, along, _TurnoutService.Length)) return true;
                }
                return false;
            }

            return NearTrain(_Trains[crossing.branch], crossing.distance, _Layout.RailCircuits[crossing.branch].Length);

            bool NearTrain(Train train, float distance, float length)
            {
                float remaining = DeltaAlong(length, train.MainDist, distance);
                float currentSpeed = Speed * CircuitLaps(train.Route) * length / LoopLength;
                return remaining >= -(train.Cars.Count - 1) * Spacing - 5f && remaining <= currentSpeed * 4f;
            }
        }
    }
}
