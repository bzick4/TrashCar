using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    // The height map is temporary. Only two lighting weights per vertex survive
    // the bake. All supplied meshes share the same coordinate space.
    internal sealed class AlpineRelief
    {
        const int Resolution = 640;
        readonly float[] _heights = new float[Resolution * Resolution];
        readonly Vector2 _origin;
        readonly float _scale;
        readonly Vector2 _toSun;
        readonly float _rise;

        public AlpineRelief(List<Mesh> surfaces, Vector3 towardLight)
        {
            var bounds = surfaces[0].bounds;
            foreach (var mesh in surfaces) bounds.Encapsulate(mesh.bounds);
            _origin = new Vector2(bounds.min.x, bounds.min.z);
            _scale = (Resolution - 1) / Mathf.Max(1f, bounds.size.x, bounds.size.z);
            var horizontal = new Vector2(towardLight.x, towardLight.z);
            _toSun = horizontal.normalized;
            _rise = towardLight.y / Mathf.Max(horizontal.magnitude, .001f);
            System.Array.Fill(_heights, float.NegativeInfinity);
            foreach (var mesh in surfaces) Rasterize(mesh);
        }

        Vector2 Grid(Vector3 v) => (new Vector2(v.x, v.z) - _origin) * _scale;
        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        void Rasterize(Mesh mesh)
        {
            var points = mesh.vertices;
            var indices = mesh.triangles;
            for (int i = 0; i < indices.Length; i += 3)
            {
                Vector3 a = points[indices[i]], b = points[indices[i+1]], c = points[indices[i+2]];
                Vector2 p = Grid(a), q = Grid(b), r = Grid(c);
                Vector2 lo = Vector2.Min(p, Vector2.Min(q, r)), hi = Vector2.Max(p, Vector2.Max(q, r));
                Vector2 ab = q - p, ac = r - p;
                float area = Cross(ab, ac);
                if (Mathf.Abs(area) < .00001f) continue;
                for (int z = Mathf.Max(0, Mathf.CeilToInt(lo.y)); z <= hi.y && z < Resolution; z++)
                for (int x = Mathf.Max(0, Mathf.CeilToInt(lo.x)); x <= hi.x && x < Resolution; x++)
                {
                    Vector2 d = new Vector2(x, z) - p;
                    float u = Cross(d, ac) / area, v = Cross(ab, d) / area;
                    if (u < 0 || v < 0 || u + v > 1) continue;
                    float y = a.y + (b.y - a.y) * u + (c.y - a.y) * v;
                    int index = z * Resolution + x;
                    _heights[index] = Mathf.Max(_heights[index], y);
                }
            }
        }

        float Slope(Vector2 start, float height, Vector2 direction, int step)
        {
            Vector2 point = start + direction * step;
            int x = Mathf.RoundToInt(point.x), z = Mathf.RoundToInt(point.y);
            if ((uint)x >= Resolution || (uint)z >= Resolution) return 0f;
            return (_heights[z * Resolution + x] - height) * _scale / step;
        }

        // Estimate sky occlusion from opposing horizons. On an open, tilted
        // plane the opposing slopes cancel, so only concave areas darken.
        public Vector2 Shade(Vector3 point)
        {
            Vector2 start = Grid(point);
            float basin = 0f, blocker = 0f;
            for (int step = 2; step <= 64; step *= 2)
            {
                float x = Slope(start, point.y, Vector2.right, step) + Slope(start, point.y, Vector2.left, step);
                float z = Slope(start, point.y, Vector2.up, step) + Slope(start, point.y, Vector2.down, step);
                basin = Mathf.Max(basin, Mathf.Max(x, z));
                blocker = Mathf.Max(blocker, Slope(start, point.y, _toSun, step));
            }
            return new Vector2(Mathf.Clamp01(basin * .82f), Mathf.SmoothStep(0, 1,
                Mathf.InverseLerp(_rise - .08f, _rise + .23f, blocker)));
        }

        public void Apply(Mesh mesh)
        {
            Vector3[] points = mesh.vertices;
            var weights = new Vector2[points.Length];
            for (int i = 0; i < points.Length; i++) weights[i] = Shade(points[i]);
            mesh.uv2 = weights;
        }
    }
}
