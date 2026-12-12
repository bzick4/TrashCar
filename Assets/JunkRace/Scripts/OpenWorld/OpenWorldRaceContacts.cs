using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    // Scope contact overrides to the current drivers, never to a whole physics layer.
    sealed class OpenWorldRaceContacts
    {
        readonly HashSet<ulong> racers = new();
        readonly HashSet<Vehicle> watched = new();
        readonly List<Collider> participants = new(), spectators = new();
        readonly List<(Collider a, Collider b)> ignored = new();
        static readonly HashSet<(Rigidbody, Rigidbody)> ignoredBodies = new();

        internal static bool IgnoreWheelHit(Rigidbody car, Rigidbody other) =>
            ignoredBodies.Count != 0 && other != null && ignoredBodies.Contains((car, other));

        internal void SetParticipants(IEnumerable<ulong> ids)
        {
            if (ids != null && racers.SetEquals(ids)) return;
            World.OccupantsChanged -= Rebuild;
            racers.Clear();
            if (ids != null) racers.UnionWith(ids);
            if (racers.Count != 0) World.OccupantsChanged += Rebuild;
            Rebuild();
        }

        void PartsChanged(Part _) => Rebuild();

        void Rebuild()
        {
            foreach (var car in watched)
            {
                if (car == null) continue;
                car.PartAttached -= PartsChanged;
                car.PartDetached -= PartsChanged;
            }
            watched.Clear();
            foreach (var (a,b) in ignored)
                if (a != null && b != null) Physics.IgnoreCollision(a,b,false);
            ignored.Clear();
            ignoredBodies.Clear();
            participants.Clear();
            spectators.Clear();
            if (racers.Count == 0) return;

            foreach (var avatar in World.All())
            {
                var car = avatar.Driving;
                if (car == null)
                {
                    if (avatar.Seat == null && avatar is Component player &&
                        player.TryGetComponent<CharacterController>(out var walker) && walker.enabled)
                        spectators.Add(walker);
                    continue;
                }
                if (!watched.Add(car)) continue;
                car.PartAttached += PartsChanged;
                car.PartDetached += PartsChanged;
                var group = racers.Contains(avatar.ClientId) ? participants : spectators;
                foreach (var c in car.GetComponentsInChildren<Collider>())
                    if (c.enabled && !c.isTrigger && c.attachedRigidbody == car.Body) group.Add(c);
            }

            foreach (var a in participants)
            foreach (var b in spectators)
            {
                if (a.attachedRigidbody != null && b.attachedRigidbody != null)
                {
                    ignoredBodies.Add((a.attachedRigidbody,b.attachedRigidbody));
                    ignoredBodies.Add((b.attachedRigidbody,a.attachedRigidbody));
                }
                if (Physics.GetIgnoreCollision(a,b)) continue;
                Physics.IgnoreCollision(a,b);
                ignored.Add((a,b));
            }
        }
    }
}
