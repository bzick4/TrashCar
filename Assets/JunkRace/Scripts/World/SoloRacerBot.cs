using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace JunkRace
{
    /// <summary>Соперник одиночной гонки: собирает машину и управляет ею через обычный ввод.</summary>
    sealed class SoloRacerBot : MonoBehaviour
    {
        internal const int Count = 2;
        internal static bool EnabledForRace => GameSession.Mode == GameMode.Solo &&
            !GameSession.IsTutorial && !GameSession.IsDevRoom && !RouteGenerator.UseTestRoute;

        const float WalkSpeed = 4.3f;
        const float BuildHeadStart = 15f;
        const float Reach = 3.1f;
        readonly Dictionary<Transform, float> retryAfter = new();
        NavMeshPath yardPath;
        Vector3[] yardCorners = System.Array.Empty<Vector3>();
        Transform yardTarget;
        Vector3 lastYardTarget, lastYardPosition;
        int yardCorner;
        float yardRetryAt, yardStalledSince;
        readonly RaycastHit[] obstacleHits = new RaycastHit[12];
        RemoteAvatar avatar;
        CharacterController walker;
        Part[] yardParts;
        Vehicle car;
        Part pickup;
        JunkPile pile;
        RouteRailway railway;
        float searchUntil, fallSpeed, nextDriveCheck, stuckTime, blockedTime;
        bool ready;
        float centerUntil, buildStarted = -1f, nextBuildAction, heldSince;
        Part carriedPart;
        int failedDeliveries;
        Vector3 detour;
        int index;

        internal static void Spawn(Vector3 gate)
        {
            var parts = FindObjectsByType<Part>(FindObjectsSortMode.None);
            for (int i = 0; i < Count; i++)
            {
                var avatar = RemoteAvatar.Create(1001UL + (ulong)i, i == 0 ? "Механик" : "Шустрик");
                avatar.transform.position = gate + new Vector3(i == 0 ? -5f : 5f, 1f, -8f);
                var bot = avatar.gameObject.AddComponent<SoloRacerBot>();
                bot.avatar = avatar;
                bot.yardPath = new NavMeshPath();
                bot.index = i;
                bot.yardParts = parts;
                bot.walker = avatar.gameObject.AddComponent<CharacterController>();
                bot.walker.height = 1.7f;
                bot.walker.radius = 0.3f;
                bot.walker.stepOffset = 0.32f;
                World.RegisterRemote(avatar);
            }
        }

        void OnDestroy()
        {
            if (avatar != null) World.UnregisterRemote(avatar.ClientId);
        }

        void Update()
        {
            var timer = RaceTimer.Instance;
            if (timer == null || avatar == null) return;
            bool walking = avatar.Driving == null;
            walker.enabled = walking;
            if (timer.Phase == MatchPhase.Build && !ready)
            {
                if (buildStarted < 0f) buildStarted = Time.time;
                if (Time.time >= buildStarted + BuildHeadStart && Time.time >= nextBuildAction) Assemble();
            }
            else if (timer.Phase == MatchPhase.Race && car != null)
            {
                RaceTimer.Racer entry = null;
                foreach (var racer in timer.Racers)
                    if (racer.Id == avatar.ClientId) { entry = racer; break; }
                if (entry == null) return;
                if (entry.Finished)
                {
                    if (!walking) SetInput(0f, 0f, true);
                    return;
                }
                if (walking)
                {
                    if (car.TrainRecoveryPending) return;
                    if (WalkTo(car.transform.position)) World.ServerEnter(avatar.ClientId, car);
                }
                else if (Time.time >= nextDriveCheck)
                {
                    nextDriveCheck = Time.time + 0.12f;
                    Drive();
                }
            }
            else if (!walking) SetInput(0f, 0f, true);
        }

        void Assemble()
        {
            if (car == null)
            {
                Vehicle hull = null;
                int freeHulls = 0;
                float nearest = float.PositiveInfinity;
                foreach (var candidate in Vehicle.All)
                {
                    if (candidate.RootPart == null || candidate.IsOwned || !candidate.RootPart.CanBeCarried) continue;
                    freeHulls++;
                    if (AvoidTarget(candidate.transform)) continue;
                    float distance = (candidate.transform.position - transform.position).sqrMagnitude;
                    if (distance >= nearest) continue;
                    nearest = distance;
                    hull = candidate;
                }
                if (KeepPartsForPlayer && freeHulls <= 1 && RaceTimer.VehicleOf(World.LocalId) == null)
                    hull = null;
                if (hull != null && WalkInYard(hull.transform))
                {
                    World.ServerClaim(avatar.ClientId, hull);
                    car = hull;
                    failedDeliveries = 0;
                    nextBuildAction = Time.time + 2f;
                }
                else if (hull == null) Search();
                return;
            }

            var mount = NextMount();
            if (mount == null)
            {
                ready = true;
                World.ServerBuildReady(avatar.ClientId, true);
                return;
            }

            if (avatar.Held != null)
            {
                var held = avatar.Held;
                if (carriedPart != held)
                {
                    carriedPart = held;
                    heldSince = Time.time;
                }
                if (WalkInYard(mount.transform, car.transform))
                {
                    World.ServerRelease(avatar.ClientId, mount, Vector3.zero);
                    if (held.Vehicle == car) failedDeliveries = 0;
                    else retryAfter[held.transform] = Time.time + 8f;
                    carriedPart = null;
                    nextBuildAction = Time.time + 3f + index;
                }
                else if (Time.time - heldSince > 13f)
                {
                    World.ServerRelease(avatar.ClientId, null, Vector3.zero);
                    retryAfter[held.transform] = Time.time + 8f;
                    carriedPart = null;
                    failedDeliveries++;
                    if (failedDeliveries >= 2 && RaceTimer.ProblemOf(avatar.ClientId) != null)
                    {
                        retryAfter[car.transform] = Time.time + 20f;
                        World.ServerReleaseOwner(avatar.ClientId);
                        car = null;
                    }
                }
                return;
            }

            if (!CanPick(pickup, mount.Slot) || AvoidTarget(pickup.transform))
                pickup = BestPart(mount.Slot);
            if (pickup == null || !CanTakeSpare(mount.Slot))
            {
                pickup = null;
                Search();
                return;
            }

            if (WalkInYard(pickup.transform))
            {
                World.ServerGrab(avatar.ClientId, pickup);
                pickup = null;
                nextBuildAction = Time.time + 1f;
            }
        }

        AttachPoint NextMount()
        {
            AttachPoint wheel = null, steering = null, engine = null;
            int wheels = 0;
            foreach (var point in car.RootPart.Points)
            {
                if (point.Slot == SlotType.Wheel)
                {
                    if (point.Occupied) wheels++;
                    else if (wheel == null || point.Steers && !wheel.Steers ||
                             point.Steers == wheel.Steers && point.transform.localPosition.z < wheel.transform.localPosition.z)
                        wheel = point;
                }
                else if (!point.Occupied && point.Slot == SlotType.Engine) engine = point;
                else if (!point.Occupied && point.Slot == SlotType.Steering) steering = point;
            }
            if (wheels < 2 && wheel != null) return wheel;
            if (!car.Has(PartCategory.Control) && steering != null) return steering;
            if (car.TotalPower <= 0f && engine != null) return engine;
            return wheels < 4 ? wheel : null;
        }

        static bool CanPick(Part part, SlotType slot) =>
            part != null && part.gameObject.activeInHierarchy && part.CanBeCarried &&
            part.Vehicle == null && part.NativeSlot == slot;

        static bool KeepPartsForPlayer =>
            World.Local != null && !RaceTimer.Instance.IsBuildReady(World.LocalId);

        bool CanTakeSpare(SlotType slot)
        {
            if (!KeepPartsForPlayer) return true;
            var playerCar = RaceTimer.VehicleOf(World.LocalId);
            int reserve = 0;
            if (slot == SlotType.Engine && (playerCar == null || playerCar.TotalPower <= 0f)) reserve = 1;
            if (slot == SlotType.Steering && (playerCar == null || playerCar.SteerQuality <= 0f)) reserve = 1;
            if (slot == SlotType.Wheel)
            {
                int wheels = 0;
                if (playerCar != null)
                    foreach (var part in playerCar.Parts)
                        if (part.Slot == SlotType.Wheel) wheels++;
                reserve = Mathf.Max(0, 4 - wheels);
            }
            if (reserve == 0) return true;

            foreach (var part in yardParts)
                if (CanPick(part, slot) && --reserve < 0) return true;
            return false;
        }

        Part BestPart(SlotType slot)
        {
            float nearest = float.PositiveInfinity;
            Part best = null;
            foreach (var part in yardParts)
            {
                if (!CanPick(part, slot) || AvoidTarget(part.transform)) continue;
                float distance = (part.transform.position - transform.position).sqrMagnitude;
                if (distance >= nearest) continue;
                nearest = distance;
                best = part;
            }
            return best;
        }

        void Search()
        {
            if (pile == null || pile.Remaining == 0 || AvoidTarget(pile.transform))
            {
                pile = null;
                searchUntil = 0f;
                float nearest = float.PositiveInfinity;
                foreach (var candidate in JunkPile.All)
                {
                    if (candidate.Remaining == 0 || AvoidTarget(candidate.transform)) continue;
                    float distance = (candidate.transform.position - transform.position).sqrMagnitude;
                    if (distance >= nearest) continue;
                    nearest = distance;
                    pile = candidate;
                }
            }

            if (pile == null || !WalkInYard(pile.transform))
            {
                searchUntil = 0f;
                return;
            }
            if (searchUntil <= 0f)
                searchUntil = Time.time + Random.Range(pile.SearchTimeMin, pile.SearchTimeMax);
            else if (Time.time >= searchUntil)
            {
                World.ServerSearch(avatar.ClientId, pile);
                searchUntil = 0f;
            }
        }

        bool AvoidTarget(Transform target) => retryAfter.TryGetValue(target, out float until) && Time.time < until;

        bool WalkInYard(Transform target, Transform contact = null)
        {
            Vector3 destination = target.position;
            var flat = Vector3.ProjectOnPlane(destination - transform.position, Vector3.up);
            if (flat.sqrMagnitude < Reach * Reach && ClearInteraction(transform.position, target, contact))
                return true;
            if (AvoidTarget(target)) return false;

            if (yardTarget != target)
            {
                yardTarget = target;
                yardRetryAt = 0f;
                lastYardPosition = transform.position;
                yardStalledSince = Time.time;
            }
            else if ((lastYardPosition - transform.position).sqrMagnitude > 0.25f)
            {
                lastYardPosition = transform.position;
                yardStalledSince = Time.time;
            }

            if (Time.time >= yardRetryAt || (lastYardTarget - destination).sqrMagnitude > 1f)
            {
                lastYardTarget = destination;
                yardRetryAt = Time.time + 1.1f;
                if (!FindYardPath(target, contact))
                {
                    retryAfter[target] = Time.time + (contact == null ? 8f : 1.5f);
                    yardTarget = null;
                    return false;
                }
            }

            yardCorners ??= System.Array.Empty<Vector3>();
            while (yardCorner < yardCorners.Length &&
                   Vector3.ProjectOnPlane(yardCorners[yardCorner] - transform.position, Vector3.up).sqrMagnitude < 0.18f)
                yardCorner++;
            if (yardCorner >= yardCorners.Length || Time.time - yardStalledSince > 2.5f)
            {
                // Груз или другая машина могли перекрыть готовый проход.
                retryAfter[target] = Time.time + (contact == null ? 8f : 1.5f);
                yardTarget = null;
                return false;
            }

            MoveWalker(Vector3.ProjectOnPlane(yardCorners[yardCorner] - transform.position, Vector3.up).normalized);
            return false;
        }

        bool FindYardPath(Transform target, Transform contact)
        {
            var feet = transform.position - Vector3.up * (walker.height * 0.5f);
            if (!NavMesh.SamplePosition(feet, out var start, 2.5f, NavMesh.AllAreas)) return false;

            Vector3 goal = target.position;
            goal.y = feet.y;
            Vector3 approach = Vector3.ProjectOnPlane(feet - goal, Vector3.up).normalized;
            if (approach.sqrMagnitude < 0.01f) approach = Vector3.forward;
            for (int i = 0; i < 9; i++)
            {
                int turn = (i + 1) / 2 * (i % 2 == 0 ? 1 : -1);
                Vector3 point = i == 8 ? goal : goal + Quaternion.Euler(0f, turn * 45f, 0f) * approach * 2.2f;
                if (!NavMesh.SamplePosition(point, out var end, 0.65f, NavMesh.AllAreas) ||
                    !ClearInteraction(end.position + Vector3.up * (walker.height * 0.5f), target, contact) ||
                    !NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, yardPath) ||
                    yardPath.status != NavMeshPathStatus.PathComplete) continue;

                var corners = yardPath.corners;
                if (corners == null || corners.Length == 0) continue;
                yardCorners = corners;
                yardCorner = 0;
                return true;
            }
            return false;
        }

        bool ClearInteraction(Vector3 from, Transform target, Transform contact)
        {
            var origin = from + Vector3.up * 0.35f;
            var delta = target.position - origin;
            if (!Physics.Raycast(origin, delta.normalized, out var hit, delta.magnitude,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return true;
            var allowed = contact != null ? contact : target;
            return hit.transform.IsChildOf(allowed) || hit.transform.IsChildOf(transform);
        }

        bool WalkTo(Vector3 target)
        {
            Vector3 flat = Vector3.ProjectOnPlane(target - transform.position, Vector3.up);
            if (flat.sqrMagnitude < Reach * Reach)
            {
                blockedTime = 0f;
                return true;
            }

            Vector3 heading = flat.normalized;
            if (blockedTime > 0f)
            {
                heading = detour;
                blockedTime -= Time.deltaTime;
            }
            else if (Physics.SphereCast(transform.position + Vector3.up * 0.2f, 0.24f, heading,
                                        out var hit, 1.55f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                var tangent = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(hit.normal, Vector3.up)).normalized;
                if (tangent.sqrMagnitude < 0.01f) tangent = Vector3.Cross(Vector3.up, heading);
                if (Vector3.Dot(tangent, heading) < 0f) tangent = -tangent;
                var origin = transform.position + Vector3.up * 0.2f;
                if (Physics.SphereCast(origin, 0.24f, tangent, out _, 1.7f,
                                       Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) tangent = -tangent;
                detour = (tangent + Vector3.ProjectOnPlane(hit.normal, Vector3.up).normalized * 0.25f).normalized;
                heading = detour;
                blockedTime = 0.65f;
            }

            MoveWalker(heading);
            return false;
        }

        void MoveWalker(Vector3 heading)
        {
            transform.rotation = Quaternion.LookRotation(heading);
            fallSpeed = walker.isGrounded ? -1f : fallSpeed - 18f * Time.deltaTime;
            walker.Move((heading * WalkSpeed + Vector3.up * fallSpeed) * Time.deltaTime);
        }

        void Drive()
        {
            var map = RouteMap.Current;
            if (map == null || !map.Nearest(car.Body.position, true, out var hit)) return;
            float speed = Mathf.Max(0f, car.ForwardSpeed);
            var forward = hit.Sample.Forward;
            var ahead = RouteAhead(map, hit, Mathf.Lerp(4.5f, 13f, speed / 25f));
            var bend = RouteAhead(map, hit, Mathf.Lerp(10f, 22f, speed / 25f));
            float lane = Time.time < centerUntil ? 0f :
                Mathf.Min(ahead.HalfWidth * 0.28f, 1.45f) * (index == 0 ? -1f : 1f);
            Vector3 target = ahead.Pos + ahead.Right * lane;
            if (ObstacleBetween(target))
            {
                float margin = Mathf.Max(0f, ahead.HalfWidth - 1.2f);
                var left = ahead.Pos - ahead.Right * margin;
                var right = ahead.Pos + ahead.Right * margin;
                if (!ObstacleBetween(ahead.Pos)) target = ahead.Pos;
                else if (!ObstacleBetween(left)) target = left;
                else if (!ObstacleBetween(right)) target = right;
            }
            Vector3 desired = Vector3.ProjectOnPlane(target - car.Body.position, Vector3.up);
            if (desired.sqrMagnitude < 1f || Vector3.Dot(desired, forward) < 0f) desired = forward;
            float angle = Vector3.SignedAngle(car.transform.forward, desired, Vector3.up);
            float turn = Vector3.Angle(forward, bend.Forward);
            float launch = Mathf.Clamp01(RaceTimer.Instance.Elapsed / 8f);
            float cruise = Mathf.Lerp(12f, 23f - index * 1.5f, launch);
            float limit = Mathf.Lerp(cruise, 6f, Mathf.Max(turn, Mathf.Abs(angle)) / 55f);

            if (railway == null) railway = FindAnyObjectByType<RouteRailway>();
            if (railway != null) limit = Mathf.Min(limit, railway.BotSpeedLimit(car.Body.position, forward, speed));
            foreach (var other in Vehicle.All)
            {
                if (other == car || !other.HasDriver) continue;
                var offset = other.transform.position - car.transform.position;
                float gap = Vector3.Dot(offset, forward);
                if (gap > 1f && gap < 14f && (offset - forward * gap).sqrMagnitude < 9f)
                    limit = Mathf.Min(limit, Mathf.Max(3f, other.ForwardSpeed + (gap - 5f) * 0.75f));
            }

            bool avoidTrain = limit < 1f;
            bool recover = !avoidTrain && speed < 1f;
            stuckTime = recover ? stuckTime + 0.12f : 0f;
            if (stuckTime > 4f)
            {
                stuckTime = 0f;
                centerUntil = Time.time + 9f;
                car.RecoverBot();
                return;
            }

            SetInput(Mathf.Clamp((limit - speed) * 0.32f, 0f, Mathf.Lerp(0.42f, 1f, launch)), Mathf.Clamp(angle / 32f, -1f, 1f),
                speed > limit + 1f || avoidTrain);
        }

        bool ObstacleBetween(Vector3 target)
        {
            var origin = car.Body.position + Vector3.up * 0.45f;
            var offset = target + Vector3.up - origin;
            int hits = Physics.SphereCastNonAlloc(origin, 0.6f, offset.normalized, obstacleHits,
                Mathf.Min(11f, offset.magnitude), Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits; i++)
            {
                var hit = obstacleHits[i];
                if (hit.distance <= 0.01f || hit.normal.y > 0.65f ||
                    hit.collider.transform.IsChildOf(car.transform)) continue;
                return true;
            }
            return false;
        }

        static RouteSample RouteAhead(RouteMap map, RouteMap.Hit hit, float meters)
        {
            float along = hit.Along + meters;
            if (along >= 0f && along <= hit.Path.Length) return hit.Path.At(along);
            float progress = hit.Path.StartProgress + hit.Along * hit.Path.ProgressScale + meters;
            if (map.Circuit && progress >= map.LapStart)
                return map.AtLap(progress - map.LapLine);
            foreach (var path in map.Paths)
            {
                if (!path.BuildMesh || path.ProgressScale <= 0f) continue;
                float local = (progress - path.StartProgress) / path.ProgressScale;
                if (local >= 0f && local <= path.Length) return path.At(local);
            }
            var beyond = hit.Sample;
            beyond.Pos += beyond.Forward * meters;
            return beyond;
        }

        void SetInput(float throttle, float steer, bool brake)
        {
            avatar.NetInput.Throttle = throttle;
            avatar.NetInput.Steer = steer;
            avatar.NetInput.Handbrake = brake;
        }
    }
}
