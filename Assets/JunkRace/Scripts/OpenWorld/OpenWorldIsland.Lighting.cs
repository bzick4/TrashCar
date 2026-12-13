using UnityEngine;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        Material _alpineRock, _alpineFirs, _alpinePeaks, _alpineWater;
        Texture2D _horizons, _grain;

        // Sample the actual terrain grid. Four horizons allow moving sunlight
        // without rebuilding the map or extending the shadow cascades.
        System.Collections.IEnumerator PrepareLighting(float[,] heights)
        {
            const int n = HeightResolution;
            const float metres = 2f * IslandLayout.HalfSize / (n - 1);
            var pixels = new Color32[n * n];
            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                    pixels[z*n+x] = new Color32(Horizon(x,z,1,0), Horizon(x,z,-1,0),
                        Horizon(x,z,0,1), Horizon(x,z,0,-1));
                if (z % 32 == 31) yield return null;
            }

            _horizons = Own(new Texture2D(n, n, TextureFormat.RGBA32, true, true)
                { name = "Island horizons", wrapMode = TextureWrapMode.Clamp });
            _horizons.SetPixels32(pixels);
            _horizons.Apply(true, true);
            _grain = Own(VisualBenchmark.SurfaceGrain());
            // Unity creates the additional terrain passes internally. They and
            // the road shoulders must all see the same island-space textures.
            Shader.SetGlobalTexture("_JR_IslandHorizons", _horizons);
            Shader.SetGlobalTexture("_JR_IslandGrain", _grain);
            Shader.SetGlobalVector("_JR_IslandUV", new Vector4(1f / (n * metres),0,0,0));
            var alpine = _Art.AlpineShader;
            if (alpine == null) yield break;
            _alpinePeaks = Surface(0);
            _alpineRock = Surface(4);
            _alpineFirs = Surface(3);
            var lake = _Art.AlpineLakeShader;
            if (lake != null)
            {
                _alpineWater = Own(new Material(lake));
                _alpineWater.SetTexture("_Grain", _grain);
                _alpineWater.SetVector("_Basin", Vector4.zero);
            }

            Material Surface(int mode)
            {
                var mat = Own(new Material(alpine));
                mat.SetTexture("_Grain", _grain);
                mat.SetVector("_LandscapeSurface", new Vector4(mode, 0, 0, 1));
                return mat;
            }

            byte Horizon(int x, int z, int dx, int dz)
            {
                float h = heights[z,x], slope = 0;
                for (int step = 1; step <= 32; step *= 2)
                {
                    int u = x + dx*step, v = z + dz*step;
                    if ((uint)u >= n || (uint)v >= n) break;
                    slope = Mathf.Max(slope, (heights[v,u] - h) / step);
                }
                return (byte)(255f * Mathf.Clamp01(slope * VerticalSize / (2f * metres)));
            }
        }

        void ReleaseLighting()
        {
            if (!_horizons || Shader.GetGlobalTexture("_JR_IslandHorizons") != _horizons) return;
            Shader.SetGlobalVector("_JR_IslandUV", Vector4.zero);
            Shader.SetGlobalTexture("_JR_IslandHorizons", null);
            Shader.SetGlobalTexture("_JR_IslandGrain", null);
        }
    }
}
