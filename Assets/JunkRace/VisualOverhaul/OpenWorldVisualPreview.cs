using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JunkRace
{
    static class OpenWorldVisualPreview
    {
#if UNITY_EDITOR
        const string Preference = "JunkRace.OpenWorld.VisualBenchmarkPreview";
        const string MenuPath = "JunkRace/Visual Overhaul/Preview in Free World (next load)";

        internal static bool Enabled => UnityEditor.EditorPrefs.GetBool(Preference, true);
#else
        internal const bool Enabled = true;
#endif

        internal static readonly Color DaylightSun = new Color(1f, 0.90f, 0.78f);
        internal static readonly StylizedAtmosphere.Palette Daylight = new()
        {
            Zenith = new Color(0.48f, 0.62f, 0.85f),
            Horizon = new Color(0.71f, 0.78f, 0.95f),
            Near = new Color(0.54f, 0.66f, 0.84f),
            Glow = DaylightSun,
            GlowStrength = 0.12f
        };

#if UNITY_EDITOR
        [UnityEditor.MenuItem(MenuPath)]
        static void Toggle() => UnityEditor.EditorPrefs.SetBool(Preference, !Enabled);

        [UnityEditor.MenuItem(MenuPath, true)]
        static bool Validate()
        {
            UnityEditor.Menu.SetChecked(MenuPath, Enabled);
            return true;
        }
#endif

        internal static Color RoadColor(int biome) => biome switch
        {
            0 => VisualBenchmark.Earth.gamma,
            1 => new Color(0.73f, 0.56f, 0.40f),
            2 => new Color(0.57f, 0.47f, 0.40f),
            _ => new Color(0.69f, 0.72f, 0.76f)
        };

        internal const int MeadowSpan = 256;

        // Bake once per island. Blend opposite noise samples for seamless repeat on terrain and shoulders.
        internal static Texture2D MakeMeadow()
        {
            const int n = MeadowSpan;
            var pixels = new Color32[n * n];
            for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float u = Mathf.SmoothStep(0, 1, x / (float)n);
                float v = Mathf.SmoothStep(0, 1, z / (float)n);
                float Row(int y, int scale) => Mathf.Lerp(VisualBenchmark.MeadowNoise(x * scale, y * scale),
                    VisualBenchmark.MeadowNoise((x - n) * scale, y * scale), u);
                float Patch(int scale) => Mathf.Lerp(Row(z, scale), Row(z - n, scale), v);
                // Replace the fixed foreground highlight with warm patches throughout the island.
                float zone = Patch(1) * 0.72f + Patch(5) * 0.28f;
                float dry = Mathf.SmoothStep(0.04f, 0.96f, Mathf.InverseLerp(0.36f, 0.66f, zone));
                var tint = Color.Lerp(VisualBenchmark.Meadow, VisualBenchmark.Ochre, dry);
                // Terrain/Lit receives sky irradiance in addition to direct sunlight.
                // Bake its correction into the shared map so shoulders match the field.
                tint *= new Color(0.48f, 0.58f, 0.25f);
                // Terrain/Lit reads diffuse alpha as smoothness without the mask variant.
                tint.a = 0f;
                pixels[z * n + x] = tint;
            }
            var map = new Texture2D(n, n, TextureFormat.RGBA32, true, true)
            {
                name = "Benchmark Meadow", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Repeat
            };
            map.SetPixels32(pixels);
            map.Apply(true, true);
            return map;
        }

        // Broad mineral bands at the foot of the faceted mountains. Integer
        // frequencies keep the tile seamless on both terrain and road shoulders.
        internal static Texture2D MakeGranite() => MakeGranite(new Color(0.13f, 0.14f, 0.17f),
            new Color(0.30f, 0.235f, 0.17f));

        internal static Texture2D MakeGranite(Color low, Color high)
        {
            const int n = 128;
            var pixels = new Color32[n * n];
            for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float u = x * (2 * Mathf.PI / n), v = z * (2 * Mathf.PI / n);
                float folds = Mathf.Sin(2*u + 3*v + Mathf.Sin(4*v)) + 0.6f * Mathf.Sin(5*u - 2*v)
                    + 0.28f * Mathf.Cos(11*u + 7*v);
                float band = Mathf.Round(folds * 3) / 3;
                var tint = Color.Lerp(low, high, 0.5f + band * 0.26f);
                tint.a = 0f;
                pixels[z*n + x] = tint;
            }
            var map = new Texture2D(n, n, TextureFormat.RGBA32, true, true)
                { name = "Benchmark Granite", filterMode = FilterMode.Trilinear };
            map.SetPixels32(pixels);
            map.Apply(true, true);
            return map;
        }

        internal static void TintGround(Material terrain)
        {
            if (!terrain.HasProperty("_GrassColor")) return;
            terrain.SetColor("_GrassColor", VisualBenchmark.Meadow.gamma);
            terrain.SetColor("_DryGrassColor", VisualBenchmark.Ochre.gamma);
            terrain.SetFloat("_PatchStrength", 0.84f);
        }

        internal static void EnablePostProcessing(Camera camera)
        {
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.requiresDepthTexture = true;
        }

        internal static void Apply(StylizedAtmosphere atmosphere, DayNightCycle clock,
            VolumeProfile profile, Bloom bloom)
        {
            atmosphere.ApplyBenchmarkHaze();
            clock.VisualBenchmarkPreview = true;

            bloom.intensity.Override(0f);
            profile.Add<Tonemapping>().mode.Override(TonemappingMode.None);
            var color = profile.Add<ColorAdjustments>();
            color.contrast.Override(6f);
            color.saturation.Override(2f);
            color.postExposure.Override(0.04f);
        }
    }
}
