using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JunkRace
{
    enum YardAction : byte { Hitch, Load, Unload, Withdraw }

    sealed class OpenWorldYard : MonoBehaviour
    {
        const float InteractionRange = 4f;
        const int Capacity = 8;
        Vector3 _YardOrigin;
        OpenWorldIsland _Island;
        UiText _DiscoveryText;
        CanvasGroup _DiscoveryCard;
        Sequence _DiscoveryToast;
        int _DiscoveredYards;
        readonly Vector3[] _DiscoveryTargets = new Vector3[4];
        readonly RaycastHit[] _DiscoveryHits = new RaycastHit[12];
        Vector3 Depot => _YardOrigin + new Vector3(15f, 0f, -39f);
        readonly Dictionary<string, Part> _Parts = new();
        readonly Dictionary<string, Part> _BaseTemplates = new();
        readonly Dictionary<string, int> _RestockSerial = new();
        readonly List<Part> _Cargo = new();
        readonly List<Part> _Storage = new();
        OpenWorldSave _World;
        Rigidbody _Trailer;
        ConfigurableJoint _Hitch;
        static readonly Vector3 TrailerHitchAnchor = new Vector3(0f, -0.13f, 1.53f);
        UiPainter _Hud;
        readonly YardHudViewModel _ViewModel = new();
        UiText _Hint;
        InputAction _HitchInput, _LoadInput, _UnloadInput, _WithdrawInput;
        public event Action Changed;
        public event Action<YardAction> ActionRequested;
        public Vector3 TrailerPosition => _Trailer.position;
        public Quaternion TrailerRotation => _Trailer.rotation;
        public bool IsHitchAttached => _Hitch != null;

        public void Build(OpenWorldIsland island, OpenWorldSave world, Transform yard)
        {
            _World = world;
            _YardOrigin = island.Layout.MainYardOrigin;
            _Island = island;
            _DiscoveredYards = PlayerPrefs.GetInt(DiscoveryKey, 0);
            for (int i = 0; i < _DiscoveryTargets.Length; i++)
                _DiscoveryTargets[i] = island.GroundPoint(island.Layout.RegionalYard(i)) + Vector3.up * 2.6f;
            var parts = yard.GetComponentsInChildren<Part>(true);
            island.DressParts(parts);
            for (int i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                string id = OpenWorldIdentity.PlacementId(world, $"central-yard/part/{i}");
                OpenWorldIdentity.Assign(part.gameObject, id);
                _Parts.Add(id, part);
                part.transform.position = island.KeepPartSpawnOutsideHangar(part.transform.position);
                if (part.TryGetComponent<Rigidbody>(out var body))
                    body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            }

            ScatterStock(island, yard, parts, world.Seed);
            if (world.RestockSerial > 0) _RestockSerial[""] = world.RestockSerial;

            BuildTrailer(island);

            // Пополненные ранее детали (ID со "/restock/") могли быть в гараже или грузе — воссоздаём из шаблона.
            foreach (string id in world.StoredParts ?? new List<string>())
                if (!_Parts.ContainsKey(id)) RecreateRestocked(id);
            foreach (string id in world.TrailerCargo ?? new List<string>())
                if (!_Parts.ContainsKey(id)) RecreateRestocked(id);

            foreach (string id in world.StoredParts ?? new List<string>())
            {
                if (!_Parts.TryGetValue(id, out var part) || _Storage.Contains(part)) continue;
                SetStored(part, true);
                part.gameObject.SetActive(false);
                _Storage.Add(part);
            }
            foreach (string id in world.TrailerCargo ?? new List<string>())
                if (_Parts.TryGetValue(id, out var part) && !_Storage.Contains(part) && !_Cargo.Contains(part)
                    && UsedCapacity() + Units(part) <= Capacity)
                    LoadPart(part);
            if (Authority.IsAuthority) RestoreVehicles();
            else
            {
                _Trailer.isKinematic = true;
                foreach (var wheel in _Trailer.GetComponentsInChildren<WheelCollider>()) wheel.enabled = false;
            }
            _HitchInput = Bind("<Keyboard>/t", YardAction.Hitch);
            _LoadInput = Bind("<Keyboard>/y", YardAction.Load);
            _UnloadInput = Bind("<Keyboard>/u", YardAction.Unload);
            _WithdrawInput = Bind("<Keyboard>/i", YardAction.Withdraw);
            var hud = Ui.Canvas("Прицеп и гараж", 4, transform);
            var prompt = Ui.Node("Действия", hud);
            prompt.anchorMin = prompt.anchorMax = new Vector2(0.035f, 0.095f);
            prompt.pivot = new Vector2(0f, 0.5f);
            prompt.sizeDelta = new Vector2(810f, 72f);
            Ui.Column(prompt, 2f);
            _Hint = Ui.Label(prompt, "", 21, Ui.Cream, false, shadow: true);
            var card = Ui.Node("Новая свалка", hud);
            card.anchorMin = new Vector2(0.35f, 1f);
            card.anchorMax = new Vector2(0.65f, 1f);
            card.pivot = new Vector2(0.5f, 1f);
            card.anchoredPosition = new Vector2(0f, -24f);
            card.sizeDelta = new Vector2(40f, 72f);
            var plate = Ui.Plate(card, Ui.Load("hud/warn_plate"), new RectOffset(145, 145, 35, 35),
                new Color(0.29f, 0.13f, 0.08f));
            plate.pixelsPerUnitMultiplier = 4f;
            _DiscoveryText = Ui.Label(card, "", 29, Ui.Cream, true, TextAnchor.MiddleCenter, shadow: true);
            _DiscoveryText.enableAutoSizing = true;
            _DiscoveryText.fontSizeMin = 8f;
            _DiscoveryText.fontSizeMax = 29f;
            Ui.Stretch(_DiscoveryText.rectTransform, 44f, 10f, 44f, 10f);
            _DiscoveryCard = card.gameObject.AddComponent<CanvasGroup>();
            _DiscoveryCard.blocksRaycasts = false;
            _DiscoveryCard.gameObject.SetActive(false);
            StartCoroutine(RefreshHint());
        }

        void ScatterStock(OpenWorldIsland island, Transform yard, Part[] parts, int seed)
        {
            var random = new System.Random(seed ^ 0x597244);
            var piles = new List<JunkPile>();
            var props = new List<YardProp>();
            foreach (var root in yard.gameObject.scene.GetRootGameObjects())
            {
                piles.AddRange(root.GetComponentsInChildren<JunkPile>());
                props.AddRange(root.GetComponentsInChildren<YardProp>());
            }
            var slots = new List<Vector2>();
            for (int x = -45; x <= 45; x += 5)
            for (int z = -52; z <= 43; z += 5)
            {
                var point = new Vector2(x + ((float)random.NextDouble() - 0.5f) * 4f, z + ((float)random.NextDouble() - 0.5f) * 4f);
                if (Mathf.Abs(point.x) < 9f || !island.Layout.Natural && Mathf.Abs(point.y) < 9f ||
                    new Rect(4f, -52f, 22f, 23f).Contains(point) ||
                    new Rect(-4f, -36f, 20f, 14f).Contains(point) ||
                    island.BlocksStockSpawn(island.Layout.MainYard + point)) continue;
                bool obstructed = false;
                foreach (var prop in props)
                {
                    Vector3 position = prop.transform.position - _YardOrigin;
                    float clearance = Mathf.Max(1f, prop.Radius) + 1.2f;
                    obstructed |= (point - new Vector2(position.x, position.z)).sqrMagnitude < clearance * clearance;
                }
                if (!obstructed) slots.Add(point);
            }
            for (int i = slots.Count - 1; i > 0; i--)
            {
                int other = random.Next(i + 1);
                (slots[i], slots[other]) = (slots[other], slots[i]);
            }

            // Чередуем части двора, чтобы случайный выбор не собрал все кучи с одной стороны.
            int Quadrant(Vector2 point) => (point.x < 0f ? 0 : 1) + (point.y < 0f ? 0 : 2);
            var pileCounts = new int[4];
            foreach (var pile in piles)
            {
                pile.ClearStash();
                int best = -1;
                for (int i = 0; i < slots.Count; i++)
                {
                    if (best < 0 || pileCounts[Quadrant(slots[i])] < pileCounts[Quadrant(slots[best])])
                        best = i;
                }
                if (best < 0) continue;
                Vector2 at = slots[best];
                pileCounts[Quadrant(at)]++;
                float y = island.Layout.MainYard == Vector2.zero
                    ? pile.transform.position.y : island.GroundPoint(island.Layout.MainYard + at).y;
                pile.transform.position = new Vector3(_YardOrigin.x + at.x, y, _YardOrigin.z + at.y);
                slots.RemoveAll(point => (point - at).sqrMagnitude < 9f * 9f);
            }

            var models = new List<List<Part>>();
            var byName = new Dictionary<string, List<Part>>();
            foreach (var part in parts)
            {
                if (!part.gameObject.activeInHierarchy || !YardShuffle.IsLoose(part)) continue;
                if (!byName.TryGetValue(part.DisplayName, out var copies))
                {
                    copies = new List<Part>();
                    byName.Add(part.DisplayName, copies);
                    models.Add(copies);
                }
                copies.Add(part);
                if (RegionalBiome(part) == RaceBiome.Random && !_BaseTemplates.ContainsKey(part.DisplayName))
                    _BaseTemplates.Add(part.DisplayName, part);
            }

            var regionalPiles = island.BuildRegionalYards(piles);
            var stock = new[] { new List<Part>(), new List<Part>(), new List<Part>(), new List<Part>(), new List<Part>() };
            var reserve = new List<Part>();
            var network = Unity.Netcode.NetworkManager.Singleton;
            int capacity = network != null && network.IsListening ? GameSession.CoopMaxPlayers : 1;
            foreach (var copies in models)
            {
                int region = island.Layout.YardIndexForBiome(RegionalBiome(copies[0]));
                int count = Mathf.Min(copies.Count, random.Next(1, 3));
                for (int i = 0; i < copies.Count; i++)
                {
                    if (i < count) stock[region + 1].Add(copies[i]);
                    else if (region < 0) reserve.Add(copies[i]);
                }
            }

            void EnsureCapacity(Predicate<Part> matches, int minimum)
            {
                int count = stock[0].FindAll(matches).Count;
                while (count < minimum)
                {
                    int best = -1, copies = int.MaxValue;
                    for (int i = 0; i < reserve.Count; i++)
                    {
                        if (!matches(reserve[i])) continue;
                        int existing = 0;
                        foreach (var part in stock[0])
                            if (part.DisplayName == reserve[i].DisplayName) existing++;
                        if (existing >= copies) continue;
                        copies = existing;
                        best = i;
                    }
                    if (best < 0) break;
                    stock[0].Add(reserve[best]);
                    reserve.RemoveAt(best);
                    count++;
                }
            }

            EnsureCapacity(p => p is ChassisFrame, capacity);
            EnsureCapacity(p => p is not ChassisFrame && p.TryGetComponent<Vehicle>(out _), capacity);
            EnsureCapacity(p => p is WheelPart, capacity * 4);
            EnsureCapacity(p => p is EnginePart, capacity);
            EnsureCapacity(p => p is SteeringPart, capacity);
            EnsureCapacity(p => p is SeatPart, capacity);

            for (int zone = 1; zone < stock.Length; zone++)
            {
                while (stock[zone].Count < 5 && reserve.Count > 0)
                {
                    int index = random.Next(reserve.Count);
                    int attempts = 0;
                    while (stock[zone].FindAll(p => p.DisplayName == reserve[index].DisplayName).Count >= 2 &&
                           ++attempts < reserve.Count)
                        index = (index + 1) % reserve.Count;
                    if (attempts >= reserve.Count) break;
                    stock[zone].Add(reserve[index]);
                    reserve.RemoveAt(index);
                }
            }

            var startingKit = new HashSet<Part>();
            void KeepLoose(Predicate<Part> matches, int count)
            {
                foreach (var part in stock[0])
                    if (matches(part) && startingKit.Add(part) && --count == 0) break;
            }
            KeepLoose(p => p is ChassisFrame, 1);
            KeepLoose(p => p is not ChassisFrame && p.TryGetComponent<Vehicle>(out _), 1);
            KeepLoose(p => p is WheelPart, 4);
            KeepLoose(p => p is EnginePart, 1);
            KeepLoose(p => p is SteeringPart, 1);
            KeepLoose(p => p is SeatPart, 1);

            var deployed = new HashSet<Part>();
            int total = 0;
            for (int region = 0; region < stock.Length; region++) total += stock[region].Count;
            int stashTarget = Mathf.RoundToInt(total * 0.4f);
            for (int zone = stock.Length - 1; zone >= 0; zone--)
            {
                var batch = stock[zone];
                for (int i = batch.Count - 1; i > 0; i--)
                {
                    int j = random.Next(i + 1);
                    (batch[i], batch[j]) = (batch[j], batch[i]);
                }
                if (zone == 0)
                {
                    var kit = batch.FindAll(p => startingKit.Contains(p));
                    batch.RemoveAll(p => startingKit.Contains(p));
                    batch.AddRange(kit);
                }
                var containers = zone == 0 ? piles : regionalPiles[zone - 1];
                int hidden = containers.Count == 0 ? 0 : zone == 0
                    ? Mathf.Clamp(stashTarget, 0, batch.Count - startingKit.Count)
                    : Mathf.Min(batch.Count - 1, Mathf.RoundToInt(batch.Count * 0.4f));
                hidden = Mathf.Max(0, hidden);
                stashTarget -= hidden;
                for (int i = 0; i < batch.Count; i++)
                {
                    var part = batch[i];
                    deployed.Add(part);
                    if (i < hidden) { containers[i % containers.Count].Stash(part); continue; }
                    int slot = i - hidden;
                    Vector2 at = zone == 0 && slots.Count > 0
                        ? island.Layout.MainYard + slots[slots.Count - 1]
                        : zone == 0
                            ? island.Layout.MainYard + new Vector2(-18f + slot % 5 * 4f, -14f + slot / 5 * 4f)
                            : island.RegionalStockPoint(zone - 1, slot);
                    if (zone == 0 && slots.Count > 0) slots.RemoveAt(slots.Count - 1);
                    var rotation = Quaternion.Euler(0f, random.Next(360), 0f);
                    if (part is not ChassisFrame && !part.TryGetComponent<Vehicle>(out _))
                    {
                        int tilt = (random.Next(2) == 0 ? -1 : 1) * random.Next(82, 101);
                        rotation *= part is WheelPart or ArmorPart ? Quaternion.Euler(0f, 0f, tilt) : Quaternion.Euler(tilt, 0f, 0f);
                    }
                    PutStock(part, island.GroundPoint(at), rotation);
                }
            }

            foreach (var copies in models)
            foreach (var part in copies)
            {
                if (deployed.Contains(part)) continue;
                part.Hide(Depot + Vector3.down * 50f);
                part.gameObject.SetActive(false);
            }
            Physics.SyncTransforms();
        }

        static RaceBiome RegionalBiome(Part part) => part.DisplayName switch
        {
            "Доска для сёрфинга" or "Велосипедное колесо" => RaceBiome.Desert,
            "Строительный ковш" or "Люк" or "Электромотор" => RaceBiome.Mountains,
            "Рыбацкая лодка" or "Мотор от стиралки" => RaceBiome.Snow,
            _ => RaceBiome.Random,
        };

        static void PutStock(Part part, Vector3 ground, Quaternion rotation)
        {
            if (part.IsHidden) part.Reveal(ground, rotation, Vector3.zero);
            part.transform.SetPositionAndRotation(ground, rotation);
            float lowest = float.PositiveInfinity;
            foreach (var renderer in part.GetComponentsInChildren<MeshRenderer>())
                lowest = Mathf.Min(lowest, renderer.bounds.min.y);
            Vector3 position = ground;
            position.y += float.IsPositiveInfinity(lowest) ? 0.3f : ground.y - lowest + 0.045f;
            part.transform.position = position;
            if (part.TryGetComponent<Rigidbody>(out var body))
            {
                body.position = position;
                body.rotation = rotation;
            }
        }

        void RestoreVehicles()
        {
            foreach (var saved in _World.Vehicles ?? new List<OpenWorldVehicleSave>())
            {
                if (saved == null || string.IsNullOrEmpty(saved.FrameId) || string.IsNullOrEmpty(saved.BodyId) ||
                    !_Parts.TryGetValue(saved.FrameId, out var root) || root is not ChassisFrame frame ||
                    !_Parts.TryGetValue(saved.BodyId, out var hull) || IsStored(root) || IsStored(hull)) continue;

                var config = frame.ConfigFor(hull);
                if (config == null) continue;
                root.gameObject.SetActive(true);
                hull.gameObject.SetActive(true);
                if (root.IsHidden) root.Reveal(saved.Position, saved.Rotation, Vector3.zero);
                Vector3 position = saved.Position;
                var hullPosition = position + saved.Rotation * config.bodyOffset;
                if (hull.IsHidden) hull.Reveal(hullPosition, saved.Rotation, Vector3.zero);
                else hull.transform.SetPositionAndRotation(hullPosition, saved.Rotation);
                frame.transform.SetPositionAndRotation(position, saved.Rotation);
                if (!frame.TryInstall(hull, frame.Vehicle)) continue;
                // PrepareInstall uses yaw for normal hand assembly. A saved car may be on a slope.
                frame.transform.SetPositionAndRotation(position, saved.Rotation);

                foreach (var mount in saved.Mounts ?? new List<OpenWorldMountSave>())
                {
                    if (mount == null || string.IsNullOrEmpty(mount.PartId) || string.IsNullOrEmpty(mount.OwnerId) ||
                        !_Parts.TryGetValue(mount.PartId, out var part) || IsStored(part) ||
                        !_Parts.TryGetValue(mount.OwnerId, out var owner) || owner.Vehicle != frame.Vehicle) continue;
                    foreach (var point in owner.Points)
                    {
                        if (point == null || !point.gameObject.activeSelf || point.name != mount.SlotName) continue;
                        part.gameObject.SetActive(true);
                        if (part.IsHidden) part.Reveal(point.transform.position, point.transform.rotation, Vector3.zero);
                        frame.Vehicle.Attach(part, point);
                        break;
                    }
                }
            }

            if (!string.IsNullOrEmpty(_World.TowVehicleId) && _Parts.TryGetValue(_World.TowVehicleId, out var towRoot)
                && towRoot is ChassisFrame towFrame && towFrame.IsConfigured)
                ToggleHitch(towFrame.Vehicle);
        }

        bool IsStored(Part part) => _Storage.Contains(part) || _Cargo.Contains(part);

        void BuildTrailer(OpenWorldIsland island)
        {
            var wood = island.MaterialFor(new Color(0.47f, 0.32f, 0.16f));
            var rubber = island.MaterialFor(new Color(0.12f, 0.12f, 0.13f));
            var root = new GameObject("Прицеп");
            root.transform.SetParent(transform);
            root.transform.SetPositionAndRotation(
                _World.HasTrailerPose ? _World.TrailerPosition : Depot + new Vector3(-5f, 0.62f, 0f),
                _World.HasTrailerPose ? _World.TrailerRotation : Quaternion.identity);
            _Trailer = root.AddComponent<Rigidbody>();
            _Trailer.mass = 35f;
            _Trailer.interpolation = RigidbodyInterpolation.Interpolate;
            _Trailer.linearDamping = 0.22f;
            _Trailer.angularDamping = 1.4f;
            bool imported = island.PlaceHaulingCart(root.transform);
            void Piece(string label, Vector3 offset, Vector3 size)
            {
                var piece = TrailerPiece(island, label, offset, size, wood);
                if (imported) piece.GetComponent<Renderer>().enabled = false;
            }
            Piece("Поддон", new Vector3(0f, -0.085f, 0f), new Vector3(1.18f, 0.08f, 1.5f));
            Piece("Дышло", new Vector3(0f, -0.13f, 1.11f), new Vector3(0.13f, 0.10f, 0.95f));
            for (int side = -1; side <= 1; side += 2)
            {
                Piece("Борт", new Vector3(side * 0.62f, 0.10f, 0f), new Vector3(0.10f, 0.41f, 1.58f));
                Piece("Торец", new Vector3(0f, 0.10f, side * 0.765f), new Vector3(1.20f, 0.41f, 0.09f));
            }
            for (int i = -1; i <= 1; i += 2)
            {
                var wheel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                wheel.name = "Колесо прицепа";
                wheel.transform.SetParent(root.transform, false);
                wheel.transform.localPosition = new Vector3(i * 0.785f, -0.23f, -0.21f);
                wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                wheel.transform.localScale = new Vector3(0.67f, 0.12f, 0.67f);
                wheel.GetComponent<Renderer>().sharedMaterial = rubber;
                wheel.GetComponent<Renderer>().enabled = !imported;
                var visualCollider = wheel.GetComponent<Collider>();
                visualCollider.enabled = false;
                Destroy(visualCollider);
                var wheelBase = new GameObject("Подвеска");
                wheelBase.transform.SetParent(root.transform, false);
                wheelBase.transform.localPosition = wheel.transform.localPosition + Vector3.up * 0.16f;
                var suspension = wheelBase.AddComponent<WheelCollider>();
                suspension.radius = 0.32f;
                suspension.suspensionDistance = 0.18f;
                suspension.suspensionSpring = new JointSpring { spring = 4300f, damper = 650f, targetPosition = 0.5f };
            }
            OpenWorldIdentity.Assign(root, OpenWorldIdentity.PlacementId(_World, "central-yard/trailer"));
        }

        Transform TrailerPiece(OpenWorldIsland island, string label, Vector3 offset, Vector3 size, Material material)
        {
            var item = island.MakeBox(label, Vector3.zero, size, material).transform;
            item.SetParent(_Trailer.transform, false);
            item.localPosition = offset;
            return item;
        }

        InputAction Bind(string binding, YardAction action)
        {
            var input = new InputAction(binding: binding, type: InputActionType.Button);
            input.performed += _ =>
            {
                if (OpenWorldEntry.MenuOpen || World.Local == null) return;
                if (Authority.IsAuthority) ApplyRequest(action, World.Local);
                else ActionRequested?.Invoke(action);
            };
            input.Enable();
            return input;
        }

        public void ApplyRequest(YardAction action, IAvatar avatar)
        {
            if (!Authority.IsAuthority || avatar is not Component participant) return;
            if (action == YardAction.Hitch) { ToggleHitch(avatar.Driving); return; }
            if (avatar.Driving != null || avatar.Seat != null) return;
            Vector3 position = participant.transform.position;
            if (action == YardAction.Load && Near(position, _Trailer.position)) TryLoad(avatar);
            if (!Near(position, Depot)) return;
            if (action == YardAction.Unload) Unload();
            else if (action == YardAction.Withdraw && avatar.Held == null) Withdraw();
        }

        public void ApplyTrailerPose(Vector3 position, Quaternion rotation)
        {
            _Trailer.MovePosition(position);
            _Trailer.MoveRotation(rotation);
        }

        public void CopyCargo(out List<string> stored, out List<string> cargo)
        {
            stored = Ids(_Storage);
            cargo = Ids(_Cargo);
        }

        public void ApplyCargo(List<string> stored, List<string> cargo)
        {
            var old = new List<Part>(_Storage);
            old.AddRange(_Cargo);
            SetPartsAvailable(old, stored, cargo);
            _Cargo.Clear();
            _Storage.Clear();
            _Trailer.mass = 35f;
            if (stored != null)
                foreach (string id in stored)
                    if (_Parts.TryGetValue(id, out var part))
                    {
                        SetStored(part, true);
                        part.gameObject.SetActive(false);
                        _Storage.Add(part);
                    }
            if (cargo != null)
                foreach (string id in cargo)
                    if (_Parts.TryGetValue(id, out var part) && !_Storage.Contains(part))
                    {
                        foreach (var avatar in World.All())
                            if (avatar.Held == part) { World.ApplyRelease(avatar, Vector3.zero); break; }
                        SetStored(part, true);
                        part.gameObject.SetActive(true);
                        LoadPart(part);
                    }
        }

        void SetPartsAvailable(List<Part> old, List<string> stored, List<string> cargo)
        {
            foreach (var part in old)
            {
                string id = part.GetComponent<OpenWorldIdentity>().Id;
                if (stored?.Contains(id) == true || cargo?.Contains(id) == true) continue;
                ReleaseStoredPart(part);
            }
        }

        static void SetStored(Part part, bool stored) => part.GetComponent<OpenWorldIdentity>().InStorage = stored;

        void OnDestroy()
        {
            _DiscoveryToast?.Kill();
            _HitchInput?.Dispose();
            _LoadInput?.Dispose();
            _UnloadInput?.Dispose();
            _WithdrawInput?.Dispose();
        }

        void ToggleHitch(Vehicle vehicle)
        {
            if (vehicle == null || vehicle.Body.linearVelocity.sqrMagnitude > 4f) return;
            if (_Hitch != null)
            {
                if (_Hitch.connectedBody != vehicle.Body) return;
                _Hitch.connectedBody = null;
                Destroy(_Hitch);
                _Hitch = null;
                SetStatus("Прицеп отцеплен");
                Changed?.Invoke();
                return;
            }

            Vector3 trailerHitch = _Trailer.transform.TransformPoint(TrailerHitchAnchor);
            Vector3 carHitch = vehicle.transform.TransformPoint(0f, 0f, -1.35f);
            if ((trailerHitch - carHitch).sqrMagnitude > 2.25f) return;
            _Hitch = _Trailer.gameObject.AddComponent<ConfigurableJoint>();
            _Hitch.connectedBody = vehicle.Body;
            _Hitch.autoConfigureConnectedAnchor = false;
            _Hitch.anchor = TrailerHitchAnchor;
            _Hitch.connectedAnchor = new Vector3(0f, 0f, -1.35f);
            _Hitch.xMotion = _Hitch.yMotion = _Hitch.zMotion = ConfigurableJointMotion.Locked;
            _Hitch.angularXMotion = _Hitch.angularYMotion = _Hitch.angularZMotion = ConfigurableJointMotion.Free;
            SetStatus("Прицеп сцеплен");
            Changed?.Invoke();
        }

        void TryLoad(IAvatar player)
        {
            var part = player.Held;
            if (part == null || !part.TryGetComponent<OpenWorldIdentity>(out _) ||
                (part.Vehicle != null && part.Vehicle.RootPart != part)) return;
            if (part.Vehicle != null && !EmptyHull(part))
            {
                SetStatus("Сначала снимите детали с корпуса");
                return;
            }
            if (UsedCapacity() + Units(part) > Capacity)
            {
                SetStatus("Прицеп заполнен");
                return;
            }
            World.ServerRelease(player.ClientId, null, Vector3.zero);
            LoadPart(part);
            SetStatus($"Груз: {UsedCapacity()} / {Capacity}");
            Changed?.Invoke();
        }

        static bool EmptyHull(Part part)
        {
            if (part is ChassisFrame) return false;
            foreach (var point in part.Points)
                if (point != null && point.Occupied) return false;
            return true;
        }

        void LoadPart(Part part)
        {
            if (part.IsHidden) part.Reveal(_Trailer.position, Quaternion.identity, Vector3.zero);
            part.transform.SetParent(_Trailer.transform, true);
            part.transform.localPosition = new Vector3((_Cargo.Count % 2 - 0.5f) * 0.65f, 0.40f + _Cargo.Count / 4 * 0.4f, (_Cargo.Count % 4 / 2 - 0.5f) * 0.72f);
            part.transform.localRotation = Quaternion.identity;
            if (part.TryGetComponent(out Rigidbody body))
            {
                if (!body.isKinematic)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
                body.isKinematic = true;
            }
            if (part.TryGetComponent(out Vehicle vehicle)) vehicle.enabled = false;
            part.SetCollidersEnabled(false);
            SetStored(part, true);
            _Cargo.Add(part);
            _Trailer.mass += part.Mass;
        }

        void Unload()
        {
            if (!Near(_Trailer.position, Depot) || _Trailer.linearVelocity.sqrMagnitude > 0.25f || _Cargo.Count == 0) return;
            foreach (var part in _Cargo)
            {
                _Storage.Add(part);
                part.gameObject.SetActive(false);
                _Trailer.mass -= part.Mass;
            }
            _Cargo.Clear();
            SetStatus($"В гараже: {_Storage.Count}");
            Changed?.Invoke();
        }

        void Withdraw()
        {
            if (_Storage.Count == 0) return;
            var part = _Storage[^1];
            _Storage.RemoveAt(_Storage.Count - 1);
            ReleaseStoredPart(part);
            SetStatus($"Выдано: {part.DisplayName}");
            Changed?.Invoke();

        }

        Vector3 RestockPoint(int serial) =>
            Depot + new Vector3((serial % 5 - 2f) * 1.4f, 1.1f, 2.2f + (serial / 5 % 3) * 1.3f);

        /// <summary>Воссоздать пополненную деталь из шаблона по её ID (сохранение → новый запуск).</summary>
        void RecreateRestocked(string id)
        {
            const string marker = "/restock/";
            int at = id.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return;
            int slash = id.IndexOf('/', at + marker.Length);
            string name = slash > at ? id.Substring(at + marker.Length, slash - at - marker.Length) : id.Substring(at + marker.Length);
            if (!_BaseTemplates.TryGetValue(name, out var template) || template == null) return;

            var clone = Instantiate(template.gameObject, transform);
            clone.name = template.name;
            OpenWorldIdentity.Reassign(clone, id);
            var part = clone.GetComponent<Part>();
            if (part == null) { Destroy(clone); return; }
            _Parts[id] = part;
            Vector3 position = RestockPoint((int)((uint)id.GetHashCode() % int.MaxValue));
            part.Hide(position);
            part.Reveal(position, Quaternion.identity, Vector3.zero);
        }

        void ReleaseStoredPart(Part part)
        {
            SetStored(part, false);
            part.transform.SetParent(transform, true);
            part.transform.SetPositionAndRotation(Depot + new Vector3(0f, 1f, 1.3f), Quaternion.identity);
            part.gameObject.SetActive(true);
            part.SetCollidersEnabled(true);
            if (part.TryGetComponent(out Rigidbody body)) body.isKinematic = !Authority.IsAuthority;
            if (part.TryGetComponent(out Vehicle vehicle)) vehicle.enabled = true;
        }

        List<OpenWorldVehicleSave> CaptureVehicles()
        {
            var vehicles = new List<OpenWorldVehicleSave>();
            foreach (var vehicle in Vehicle.All)
            {
                if (vehicle.RootPart is not ChassisFrame frame || !frame.IsConfigured ||
                    !frame.TryGetComponent<OpenWorldIdentity>(out var rootId) ||
                    !frame.InstalledBody.TryGetComponent<OpenWorldIdentity>(out var bodyId)) continue;

                var saved = new OpenWorldVehicleSave
                {
                    FrameId = rootId.Id,
                    BodyId = bodyId.Id,
                    Position = vehicle.Body.position,
                    Rotation = vehicle.Body.rotation,
                };
                foreach (var part in vehicle.Parts)
                {
                    if (part == null || part == frame.InstalledBody || part.MountedOn == null ||
                        !part.TryGetComponent<OpenWorldIdentity>(out var partId) ||
                        !part.MountedOn.Owner.TryGetComponent<OpenWorldIdentity>(out var ownerId)) continue;
                    saved.Mounts.Add(new OpenWorldMountSave
                    {
                        PartId = partId.Id,
                        OwnerId = ownerId.Id,
                        SlotName = part.MountedOn.name,
                    });
                }
                vehicles.Add(saved);
            }
            return vehicles;
        }

        public void Capture()
        {
            _World.Vehicles = CaptureVehicles();
            var towBody = _Hitch == null ? null : _Hitch.connectedBody;
            _World.TowVehicleId = towBody != null && towBody.TryGetComponent<OpenWorldIdentity>(out var towId) ? towId.Id : null;
            _World.StoredParts = Ids(_Storage);
            _World.TrailerCargo = Ids(_Cargo);
            _World.RestockSerial = _RestockSerial.TryGetValue("", out int serial) ? serial : 0;
            _World.HasTrailerPose = true;
            _World.TrailerPosition = _Trailer.position;
            _World.TrailerRotation = _Trailer.rotation;
        }

        static List<string> Ids(List<Part> parts)
        {
            var ids = new List<string>(parts.Count);
            foreach (var part in parts)
                if (part != null && part.TryGetComponent<OpenWorldIdentity>(out var identity)) ids.Add(identity.Id);
            return ids;
        }

        int UsedCapacity()
        {
            int units = 0;
            foreach (var part in _Cargo) units += Units(part);
            return units;
        }

        static int Units(Part part) => part.Category == PartCategory.Hull
            ? part.Mass >= 80f ? 8 : part.Mass >= 35f ? 5 : 3
            : part is EnginePart ? 2 : 1;

        static bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude <= InteractionRange * InteractionRange;

        IEnumerator RefreshHint()
        {
            var wait = new WaitForSecondsRealtime(0.25f);
            while (true)
            {
                ObserveDiscovery();
                string text = GetHint();
                if (_Hint.text != text) _Hint.text = text;
                yield return wait;
            }
        }

        string DiscoveryKey => "jr_yards_" + _World.WorldId;

        void ObserveDiscovery()
        {
            if (_DiscoveryCard == null || _DiscoveryToast != null || (_DiscoveredYards & 15) == 15 ||
                GameLoading.Active || OpenWorldEntry.MenuOpen || World.Local is not PlayerController player ||
                player.CameraTransform == null || !player.CameraTransform.TryGetComponent<Camera>(out var view)) return;

            Vector3 eye = player.transform.position + Vector3.up * 0.6f;
            for (int i = 0; i < _DiscoveryTargets.Length; i++)
            {
                if ((_DiscoveredYards & (1 << i)) != 0 || !YardInView(i, player, view, eye)) continue;
                _DiscoveredYards |= 1 << i;
                PlayerPrefs.SetInt(DiscoveryKey, _DiscoveredYards);
                PlayerPrefs.Save();
                ShowDiscovery(i);
                break;
            }
        }

        bool YardInView(int region, PlayerController player, Camera view, Vector3 eye)
        {
            Vector3 target = _DiscoveryTargets[region];
            Vector3 ray = target - eye;
            float distanceSquared = ray.sqrMagnitude;
            if (distanceSquared < 50f * 50f || distanceSquared > 100f * 100f) return false;
            Vector3 screen = view.WorldToViewportPoint(target);
            if (screen.z <= 0f || screen.x < 0f || screen.x > 1f || screen.y < 0f || screen.y > 1f) return false;

            // Стоим ли за холмом, стеной или другим препятствием? Собственный кузов и руки игнорируем.
            float distance = Mathf.Sqrt(distanceSquared);
            int count = Physics.RaycastNonAlloc(eye, ray / distance, _DiscoveryHits, distance - 0.2f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (count == _DiscoveryHits.Length) return false;
            var vehicle = player.CurrentVehicle;
            for (int i = 0; i < count; i++)
            {
                Transform obstacle = _DiscoveryHits[i].transform;
                if (obstacle.IsChildOf(player.transform) || (vehicle != null && obstacle.IsChildOf(vehicle.transform))) continue;
                return false;
            }
            return true;
        }

        void ShowDiscovery(int region)
        {
            var biome = _Island.Layout.Biome(_Island.Layout.RegionalYard(region));
            _DiscoveryText.text = YardHudViewModel.DiscoveryTitle(biome);

            var card = (RectTransform)_DiscoveryCard.transform;
            var shown = new Vector2(0f, -24f);
            var hidden = shown + Vector2.up * 32f;
            card.anchoredPosition = hidden;
            _DiscoveryCard.alpha = 0f;
            _DiscoveryCard.gameObject.SetActive(true);

            _DiscoveryToast = DOTween.Sequence().SetUpdate(true)
                .Append(card.DOAnchorPos(shown, 0.28f).SetEase(Ease.OutCubic))
                .Join(_DiscoveryCard.DOFade(1f, 0.28f))
                .AppendInterval(5f)
                .Append(card.DOAnchorPos(hidden, 0.22f).SetEase(Ease.InCubic))
                .Join(_DiscoveryCard.DOFade(0f, 0.22f))
                .OnComplete(() =>
                {
                    _DiscoveryCard.gameObject.SetActive(false);
                    _DiscoveryToast = null;
                });
        }

        void SetStatus(string text) => _ViewModel.ShowStatus(text, Time.unscaledTime);

        string GetHint()
        {
            if (_Trailer == null || OpenWorldEntry.MenuOpen || World.Local is not PlayerController player) return "";
            if (player.Driving != null && (_Hitch != null || Near(player.transform.position, _Trailer.position)))
                return "T — сцепить или отцепить прицеп";
            if (Near(player.transform.position, Depot))
                return _ViewModel.DepotHint(_Storage.Count);
            if (Near(player.transform.position, _Trailer.position))
                return _ViewModel.CargoHint(UsedCapacity(), Capacity);
            return _ViewModel.ReadStatus(Time.unscaledTime);
        }
    }
}
