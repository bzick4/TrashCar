using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JunkRace
{
    public partial class CoopSession
    {
        const string WorldHeaderKey = "ow";
        static string OpenWorldVersion => NetVersion + "/ow8";

        [Serializable]
        sealed class WorldHeader
        {
            public string Id;
            public string Name;
            public int Seed;
            public int Generator;
        }

        public async Task HostAsync(OpenWorldSave world, CancellationToken cancellationToken)
        {
            if (Current != State.Idle) throw new InvalidOperationException("Сессия уже существует.");
            SetBusy("Открываем мир для друзей...");
            try
            {
                if (!await EnsureSignedInAsync()) throw new InvalidOperationException("Не удалось войти в сетевой сервис.");
                cancellationToken.ThrowIfCancellationRequested();
                var header = new WorldHeader { Id = world.WorldId, Name = world.Name, Seed = world.Seed, Generator = world.GeneratorVersion };
                var options = new SessionOptions
                {
                    Name = world.Name,
                    MaxPlayers = GameSession.CoopMaxPlayers,
                    IsPrivate = true,
                    PlayerProperties = NameProperty(GameSession.PlayerName),
                    SessionProperties = new Dictionary<string, SessionProperty>
                    {
                        { VersionKey, new SessionProperty(OpenWorldVersion, VisibilityPropertyOptions.Member) },
                        { WorldHeaderKey, new SessionProperty(JsonUtility.ToJson(header), VisibilityPropertyOptions.Member) },
                    },
                }.WithRelayNetwork().WithNetworkOptions(RelayNet());

                session = await WithRetry("Открываем мир для друзей...",
                    () => MultiplayerService.Instance.CreateSessionAsync(options));
                cancellationToken.ThrowIfCancellationRequested();
                if (!nm.IsListening || nm.SceneManager == null) throw new InvalidOperationException("Сеть мира не запустилась.");
                AcceptWorld(world);
                var status = GameLoading.LoadNetwork(nm.SceneManager, GameSession.OpenWorldScene);
                if (status != SceneEventProgressStatus.Started)
                    throw new InvalidOperationException($"Не удалось открыть сцену мира ({status}).");
            }
            catch
            {
                GameLoading.Hide(GameSession.OpenWorldScene);
                await LeaveAsync();
                throw;
            }
        }

        public async Task<OpenWorldSave> JoinAsync(string joinCode, CancellationToken cancellationToken)
        {
            if (Current != State.Idle) throw new InvalidOperationException("Сессия уже существует.");
            SetBusy("Подключаемся к миру...");
            try
            {
                if (!await EnsureSignedInAsync()) throw new InvalidOperationException("Не удалось войти в сетевой сервис.");
                cancellationToken.ThrowIfCancellationRequested();
                session = await MultiplayerService.Instance.JoinSessionByCodeAsync(joinCode.Trim().ToUpperInvariant(),
                    JoinOptions(GameSession.PlayerName, null));
                cancellationToken.ThrowIfCancellationRequested();
                if (VersionOf(session.Properties) != OpenWorldVersion ||
                    !session.Properties.TryGetValue(WorldHeaderKey, out var property))
                    throw new InvalidOperationException("Код относится к другому режиму или версии игры.");
                var header = JsonUtility.FromJson<WorldHeader>(property.Value);
                if (header == null || !Guid.TryParseExact(header.Id, "N", out _) ||
                    !IslandLayout.SupportsVersion(header.Generator) || string.IsNullOrWhiteSpace(header.Name))
                    throw new InvalidOperationException("Версия острова несовместима с этой сборкой.");
                var world = new OpenWorldSave
                {
                    WorldId = header.Id, Name = header.Name, Seed = header.Seed,
                    GeneratorVersion = header.Generator, FormatVersion = OpenWorldSave.CurrentFormat,
                };
                AcceptWorld(world);
                return world;
            }
            catch
            {
                await LeaveAsync();
                if (SceneManager.GetActiveScene().name == GameSession.OpenWorldScene)
                    GameSession.ReturnToMenu("Подключение к миру не удалось.");
                throw;
            }
        }

        async void OnOpenWorldTransportFailure()
        {
            var failedSession = session;
            if (failedSession == null) return;

            var world = FindFirstObjectByType<OpenWorldEntry>();
            bool host = nm != null && nm.IsServer;
            bool saved = host && world != null && world.SaveAfterTransportFailure();
            if (nm != null) nm.OnClientDisconnectCallback -= OnNetworkDisconnect;
            // NGO сам завершает транспорт после выхода из этого обработчика.
            await Task.Yield();
            if (session != failedSession) return;
            string reason = "Связь с Relay потеряна.";
            if (saved) reason += " Мир сохранён. Его можно открыть снова.";
            Disconnected(reason);
        }

        void AcceptWorld(OpenWorldSave world)
        {
            session.RemovedFromSession += OnRemovedFromSession;
            session.Deleted += OnRemovedFromSession;
            nm.OnClientDisconnectCallback += OnNetworkDisconnect;
            nm.OnTransportFailure += OnOpenWorldTransportFailure;
            GameSession.PrepareOpenWorld(world);
            Current = State.InGame;
        }
    }
}
