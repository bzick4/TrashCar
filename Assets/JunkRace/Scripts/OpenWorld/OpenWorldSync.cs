using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace JunkRace
{
    /// <summary>Редкие снимки общих данных и компактные запросы действий. Машины и аватары ведёт JunkNet.</summary>
    sealed class OpenWorldSync : MonoBehaviour
    {
        const string RequestKey = "ow.request.v1", StateKey = "ow.state.v1", PoseKey = "ow.pose.v1", SpawnKey = "ow.spawn.v1";
        const ulong Server = NetworkManager.ServerClientId;
        enum Request : byte { Ready, Marker, Race, Yard, Pit }
        [Flags]
        enum Section : byte { Map = 1, Activities = 2, Cargo = 4, All = Map | Activities | Cargo }

        [Serializable]
        sealed class Snapshot
        {
            public byte Included;
            public List<int> Cells;
            public List<OpenWorldMapMarker> Markers;
            public List<OpenWorldResult> Results;
            public List<string> Stored, Cargo;
            public string Message;
            public List<ulong> Participants;
            public PitRace Lobby, ResultsBoard;
        }

        readonly Dictionary<ulong, string> _Peers = new();
        readonly Dictionary<ulong, double> _LastRequestAt = new();
        NetworkManager _Network;
        OpenWorldSave _World;
        OpenWorldMap _Map;
        OpenWorldActivities _Activities;
        OpenWorldYard _Yard;
        OpenWorldRailway _Rail;
        DayNightCycle _DayNight;
        Section _Dirty;
        bool _Host;
        bool _InitialSnapshot, _InitialPose, _InitialSpawn;
        internal bool InitialStateApplied => _InitialSnapshot && _InitialPose && _InitialSpawn;

        bool Connected => _Network != null && _Network.IsListening && _Network.CustomMessagingManager != null;

        public void Bind(OpenWorldSave world, OpenWorldMap map, OpenWorldActivities activities, OpenWorldYard yard, OpenWorldRailway rail, DayNightCycle dayNight)
        {
            _Network = NetworkManager.Singleton;
            _World = world;
            _Map = map;
            _Activities = activities;
            _Yard = yard;
            _Rail = rail;
            _DayNight = dayNight;
            if (!Connected) return;
            _Host = _Network.IsServer;
            if (_Host)
            {
                _Network.CustomMessagingManager.RegisterNamedMessageHandler(RequestKey, OnRequest);
                _Network.OnClientDisconnectCallback += RememberDepartingPlayer;
                _Map.Changed += MapChanged;
                _Activities.Changed += ActivitiesChanged;
                if (_Yard != null) _Yard.Changed += CargoChanged;
                StartCoroutine(PosePump());
            }
            else
            {
                _Network.CustomMessagingManager.RegisterNamedMessageHandler(StateKey, OnState);
                _Network.CustomMessagingManager.RegisterNamedMessageHandler(PoseKey, OnPose);
                _Network.CustomMessagingManager.RegisterNamedMessageHandler(SpawnKey, OnSpawn);
                _Map.MarkerRequested += SendMarker;
                if (_Yard != null) _Yard.ActionRequested += SendYard;
                StartCoroutine(AnnounceReady());
            }
        }

        IEnumerator AnnounceReady()
        {
            yield return null;
            var retry = new WaitForSecondsRealtime(1.5f);
            while (Connected && !_InitialSnapshot)
            {
                SendReady();
                yield return retry;
            }
        }

        void SendReady()
        {
            using var w = new FastBufferWriter(64, Allocator.Temp);
            w.WriteValueSafe((byte)Request.Ready);
            w.WriteValueSafe(new FixedString64Bytes(OpenWorldIdentity.LocalPlayerId));
            SendRequest(w);
        }

        public void RequestRace(int route)
        {
            if (Authority.IsAuthority)
            {
                if (!_Activities.RequestRace(route, World.Local))
                    _Activities.ApplyMessage("Подъедьте к старту выбранного заезда на собранной машине.");
                return;
            }
            if (!Connected) return;
            using var w = new FastBufferWriter(8, Allocator.Temp);
            w.WriteValueSafe((byte)Request.Race);
            w.WriteValueSafe((byte)route);
            SendRequest(w);
        }

        internal void Pit(PitCommand op, int token, int stop = 0, int option = 0, ulong target = 0)
        {
            if (Authority.IsAuthority)
            {
                _Activities.Command(op, token, stop, option, target, World.Local);
                return;
            }
            if (!Connected) return;
            using var w = new FastBufferWriter(32, Allocator.Temp);
            w.WriteValueSafe((byte)Request.Pit);
            w.WriteValueSafe((byte)op);
            w.WriteValueSafe(token);
            w.WriteValueSafe(stop);
            w.WriteValueSafe(option);
            w.WriteValueSafe(target);
            SendRequest(w);
        }

        void SendMarker(OpenWorldMapMarker marker)
        {
            if (!Connected) return;
            using var w = new FastBufferWriter(16, Allocator.Temp);
            w.WriteValueSafe((byte)Request.Marker);
            w.WriteValueSafe((byte)marker.Kind);
            w.WriteValueSafe(marker.Position);
            SendRequest(w);
        }

        void SendYard(YardAction action)
        {
            if (!Connected) return;
            using var w = new FastBufferWriter(8, Allocator.Temp);
            w.WriteValueSafe((byte)Request.Yard);
            w.WriteValueSafe((byte)action);
            SendRequest(w);
        }

        void SendRequest(FastBufferWriter w) =>
            _Network.CustomMessagingManager.SendNamedMessage(RequestKey, Server, w, NetworkDelivery.ReliableSequenced);

        void OnRequest(ulong sender, FastBufferReader r)
        {
            if (!_Network.ConnectedClients.ContainsKey(sender) || !r.TryBeginRead(1)) return;
            r.ReadValue(out byte request);
            if (request == (byte)Request.Ready)
            {
                if (_Peers.ContainsKey(sender)) return;
                r.ReadValueSafe(out FixedString64Bytes rawId);
                string id = rawId.ToString();
                if (!Guid.TryParseExact(id, "N", out _) || id == OpenWorldIdentity.LocalPlayerId || _Peers.ContainsValue(id))
                    id = Guid.NewGuid().ToString("N");
                _Peers.Add(sender, id);
                SendSnapshot(sender, CreateSnapshot(Section.All));
                SendPose(sender);
                var saved = _World.Player(id);
                using var spawn = new FastBufferWriter(20, Allocator.Temp);
                spawn.WriteValueSafe(saved != null);
                if (saved != null) spawn.WriteValueSafe(saved.Position);
                _Network.CustomMessagingManager.SendNamedMessage(SpawnKey, sender, spawn, NetworkDelivery.ReliableSequenced);
                return;
            }

            if (!_Peers.ContainsKey(sender)) return;
            double now = Time.unscaledTimeAsDouble;
            if (_LastRequestAt.TryGetValue(sender, out double last) && now - last < 0.12) return;
            _LastRequestAt[sender] = now;
            if (!r.TryBeginRead(1)) return;
            r.ReadValue(out byte argument);
            var avatar = World.Get(sender);
            if (avatar == null) return;
            switch ((Request)request)
            {
                case Request.Marker when r.TryBeginRead(sizeof(float) * 2):
                    r.ReadValue(out Vector2 position);
                    _Map.AddMarker(new OpenWorldMapMarker { Kind = argument, Position = position });
                    break;
                case Request.Pit when argument <= (byte)PitCommand.Leave && r.TryBeginRead(20):
                    r.ReadValue(out int token);
                    r.ReadValue(out int stop);
                    r.ReadValue(out int option);
                    r.ReadValue(out ulong target);
                    _Activities.Command((PitCommand)argument, token, stop, option, target, avatar);
                    break;
                case Request.Race:
                    _Activities.RequestRace(argument, avatar);
                    break;
                case Request.Yard when argument <= (byte)YardAction.Withdraw:
                    _Yard?.ApplyRequest((YardAction)argument, avatar);
                    break;
            }
        }

        void MapChanged() => QueueSnapshot(Section.Map);
        void ActivitiesChanged() => QueueSnapshot(Section.Activities);
        void CargoChanged() => QueueSnapshot(Section.Cargo);

        void QueueSnapshot(Section section)
        {
            if (_Peers.Count == 0) return;
            bool start = _Dirty == 0;
            _Dirty |= section;
            if (start) StartCoroutine(FlushSnapshot());
        }

        IEnumerator FlushSnapshot()
        {
            yield return new WaitForSecondsRealtime(0.20f);
            Section dirty = _Dirty;
            _Dirty = 0;
            if (!Connected || _Peers.Count == 0) yield break;
            string payload = CreateSnapshot(dirty);
            foreach (ulong peer in _Peers.Keys) SendSnapshot(peer, payload);
        }

        string CreateSnapshot(Section included)
        {
            var state = new Snapshot { Included = (byte)included };
            if ((included & Section.Map) != 0)
            {
                state.Cells = _World.DiscoveredCells;
                state.Markers = _World.MapMarkers;
            }
            if ((included & Section.Activities) != 0)
            {
                state.Results = _World.Results;
                state.Message = _Activities.Message;
                state.Participants = _Activities.Participants;
                state.Lobby = _Activities.Lobby;
                state.ResultsBoard = _Activities.ResultsBoard;
            }
            if ((included & Section.Cargo) != 0 && _Yard != null)
                _Yard.CopyCargo(out state.Stored, out state.Cargo);
            return JsonUtility.ToJson(state);
        }

        void SendSnapshot(ulong peer, string payload)
        {
            using var w = new FastBufferWriter(256, Allocator.Temp, 64 * 1024);
            w.WriteValueSafe(payload);
            _Network.CustomMessagingManager.SendNamedMessage(StateKey, peer, w, NetworkDelivery.ReliableFragmentedSequenced);
        }

        void OnState(ulong sender, FastBufferReader r)
        {
            if (sender != Server) return;
            r.ReadValueSafe(out string payload);
            var state = JsonUtility.FromJson<Snapshot>(payload);
            if (state == null) return;
            var sections = (Section)state.Included;
            if ((sections & Section.Map) != 0) _Map.ApplyState(state.Cells, state.Markers);
            if ((sections & Section.Activities) != 0)
            {
                _World.Results = state.Results;
                _Activities.Lobby = state.Lobby;
                _Activities.ResultsBoard = state.ResultsBoard;
                _Activities.ApplyParticipants(state.Participants);
                _Activities.ApplyMessage(state.Message);
            }
            if ((sections & Section.Cargo) != 0) _Yard?.ApplyCargo(state.Stored, state.Cargo);
            if (sections == Section.All) _InitialSnapshot = true;
        }

        IEnumerator PosePump()
        {
            var wait = new WaitForSecondsRealtime(0.25f);
            var lastPosition = Vector3.positiveInfinity;
            var lastRotation = Quaternion.identity;
            double railCorrection = 0;
            while (true)
            {
                yield return wait;
                if (!Connected || _Peers.Count == 0) continue;
                Vector3 position = _Yard != null ? _Yard.TrailerPosition : Vector3.zero;
                Quaternion rotation = _Yard != null ? _Yard.TrailerRotation : Quaternion.identity;
                double now = _Network.ServerTime.Time;
                if ((position - lastPosition).sqrMagnitude < 0.0025f &&
                    Quaternion.Angle(rotation, lastRotation) < 1f && now < railCorrection) continue;
                lastPosition = position;
                lastRotation = rotation;
                railCorrection = now + 4d;
                using var w = new FastBufferWriter(48, Allocator.Temp);
                WritePose(w);
                foreach (ulong peer in _Peers.Keys)
                    _Network.CustomMessagingManager.SendNamedMessage(PoseKey, peer, w, NetworkDelivery.UnreliableSequenced);
            }
        }

        void SendPose(ulong peer)
        {
            using var w = new FastBufferWriter(48, Allocator.Temp);
            WritePose(w);
            _Network.CustomMessagingManager.SendNamedMessage(PoseKey, peer, w, NetworkDelivery.ReliableSequenced);
        }

        void WritePose(FastBufferWriter w)
        {
            double now = _Network.ServerTime.Time;
            w.WriteValueSafe(now);
            w.WriteValueSafe(_DayNight.IslandHourAt(now));
            w.WriteValueSafe(_Rail.Distance);
            w.WriteValueSafe(_Yard == null ? Vector3.zero : _Yard.TrailerPosition);
            w.WriteValueSafe(_Yard == null ? Quaternion.identity : _Yard.TrailerRotation);
        }

        void OnPose(ulong sender, FastBufferReader r)
        {
            if (sender != Server) return;
            r.ReadValueSafe(out double time);
            r.ReadValueSafe(out float dayHour);
            r.ReadValueSafe(out float distance);
            r.ReadValueSafe(out Vector3 position);
            r.ReadValueSafe(out Quaternion rotation);
            _Rail.SetNetworkAnchor(distance, time);
            _DayNight.SetIslandAnchor(dayHour, time);
            _Yard?.ApplyTrailerPose(position, rotation);
            _InitialPose = true;
        }

        void OnSpawn(ulong sender, FastBufferReader r)
        {
            if (sender != Server) return;
            r.ReadValueSafe(out bool hasSavedPosition);
            if (hasSavedPosition)
            {
                r.ReadValueSafe(out Vector3 position);
                if (World.Local is PlayerController player) player.SpawnInOpenWorld(position);
            }
            _InitialSpawn = true;
        }

        public void CapturePlayers()
        {
            if (World.Local is PlayerController player)
                _World.RememberPlayer(OpenWorldIdentity.LocalPlayerId, Position(player, player));
            foreach (var peer in _Peers) RememberPlayer(peer.Key, peer.Value);
        }

        static Vector3 Position(IAvatar avatar, Component component) =>
            avatar.Driving == null ? component.transform.position : avatar.Driving.Body.position + Vector3.up * 1.1f;

        void RememberPlayer(ulong client, string id)
        {
            var avatar = World.Get(client);
            if (avatar is Component component) _World.RememberPlayer(id, Position(avatar, component));
        }

        void RememberDepartingPlayer(ulong client)
        {
            if (_Peers.Remove(client, out string id)) RememberPlayer(client, id);
            _LastRequestAt.Remove(client);
        }

        void OnDestroy()
        {
            if (_Map != null)
            {
                _Map.Changed -= MapChanged;
                _Map.MarkerRequested -= SendMarker;
            }
            if (_Activities != null) _Activities.Changed -= ActivitiesChanged;
            if (_Yard != null)
            {
                _Yard.Changed -= CargoChanged;
                _Yard.ActionRequested -= SendYard;
            }
            if (_Network == null) return;
            _Network.OnClientDisconnectCallback -= RememberDepartingPlayer;
            var messaging = _Network.CustomMessagingManager;
            if (messaging == null) return;
            if (_Host) messaging.UnregisterNamedMessageHandler(RequestKey);
            else
            {
                messaging.UnregisterNamedMessageHandler(StateKey);
                messaging.UnregisterNamedMessageHandler(PoseKey);
                messaging.UnregisterNamedMessageHandler(SpawnKey);
            }
        }
    }
}
