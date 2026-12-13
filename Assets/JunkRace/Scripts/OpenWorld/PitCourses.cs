using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    // Only shared road samples connect. A crossing in projection (e.g. a bridge) is not a turn.
    sealed class PitCourses
    {
        internal sealed class Course
        {
            internal Vector3[] Path;
            internal int[] Gates, Junctions;
            internal float[] Distance;
            internal float Length => Distance[^1];
        }

        internal sealed class Stop
        {
            internal Vector3 Position;
            internal Vector3 Side;
            internal readonly Course[] Options = new Course[6];
        }

        sealed class Node
        {
            internal Vector2 Point;
            internal readonly List<Node> Links = new(2);
            internal bool Used;
        }

        internal readonly List<Stop> Stops = new();
        readonly IslandLayout layout;
        readonly List<Node> chain = new();
        readonly List<Node>[] best = new List<Node>[6];
        readonly float[] targets = { 1350, 3300, 5450, 1000, 2000, 3000 };
        readonly float[] scores = new float[6];
        int budget;
        int mode;
        readonly int[] cursor = new int[4096];
        readonly float[] lengths = new float[4096];

        internal PitCourses(IslandLayout world)
        {
            layout = world;
            if (!world.Natural) return;
            var nodes = new Dictionary<Vector2Int, Node>();
            var candidates = new List<Node>();
            foreach (var road in world.Roads)
            {
                Node prev = null;
                foreach (var p in road)
                {
                    var key = Vector2Int.RoundToInt(p * 10);
                    if (!nodes.TryGetValue(key, out var node))
                    {
                        nodes.Add(key, node = new Node { Point = p });
                        candidates.Add(node);
                    }
                    if (prev != null && prev != node && !prev.Links.Contains(node))
                    {
                        prev.Links.Add(node);
                        node.Links.Add(prev);
                    }
                    prev = node;
                }
            }
            var counts = new Dictionary<RaceBiome, int>();
            // Visit roads in several passes to spread starts over the whole island.
            for (int pass = 0; pass < 3 && Stops.Count < 12; pass++)
                for (int k = pass; k < candidates.Count && Stops.Count < 12; k += 13)
                {
                    var n = candidates[k];
                    var p = n.Point;
                    if (n.Links.Count != 2 || Stops.Exists(s => (XZ(s.Position) - p).sqrMagnitude < 350 * 350)) continue;
                    var biome = layout.Biome(p);
                    counts.TryGetValue(biome, out int count);
                    if (count > pass || layout.MainYardDistance(p) < 110 || layout.RailClearance(p) < 22 ||
                        layout.InRiver(p) || layout.InLake(p) || layout.IsInRockPassBore(p, out _)) continue;
                    bool near = false;
                    for (int i = 0; i < 4; i++) near |= (p - layout.RegionalYard(i)).sqrMagnitude < 90 * 90;
                    if (near) continue;
                    var axis = (n.Links[1].Point - n.Links[0].Point).normalized;
                    var side = Vector2.Perpendicular(axis);
                    var center = Road(p);
                    bool Suitable(Vector2 q) => !layout.InRiver(q) && !layout.InLake(q) &&
                        Mathf.Abs(layout.Height(q) - center.y) < 1.1f && layout.RailClearance(q) > 10;
                    if (!Suitable(p + side * 10)) side = -side;
                    if (!Suitable(p + side * 10)) continue;
                    for (int i = 0; i < 6; i++) { scores[i] = float.PositiveInfinity; best[i] = null; }
                    chain.Add(n);
                    n.Used = true;
                    for (mode = 0; mode < 4; mode++)
                        foreach (var next in n.Links)
                        {
                            budget = mode == 3 ? 7000 : 4500;
                            Walk(next, Vector2.Distance(p, next.Point));
                        }
                    n.Used = false;
                    chain.Clear();
                    if (best[0] == null || best[3] == null && best[4] == null && best[5] == null) continue;
                    var stop = new Stop { Position = center, Side = new Vector3(side.x, 0, side.y) };
                    for (int i = 0; i < 6; i++)
                        if (best[i] != null) stop.Options[i] = Bake(best[i]);
                    // Where no shorter loop exists, change lap count on the same closed course.
                    stop.Options[4] ??= stop.Options[3] ?? stop.Options[5];
                    stop.Options[3] ??= stop.Options[4];
                    stop.Options[5] ??= stop.Options[4];
                    Stops.Add(stop);
                    counts[biome] = count + 1;
                }
        }

        internal static Vector2 XZ(Vector3 p) => new(p.x, p.z);
        Vector3 Road(Vector2 p) => new(p.x, layout.RoadSurfaceHeight(p, 0.16f), p.y);

        // Iterative, bounded simple path search. Avoid recursion on the WebGL stack.
        void Walk(Node first, float initial)
        {
            bool loop = mode < 3;
            float limit = mode == 0 ? 1600 : mode == 1 ? 2500 : loop ? 4100 : 5700;
            void Push(Node n, float distance)
            {
                cursor[chain.Count] = n.Links.Count;
                lengths[chain.Count] = distance;
                n.Used = true;
                chain.Add(n);
            }
            Push(first, initial);
            while (chain.Count > 1)
            {
                int top = chain.Count - 1;
                var n = chain[top];
                if (budget <= 0 || cursor[top] == 0 || top >= cursor.Length - 1)
                {
                    n.Used = false;
                    chain.RemoveAt(top);
                    continue;
                }
                var next = n.Links[--cursor[top]];
                bool closed = next == chain[0];
                if (next.Used && (!loop || !closed || top < 3)) continue;
                budget--;
                float distance = lengths[top] + Vector2.Distance(n.Point, next.Point);
                if (distance > limit || loop && distance + Vector2.Distance(next.Point, chain[0].Point) > limit) continue;
                if (closed && distance < (mode == 0 ? 500 : mode == 1 ? 1600 : 2500)) continue;
                if (closed == loop)
                {
                    for (int i = loop ? mode + 3 : 0; i < (loop ? mode + 4 : 3); i++)
                    {
                        if (!loop && (distance < targets[i] || distance > targets[i] + 100)) continue;
                        float score = Mathf.Abs(distance - targets[i]);
                        if (score >= scores[i]) continue;
                        scores[i] = score;
                        best[i] ??= new List<Node>();
                        best[i].Clear();
                        best[i].AddRange(chain);
                        best[i].Add(next);
                    }
                }
                if (!closed) Push(next, distance);
            }
        }

        Course Bake(List<Node> nodes)
        {
            var path = new Vector3[nodes.Count];
            var dist = new float[path.Length];
            var gates = new List<int> { 0 };
            var junctions = new List<int>();
            for (int i = 0; i < path.Length; i++)
            {
                path[i] = Road(nodes[i].Point);
                if (i == 0) continue;
                if (i < nodes.Count - 1 && nodes[i].Links.Count >= 3) junctions.Add(i);
                dist[i] = dist[i - 1] + Vector3.Distance(path[i], path[i - 1]);
                if (dist[i] - dist[gates[^1]] >= 95) gates.Add(i);
            }
            if (dist[^1] - dist[gates[^1]] < 35) gates.RemoveAt(gates.Count - 1);
            gates.Add(path.Length - 1);
            return new Course { Path = path, Distance = dist, Gates = gates.ToArray(), Junctions = junctions.ToArray() };
        }
    }
}
