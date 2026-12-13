using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JunkRace
{
    // Standalone environment. The actual car still uses the game's Vehicle,
    // Part and AttachPoint components and their normal suspension.
    public sealed partial class VisualBenchmark : MonoBehaviour, IPartInput
    {
        [SerializeField] Vehicle vehicle;
        [SerializeField] Transform[] wheelPivots;
        [SerializeField] Transform seat;
        [SerializeField] Transform steering;
        [SerializeField] GameObject bathtub;
        [SerializeField] GameObject wheel;
        [SerializeField] GameObject chair;
        [SerializeField] GameObject steeringWheel;
        [SerializeField] GameObject pine;
        [SerializeField] GameObject boulder;
        [SerializeField] Shader landscapeShader;
        [SerializeField] Shader alpineShader;
        [SerializeField] Shader waterShader;
        [SerializeField] Shader skyShader;
        [SerializeField] Shader toonShader;

        readonly List<Object> owned = new();
        readonly Dictionary<Material, Material> matteCopies = new();
        Camera shot;
        bool freeCamera;
        float yaw, pitch;
        Material landscape, stone, metal;
        readonly List<Mesh> reliefSurfaces = new();
        const float LakeLevel = 12.0f;

        public float Throttle => freeCamera ? 0f : Axis(Key.W, Key.S, Key.UpArrow, Key.DownArrow);
        public float Steer => freeCamera ? 0f : Axis(Key.D, Key.A, Key.RightArrow, Key.LeftArrow);
        public bool Handbrake => freeCamera || Keyboard.current?.spaceKey.isPressed == true;
        public bool Special => false;

        void Awake()
        {
            landscape = Own(new Material(alpineShader) { name = "Medium · alpine landscape" });
            landscape.SetTexture("_Grain", Own(SurfaceGrain()));
            stone = Matte(new Color(0.45f, 0.40f, 0.35f), "Benchmark · stone");
            metal = Matte(new Color(0.32f, 0.23f, 0.16f), "Benchmark · rusted frame");
            MakeLighting();
            BuildLandscape();
            BuildLake();
            BuildRanges();
            BuildCliff();
            var relief = new AlpineRelief(reliefSurfaces, -RenderSettings.sun.transform.forward);
            foreach (var mesh in reliefSurfaces) relief.Apply(mesh);
            reliefSurfaces.Clear();
            BuildVegetation(relief);
            BuildClouds();
            DressVehicle();
            ResetCar();
            vehicle.gameObject.SetActive(true);
            vehicle.SetDriver(this);
            Follow(true);
        }

        // A single tiled texture shared by the entire valley. Mips are built once.
        internal static Texture2D SurfaceGrain()
        {
            const int size = 256;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                name = "Medium · grain", wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear, anisoLevel = 2
            };
            var rng = new System.Random(418);
            var pixels = new Color32[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                byte tone = (byte)rng.Next(256);
                pixels[i] = new Color32(tone, 128, 128, 255);
            }
            // Green stores short, tapered straw strokes. Blue stores tiny chips
            // with a sun-facing edge. Wrap stamps across the tile boundary.
            for (int i = 0; i < 1450; i++)
            {
                int x = rng.Next(size), y = rng.Next(size);
                int length = rng.Next(4, 12);
                float lean = (float)rng.NextDouble() * 1.1f - .28f;
                byte shade = (byte)(rng.Next(2) == 0 ? rng.Next(32, 90) : rng.Next(175, 244));
                for (int j = 0; j < length; j++)
                {
                    int u = x + Mathf.RoundToInt(j * lean);
                    pixels[Index(u, y + j)].g = shade;
                    if (j < length / 3) pixels[Index(u + 1, y + j)].g = shade;
                }
            }
            for (int i = 0; i < 290; i++)
            {
                int x = rng.Next(size), y = rng.Next(size);
                int radius = rng.Next(1, 4);
                for (int v = -radius; v <= radius; v++)
                for (int u = -radius; u <= radius; u++)
                {
                    if (u * u + 2 * v * v > radius * radius) continue;
                    pixels[Index(x + u, y + v)].b = (byte)(u < 0 ? 216 : 48);
                }
            }
            int Index(int x, int y) => (y & (size - 1)) * size + (x & (size - 1));
            BakeRockFaces(pixels, size);
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        // Pack a tiling fracture pattern into the unused alpha channel. Nine
        // neighbour comparisons per texel at load time, one lookup per rock layer.
        static void BakeRockFaces(Color32[] pixels, int size)
        {
            const int cells = 8;
            var seeds = new Vector3[cells * cells];
            var rng = new System.Random(842);
            for (int i = 0; i < seeds.Length; i++)
                seeds[i] = new Vector3(.14f + .72f * (float)rng.NextDouble(),
                    .14f + .72f * (float)rng.NextDouble(), (float)rng.NextDouble());

            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + .5f) * cells / size, v = (y + .5f) * cells / size;
                float closest = 8f, next = 8f, tone = .5f;
                for (int j = (int)v - 1; j <= (int)v + 1; j++)
                for (int i = (int)u - 1; i <= (int)u + 1; i++)
                {
                    Vector3 seed = seeds[((j + cells) % cells) * cells + (i + cells) % cells];
                    float dx = u - i - seed.x, dy = v - j - seed.y;
                    float d = dx * dx + dy * dy;
                    if (d >= closest) { next = Mathf.Min(next, d); continue; }
                    next = closest;
                    closest = d;
                    tone = .18f + seed.z * .64f + dx * .14f - dy * .08f;
                }
                float bevel = Mathf.Clamp01(1f - (next - closest) * 29f);
                pixels[y * size + x].a = (byte)(255f * Mathf.Clamp01(tone - bevel * .16f));
            }
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (keyboard.f1Key.wasPressedThisFrame)
            {
                freeCamera = !freeCamera;
                var angles = shot.transform.eulerAngles;
                yaw = angles.y;
                pitch = Mathf.DeltaAngle(0, angles.x);
            }
            if (keyboard.rKey.wasPressedThisFrame) { ResetCar(); if (!freeCamera) Follow(true); }
            if (!freeCamera) return;

            if (Mouse.current?.rightButton.isPressed == true)
            {
                var delta = Mouse.current.delta.ReadValue();
                yaw += delta.x * 0.15f;
                pitch = Mathf.Clamp(pitch - delta.y * 0.15f, -85f, 85f);
            }
            shot.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
            float speed = keyboard.leftShiftKey.isPressed ? 65f : 19f;
            Vector3 movement = shot.transform.forward * Axis(Key.W, Key.S, Key.UpArrow, Key.DownArrow) +
                shot.transform.right * Axis(Key.D, Key.A, Key.RightArrow, Key.LeftArrow) +
                Vector3.up * Axis(Key.E, Key.Q, Key.E, Key.Q);
            shot.transform.position += movement.normalized * (speed * Time.unscaledDeltaTime);
        }

        void LateUpdate()
        {
            if (!freeCamera) Follow(false);
        }

        void Follow(bool immediate)
        {
            var car = vehicle.transform;
            Vector3 forward = Vector3.ProjectOnPlane(car.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.1f) forward = Vector3.forward;
            Vector3 desired = car.position - forward * 7.4f + Vector3.up * 3.36f;
            float response = immediate ? 1f : 1f - Mathf.Exp(-8f * Time.deltaTime);
            shot.transform.position = Vector3.Lerp(shot.transform.position, desired, response);
            // Keep the near car in the bottom third and leave the skyline above it.
            shot.transform.rotation = Quaternion.Slerp(shot.transform.rotation,
                Quaternion.LookRotation(forward + Vector3.down * 0.189f), response);
        }

        void ResetCar()
        {
            var origin = new Vector3(0f, GroundHeight(0f, 0f) + 0.65f, 0f);
            vehicle.transform.SetPositionAndRotation(origin, Quaternion.identity);
            var body = vehicle.GetComponent<Rigidbody>();
            body.position = origin;
            body.rotation = Quaternion.identity;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }

        static float Axis(Key positive, Key negative, Key alternatePositive, Key alternateNegative)
        {
            var keys = Keyboard.current;
            if (keys == null) return 0f;
            return (keys[positive].isPressed || keys[alternatePositive].isPressed ? 1f : 0f) -
                (keys[negative].isPressed || keys[alternateNegative].isPressed ? 1f : 0f);
        }

        void MakeLighting()
        {
            var sun = Node("Позднее солнце", transform).gameObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.LookRotation(new Vector3(0.83f, -0.77f, 0.21f));
            sun.color = new Color(1f, 0.89f, 0.77f);
            sun.intensity = 1.48f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.93f;
            sun.shadowBias = 0.035f;
            sun.shadowNormalBias = 0.25f;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.48f, 0.56f, 0.71f);
            RenderSettings.ambientEquatorColor = new Color(0.43f, 0.46f, 0.54f);
            RenderSettings.ambientGroundColor = new Color(0.28f, 0.23f, 0.18f);
            RenderSettings.reflectionIntensity = 0f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.00048f;
            RenderSettings.fogColor = new Color(0.54f, 0.68f, 0.83f);

            var sky = Own(new Material(skyShader));
            sky.SetFloat("_HorizonSharpness", 3.8f);
            sky.SetFloat("_SunGlow", 0.14f);
            RenderSettings.skybox = sky;
            SaveShaderGlobal("_JR_AtmoFar", new Color(0.51f, 0.82f, 1.38f));
            SaveShaderGlobal("_JR_AtmoZenith", new Color(0.10f, 0.31f, 1.08f));
            SaveShaderGlobal("_JR_AtmoSun", new Color(1f, 0.86f, 0.68f, 0.12f));
            Vector3 direction = -sun.transform.forward;
            SaveShaderGlobal("_JR_AtmoSunDir", new Vector4(direction.x, direction.y, direction.z, 1f));
            SaveShaderGlobal("_JR_AtmoNear", new Color(0.58f, 0.66f, 0.77f));
            // Alpine Medium already applies distance haze. Keep the sky globals
            // but prevent the project's fullscreen pass from adding it twice.
            SaveShaderGlobal("_JR_AtmoDist", new Vector4(90f, 1020f, 0f, 0f));
            SaveShaderGlobal("_JR_AtmoHeight", new Vector4(12f, 0.0017f, 0.32f, 0f));
            SaveShaderGlobal("_JR_AtmoNight", Vector4.zero);

            var cam = Node("Камера эталона", transform).gameObject;
            cam.tag = "MainCamera";
            shot = cam.AddComponent<Camera>();
            shot.fieldOfView = 48f;
            shot.nearClipPlane = 0.08f;
            shot.farClipPlane = 5200f;
            shot.clearFlags = CameraClearFlags.Skybox;
            var cameraData = shot.GetUniversalAdditionalCameraData();
            cameraData.renderPostProcessing = true;
            cameraData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
            cameraData.requiresDepthTexture = true;
            cam.AddComponent<AudioListener>();

            var volume = Node("Мягкая цветокоррекция", transform).gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 25f;
            var profile = Own(ScriptableObject.CreateInstance<VolumeProfile>());
            profile.Add<Tonemapping>().mode.Override(TonemappingMode.Neutral);
            var color = profile.Add<ColorAdjustments>();
            color.contrast.Override(9f);
            color.saturation.Override(3f);
            color.postExposure.Override(0.09f);
            volume.sharedProfile = profile;
        }

        readonly Dictionary<string, Vector4> previousGlobals = new();
        void SaveShaderGlobal(string key, Vector4 value)
        {
            previousGlobals[key] = Shader.GetGlobalVector(key);
            Shader.SetGlobalVector(key, value);
        }

        void OnDestroy()
        {
            foreach (var (key, value) in previousGlobals) Shader.SetGlobalVector(key, value);
            foreach (var asset in owned) Destroy(asset);
        }

        T Own<T>(T asset) where T : Object { owned.Add(asset); return asset; }

        static Transform Node(string label, Transform parent)
        {
            var node = new GameObject(label).transform;
            node.SetParent(parent, false);
            return node;
        }

        // Values match the material modes in AlpineMedium.shader.
        enum Surface { Soil = 1, Firs = 3, Granite = 4, Enamel = 5 }

        Material Alpine(Surface surface)
        {
            var material = Own(new Material(landscape) { name = "Medium · " + surface });
            material.SetVector("_LandscapeSurface", new Vector4((int)surface, 0f, 0f, 0f));
            return material;
        }

        Material Matte(Color color, string label)
        {
            var material = Own(new Material(toonShader) { name = label, color = color });
            material.SetFloat("_SpecStrength", 0f);
            material.SetFloat("_RimStrength", 0f);
            material.SetFloat("_RampSoftness", 0.26f);
            material.SetFloat("_AmbientStrength", 0.54f);
            material.SetColor("_ShadowColor", new Color(0.405f, 0.475f, 0.61f));
            return material;
        }

        MeshRenderer MeshNode(string label, Mesh mesh, Material material, bool solid = false)
        {
            var go = Node(label, transform).gameObject;
            go.AddComponent<MeshFilter>().sharedMesh = Own(mesh);
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            if (solid) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            return renderer;
        }
    }
}
