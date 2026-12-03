using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    sealed class OpenWorldRailway : MonoBehaviour
    {
        const float Speed = 24f;
        const float Spacing = 5.2f;
        const float Scale = 2.6f;
        IslandLayout _Layout;
        float LoopLength => _Layout.RailLength;
        IReadOnlyList<float> _Crossings;
        readonly List<Rigidbody> _Cars = new(5);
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

        public void SetNetworkAnchor(float distance, double serverTime)
        {
            _NetworkDistance = distance;
            _NetworkEpoch = serverTime;
            if (_HasNetworkPose) return;
            _HasNetworkPose = true;
            for (int i = 0; i < _Cars.Count; i++)
            {
                float along = distance - Spacing * i;
                _Cars[i].transform.SetPositionAndRotation(Pose(along), Rotation(along));
                _Cars[i].gameObject.SetActive(true);
            }
        }

        public void Build(OpenWorldIsland island, OpenWorldSave world)
        {
            _Layout = island.Layout;
            Distance = Mathf.Repeat(world.TrainDistance, LoopLength);
            _Crossings = _Layout.Natural
                ? _Layout.RailCrossings
                : new[] { 0f, LoopLength * 0.25f, LoopLength * 0.5f, LoopLength * 0.75f };
            _Signals = new Renderer[_Crossings.Count * 2];
            _Warnings = new AudioSource[_Crossings.Count];
            var sleeper = island.MaterialFor(new Color(0.39f, 0.28f, 0.20f));
            var steel = island.MaterialFor(new Color(0.61f, 0.65f, 0.65f));
            BuildTrack(island, 0f, 1.15f, 0.075f, sleeper, "Основание железной дороги");
            BuildTrack(island, -0.64f, 0.08f, 0.15f, steel, "Внутренний рельс");
            BuildTrack(island, 0.64f, 0.08f, 0.15f, steel, "Внешний рельс");

            BuildTunnel(island, sleeper);

            _SignalOn = island.MaterialFor(new Color(1f, 0.12f, 0.04f));
            _SignalOff = island.MaterialFor(new Color(0.30f, 0.16f, 0.10f));
            _WarningSound = CreateWarning();
            _TrainSound = CreateTrainSound();
            for (int i = 0; i < _Crossings.Count; i++)
            {
                float distance = _Crossings[i];
                Vector3 crossing = Pose(distance);
                Quaternion rotation = Rotation(distance);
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
            for (int i = 0; i < 5; i++)
            {
                var model = Resources.Load<GameObject>(i == 0 ? "Railway/train-locomotive-a" : "Railway/train-carriage-coal");
                if (model == null) break;
                float distance = Distance - i * Spacing;
                var car = Instantiate(model, transform);
                car.SetActive(false);
                car.name = i == 0 ? "Тепловоз" : $"Вагон {i}";
                car.transform.SetPositionAndRotation(Pose(distance), Rotation(distance));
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
                OpenWorldIdentity.Assign(car, OpenWorldIdentity.PlacementId(world, $"rail/car/{i}"));
                _Cars.Add(body);
                if (i == 0)
                {
                    _TrainAudio = car.AddComponent<AudioSource>();
                    _TrainAudio.clip = _TrainSound;
                    _TrainAudio.loop = true;
                    _TrainAudio.spatialBlend = 1f;
                    _TrainAudio.rolloffMode = AudioRolloffMode.Linear;
                    _TrainAudio.minDistance = 7f;
                    _TrainAudio.maxDistance = 95f;
                    _TrainAudio.dopplerLevel = 0.25f;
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

        void FixedUpdate()
        {
            if (_Cars.Count == 0) return;
            if (Authority.IsAuthority)
                Distance = Mathf.Repeat(Distance + Speed * Time.fixedDeltaTime, LoopLength);
            else
            {
                var network = Unity.Netcode.NetworkManager.Singleton;
                if (!_HasNetworkPose || network == null || !network.IsListening) return;
                Distance = Mathf.Repeat(_NetworkDistance + (float)(network.ServerTime.Time - _NetworkEpoch) * Speed, LoopLength);
            }
            for (int i = 0; i < _Cars.Count; i++)
            {
                float along = Distance - Spacing * i;
                _Cars[i].MovePosition(Pose(along));
                _Cars[i].MoveRotation(Rotation(along));
            }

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
                float until = Mathf.Repeat(_Crossings[crossing] - Distance, LoopLength);
                bool near = until < Speed * 4f || until > LoopLength - (_Cars.Count * Spacing + 12f);
                Material light = near && signalTick % 2 == 0 ? _SignalOn : _SignalOff;
                _Signals[crossing * 2].sharedMaterial = light;
                _Signals[crossing * 2 + 1].sharedMaterial = light;
                if (near && !_Warnings[crossing].isPlaying) _Warnings[crossing].Play();
                else if (!near && _Warnings[crossing].isPlaying) _Warnings[crossing].Stop();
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
