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
        [SerializeField] Shader waterShader;
        [SerializeField] Shader skyShader;
        [SerializeField] Shader toonShader;

        readonly List<Object> owned = new();
        readonly Dictionary<Material, Material> matteCopies = new();
        Camera shot;
        bool freeCamera;
        float yaw, pitch;
        Material landscape, stone, metal;
        const float LakeLevel = 12.0f;

        public float Throttle => freeCamera ? 0f : Axis(Key.W, Key.S, Key.UpArrow, Key.DownArrow);
        public float Steer => freeCamera ? 0f : Axis(Key.D, Key.A, Key.RightArrow, Key.LeftArrow);
        public bool Handbrake => freeCamera || Keyboard.current?.spaceKey.isPressed == true;
        public bool Special => false;

        void Awake()
        {
            landscape = Own(new Material(landscapeShader) { name = "Benchmark · matte landscape" });
            stone = Matte(new Color(0.45f, 0.40f, 0.35f), "Benchmark · stone");
            metal = Matte(new Color(0.32f, 0.23f, 0.16f), "Benchmark · rusted frame");
            MakeLighting();
            BuildLandscape();
            BuildLake();
            BuildRanges();
            BuildCliff();
            BuildVegetation();
            BuildClouds();
            DressVehicle();
            ResetCar();
            vehicle.gameObject.SetActive(true);
            vehicle.SetDriver(this);
            Follow(true);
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
            sun.transform.rotation = Quaternion.LookRotation(new Vector3(0.56f, -0.66f, 0.46f));
            sun.color = new Color(1f, 0.86f, 0.70f);
            sun.intensity = 1.35f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.86f;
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
            sky.SetFloat("_HorizonSharpness", 2.3f);
            sky.SetFloat("_SunGlow", 0.14f);
            RenderSettings.skybox = sky;
            SaveShaderGlobal("_JR_AtmoFar", new Color(0.25f, 0.45f, 0.84f));
            SaveShaderGlobal("_JR_AtmoZenith", new Color(0.07f, 0.26f, 0.72f));
            SaveShaderGlobal("_JR_AtmoSun", new Color(1f, 0.86f, 0.68f, 0.12f));
            Vector3 direction = -sun.transform.forward;
            SaveShaderGlobal("_JR_AtmoSunDir", new Vector4(direction.x, direction.y, direction.z, 1f));
            SaveShaderGlobal("_JR_AtmoNear", new Color(0.58f, 0.66f, 0.77f));
            SaveShaderGlobal("_JR_AtmoDist", new Vector4(115f, 980f, 0.67f, 0f));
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
            cameraData.requiresDepthTexture = true;
            cam.AddComponent<AudioListener>();

            var volume = Node("Мягкая цветокоррекция", transform).gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 25f;
            var profile = Own(ScriptableObject.CreateInstance<VolumeProfile>());
            profile.Add<Tonemapping>().mode.Override(TonemappingMode.Neutral);
            var color = profile.Add<ColorAdjustments>();
            color.contrast.Override(2f);
            color.saturation.Override(-1.5f);
            color.postExposure.Override(0.05f);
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

        Material Matte(Color color, string label)
        {
            var material = Own(new Material(toonShader) { name = label, color = color });
            material.SetFloat("_SpecStrength", 0f);
            material.SetFloat("_RimStrength", 0f);
            material.SetColor("_ShadowColor", new Color(0.48f, 0.53f, 0.66f));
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
