using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace JunkRace
{
    sealed class CoopMenuViewModel
    {
        const float AutoRefreshInterval = 4f;
        IReadOnlyList<ServerInfo> servers = Array.Empty<ServerInfo>();
        bool refreshing;
        float lastRefresh = -100f;
        float copiedAt = -100f;

        internal event Action ServersChanged;
        internal IReadOnlyList<ServerInfo> Servers => servers;
        internal string BrowserTitle => refreshing ? "Серверы (ищем...)" : "Серверы";
        internal string EmptyServersText => refreshing ? "Ищем серверы..." : "Пока никого. Создай свой сервер!";
        internal bool ShouldRefresh => !refreshing && Time.unscaledTime - lastRefresh > AutoRefreshInterval;
        internal string CopyLabel => copiedAt > Time.unscaledTime - 1.5f ? "Готово!" : "Копировать";

        internal static string DescribeServer(ServerInfo server)
        {
            string status = server.Started ? "идёт игра" : server.IsFull ? "полон" : "ждут игроков";
            return $"{server.Players}/{server.MaxPlayers}  ·  {status}" +
                (string.IsNullOrEmpty(server.Race) ? "" : $"  ·  {server.Race}");
        }

        internal void RequestRefresh() => lastRefresh = -100f;
        internal void MarkCodeCopied() => copiedAt = Time.unscaledTime;

        internal async Task Refresh(CoopSession session)
        {
            if (refreshing || session == null) return;
            refreshing = true;
            lastRefresh = Time.unscaledTime;
            ServersChanged?.Invoke();
            try { servers = await session.QueryAsync(); }
            finally
            {
                refreshing = false;
                lastRefresh = Time.unscaledTime;
                ServersChanged?.Invoke();
            }
        }

        string code, race;
        int playerCount = -1;
        int countdown = int.MinValue;
        bool allReady;
        internal string JoinCodeText { get; private set; }
        internal string PlayersText { get; private set; }
        internal string LobbyStatus { get; private set; }

        internal void ReadLobby(CoopSession session)
        {
            if (code != session.JoinCode || JoinCodeText == null)
            {
                code = session.JoinCode;
                JoinCodeText = $"Код: {code}";
            }
            if (playerCount != session.Players.Count || race != session.RaceLabel)
            {
                playerCount = session.Players.Count;
                race = session.RaceLabel;
                PlayersText = $"Игроки {playerCount}/{GameSession.CoopMaxPlayers}" +
                    (string.IsNullOrEmpty(race) ? "" : $"   ·   {race}");
            }
            int seconds = session.CountdownLeft >= 0f ? Mathf.CeilToInt(session.CountdownLeft) : -1;
            if (countdown == seconds && allReady == session.AllReady) return;
            countdown = seconds;
            allReady = session.AllReady;
            LobbyStatus = countdown >= 0 ? $"Все готовы! Старт через {countdown}..."
                : allReady ? "Все готовы, ждём подключения по сети..."
                : "Ждём, пока все нажмут «Готов»";
        }
    }
}
