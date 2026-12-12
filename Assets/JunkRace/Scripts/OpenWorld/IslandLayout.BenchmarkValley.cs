using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    public sealed partial class IslandLayout
    {
        internal static readonly Vector2 BenchmarkValleyOrigin = new(380f, -465f);

        internal bool InLake(Vector2 point)
        {
            if (RaisedLake) return LakeDistance(point) < 76f;
            if (!HasBenchmarkValley) return (point - LakeCenter).sqrMagnitude < 100f * 100f;
            var local = point - BenchmarkValleyOrigin;
            return VisualBenchmark.LakeField(local.x, local.y) <= 1.12f;
        }

        internal bool InBenchmarkValley(Vector2 point)
        {
            if (!HasBenchmarkValley) return false;
            Vector2 local = point - BenchmarkValleyOrigin;
            bool valley = local.x > -335f && local.x < 245f && local.y > -214f && local.y < 486f;
            return valley || BenchmarkMassif(point) < 1f;
        }

        internal float BenchmarkMassif(Vector2 point)
        {
            if (!HasBenchmarkValley) return float.PositiveInfinity;
            Vector2 local = point - BenchmarkValleyOrigin - new Vector2(-231f, 548f);
            Vector2 scaled = new(local.x / 203f, local.y / 185f);
            float angle = Mathf.Atan2(scaled.y, scaled.x);
            float rim = 1f + 0.15f * Mathf.Sin(angle * 5f + 0.9f) + 0.09f * Mathf.Cos(angle * 3f);
            return scaled.magnitude / rim;
        }

        bool RailCrossesBenchmarkView(Vector2 point)
        {
            if (!HasBenchmarkValley) return false;
            var local = point - BenchmarkValleyOrigin;
            return local.x > -435f && local.x < 330f && local.y > -105f && local.y < 470f;
        }

        float BlendBenchmarkValley(Vector2 point, float generated)
        {
            Vector2 local = point - BenchmarkValleyOrigin;
            float blend = Mathf.SmoothStep(0f, 1f, Mathf.Min(
                Mathf.InverseLerp(-400f, -255f, local.x) * Mathf.InverseLerp(410f, 215f, local.x),
                Mathf.InverseLerp(-260f, -110f, local.y) * Mathf.InverseLerp(1070f, 680f, local.y)));
            if (blend <= 0f) return generated;
            float height = VisualBenchmark.GroundHeight(local.x, local.y) - 4f;
            // Fold the large silhouettes into the physical terrain so roads,
            // rails and collision all see the same mountain slopes.
            float massif = BenchmarkMassif(point);
            height += 162f * Mathf.Min(1f, Mathf.Max(0f, 1f - massif) * 1.36f);
            height += Ridge(297f, 514f, 153f, 175f, 92f);
            return Mathf.Lerp(generated, height, blend);

            float Ridge(float x, float z, float rx, float rz, float peak)
            {
                var offset = new Vector2((local.x - x) / rx, (local.y - z) / rz);
                float foot = Mathf.Clamp01(1f - offset.magnitude);
                return peak * Mathf.SmoothStep(0f, 1f, foot);
            }
        }

        void InstallBenchmarkValley()
        {
            MainYard = BenchmarkValleyOrigin + new Vector2(0f, -155f);
            MainYardHeight = VisualBenchmark.GroundHeight(0f, -95f) - 4f;
            const int endZ = 420;
            var points = new List<Vector2>();
            var heights = new List<float>();
            for (int z = -111; z <= endZ; z += 3)
            {
                float x = VisualBenchmark.RoadX(z);
                points.Add(BenchmarkValleyOrigin + new Vector2(x, z));
                heights.Add(VisualBenchmark.GroundHeight(x, z) - 4f);
            }

            Vector2 exit = points[^1];
            Vector2 direction = (exit - points[^2]).normalized;
            Vector2 join = _Roads[1][0];
            float best = float.PositiveInfinity;
            // Attach to an actual sample on the existing road loop. End the
            // authored part before other routes enter the valley.
            foreach (Vector2 candidate in _Roads[1])
            {
                Vector2 delta = candidate - exit;
                if (delta.y < 35f || Mathf.Abs(delta.x) > 200f) continue;
                float cost = delta.sqrMagnitude + Mathf.Abs(delta.x) * 100f;
                if (cost >= best) continue;
                best = cost;
                join = candidate;
            }
            float joinHeight = RoadHeight(join);
            float exitHeight = heights[^1];
            float length = Vector2.Distance(exit, join);
            int steps = Mathf.Max(2, Mathf.CeilToInt(length / 3f));
            Vector2 control = exit + direction * (length * 0.45f);
            for (int step = 1; step <= steps; step++)
            {
                float t = step / (float)steps;
                points.Add(Vector2.Lerp(Vector2.Lerp(exit, control, t), Vector2.Lerp(control, join, t), t));
                heights.Add(Mathf.SmoothStep(exitHeight, joinHeight, t));
            }
            _Roads[0] = points.ToArray();
            _RoadProfiles[0] = heights.ToArray();
            IndexNaturalRoads();
        }
    }
}
