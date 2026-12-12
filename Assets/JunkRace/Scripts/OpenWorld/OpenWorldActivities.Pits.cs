using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    enum PitCommand : byte { Create, Join, Decline, Kick, Start, Leave }

    [Serializable]
    sealed class PitDriver
    {
        public ulong Id;
        public string Name;
        public bool Ready, Out;
        public int Next = 1;
        public float Time, Best, LastLapAt;
    }

    [Serializable]
    sealed class PitRace
    {
        public int Token, Stop, Option;
        public ulong Owner;
        public bool Started;
        public int Countdown;
        public List<ulong> Invited = new();
        public List<PitDriver> Drivers = new();
        public int Laps => Option < 3 ? 1 : Option - 1;
        public PitDriver Find(ulong id)
        {
            foreach (var d in Drivers) if (d.Id == id) return d;
            return null;
        }
    }

    sealed partial class OpenWorldActivities
    {
        internal PitCourses Courses { get; private set; }
        internal PitRace Lobby, ResultsBoard;
        internal PitCourses.Course Course => Courses.Stops[Lobby.Stop].Options[Lobby.Option];
        internal const float PitRadius = 14;
        double inviteUntil, lobbyUntil;
        int serial;
        readonly Dictionary<Rigidbody, RigidbodyConstraints> frozen = new();
        internal static Vector3 Position(IAvatar a) => a.Driving != null ? a.Driving.Body.position :
            a is Component c ? c.transform.position : Vector3.positiveInfinity;

        internal int Closest(Vector3 p)
        {
            int index = -1;
            float min = float.PositiveInfinity;
            for (int i = 0; i < Courses.Stops.Count; i++)
            {
                float d = (Courses.Stops[i].Position - p).sqrMagnitude;
                if (d < min) { min = d; index = i; }
            }
            return index;
        }

        internal bool At(int stop, IAvatar a) => a?.Driving != null &&
            (Position(a) - Courses.Stops[stop].Position).sqrMagnitude <= PitRadius * PitRadius;

        internal OpenWorldIsland Island => island;
        internal bool CanEnter(int stop, IAvatar a) => Ready(stop, a);
        bool Ready(int stop, IAvatar a)
        {
            if (!At(stop, a) || a.Driving.TrainRecoveryPending || a.Driving.RootPart.IsHidden) return false;
            var stats = VehicleStats.Estimate(a.Driving);
            return stats.CanDrive && stats.CanSteer && stats.Wheels > 0;
        }

        internal void Command(PitCommand op, int token, int stop, int option, ulong target, IAvatar a)
        {
            if (!Authority.IsAuthority || a == null) return;
            ulong id = a.ClientId;
            double now = Time.unscaledTimeAsDouble;
            if (op == PitCommand.Create)
            {
                if (_Race >= 0 || Lobby != null || (uint)stop >= Courses.Stops.Count || (uint)option >= 6 ||
                    Courses.Stops[stop].Options[option] == null || !Ready(stop, a)) return;
                Lobby = new PitRace { Owner = id, Stop = stop, Option = option, Token = ++serial };
                Lobby.Drivers.Add(new PitDriver { Id = id, Name = a.DisplayName, Ready = true });
                foreach (var other in World.All())
                    if (other.ClientId != id && (Position(other) - Courses.Stops[stop].Position).sqrMagnitude <= 2500)
                        Lobby.Invited.Add(other.ClientId);
                inviteUntil = now + 15;
                lobbyUntil = now + 120;
                StartCoroutine(WaitForGrid(Lobby));
                Changed?.Invoke();
                return;
            }
            var l = Lobby;
            if (l == null || token != l.Token) return;
            if (op == PitCommand.Leave && l.Find(id) != null)
            {
                if (!l.Started && id == l.Owner) { ClosePit(); return; }
                if (l.Started)
                {
                    if (!_Progress.Remove(id)) return;
                    l.Find(id).Out = true;
                    if (a.Driving != null && frozen.Remove(a.Driving.Body, out var original))
                        a.Driving.Body.constraints = original;
                    _ActivityAt.Remove(id);
                    _Contacts.SetParticipants(_Progress.Keys);
                    if (_Progress.Count == 0) { EndRace("Заезд завершён"); return; }
                }
                else l.Drivers.Remove(l.Find(id));
            }
            else if (l.Started) return;
            else if (op == PitCommand.Join || op == PitCommand.Decline)
            {
                if (now >= inviteUntil || !l.Invited.Remove(id)) return;
                if (op == PitCommand.Join) l.Drivers.Add(new PitDriver { Id = id, Name = a.DisplayName, Ready = Ready(l.Stop, a) });
            }
            else if (id != l.Owner) return;
            else if (op == PitCommand.Kick && target != id)
            {
                if (!l.Drivers.Remove(l.Find(target))) return;
            }
            else if (op == PitCommand.Start)
            {
                if (l.Invited.Count != 0 || now >= lobbyUntil) return;
                foreach (var d in l.Drivers) if (!Ready(l.Stop, World.Get(d.Id))) return;
                StartGrid(l);
            }
            Changed?.Invoke();
        }

        IEnumerator WaitForGrid(PitRace l)
        {
            var wait = new WaitForSecondsRealtime(.4f);
            while (true)
            {
                yield return wait;
                if (Lobby != l || l.Started) yield break;
                double now = Time.unscaledTimeAsDouble;
                if (World.Get(l.Owner) == null || now >= lobbyUntil) { ClosePit(); yield break; }
                bool dirty = false;
                for (int i = l.Invited.Count - 1; i >= 0; i--)
                    if (now >= inviteUntil || World.Get(l.Invited[i]) == null) { l.Invited.RemoveAt(i); dirty = true; }
                for (int i = l.Drivers.Count - 1; i >= 0; i--)
                {
                    var d = l.Drivers[i];
                    var a = World.Get(d.Id);
                    if (a == null) { l.Drivers.RemoveAt(i); dirty = true; continue; }
                    bool ready = Ready(l.Stop, a);
                    if (d.Ready != ready) { d.Ready = ready; dirty = true; }
                }
                if (dirty) Changed?.Invoke();
            }
        }

        void ClosePit()
        {
            ReleaseGrid();
            Lobby = null;
            Changed?.Invoke();
        }

        void ReleaseGrid()
        {
            foreach (var pair in frozen) if (pair.Key != null) pair.Key.constraints = pair.Value;
            frozen.Clear();
        }

        void StartGrid(PitRace l)
        {
            l.Started = true;
            _Race = l.Option / 3;
            var course = Course;
            var path = course.Path;
            var gates = new List<OpenWorldGate>();
            for (int i = 0; i < course.Gates.Length; i++)
            {
                int k = course.Gates[i];
                var obj = new GameObject("Контроль " + i);
                obj.transform.SetParent(transform, false);
                obj.transform.position = path[k] + Vector3.up * 2;
                obj.transform.rotation = Quaternion.LookRotation(path[Math.Min(k + 1, path.Length - 1)] - path[Math.Max(0, k - 1)]);
                var box = obj.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = new Vector3(16, 7, 5);
                var gate = obj.AddComponent<OpenWorldGate>();
                gate.Initialize(this, _Race, i);
                gates.Add(gate);
            }
            _Routes[_Race] = gates;
            foreach (var d in l.Drivers)
            {
                _Progress[d.Id] = 1;
                _ActivityAt[d.Id] = Time.timeAsDouble;
            }
            _Contacts.SetParticipants(_Progress.Keys);
            for (int i = 0; i < l.Drivers.Count; i++)
            {
                var body = World.Get(l.Drivers[i].Id).Driving.Body;
                var forward = Vector3.ProjectOnPlane(path[1] - path[0], Vector3.up).normalized;
                float lift = Mathf.Clamp(body.position.y - island.Layout.RoadSurfaceHeight(PitCourses.XZ(body.position), .16f), .55f, 2f);
                var slot = path[0] + forward * (3 - 7 * (i / 2));
                if (l.Drivers.Count > 1) slot += Vector3.Cross(Vector3.up, forward) * (i % 2 == 0 ? -2.5f : 2.5f);
                slot.y = island.Layout.RoadSurfaceHeight(PitCourses.XZ(slot), .16f) + lift;
                body.linearVelocity = body.angularVelocity = Vector3.zero;
                // Commit all grid poses before freezing. Changing constraints can otherwise
                // restore the interpolated transform from the previous physics step.
                body.transform.SetPositionAndRotation(slot, Quaternion.LookRotation(forward));
                frozen[body] = body.constraints;
            }
            Physics.SyncTransforms();
            foreach (var body in frozen.Keys) body.constraints = RigidbodyConstraints.FreezeAll;
            StartCoroutine(RaceClock(++_RaceToken));
        }
        OpenWorldIsland island;
    }
}
