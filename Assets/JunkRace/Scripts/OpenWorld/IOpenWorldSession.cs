using System.Threading;
using System.Threading.Tasks;

namespace JunkRace
{
    /// <summary>
    /// Сетевой вход в открытый мир. Реализация должна передать метаданные от хоста
    /// до генерации острова на клиенте. Код Relay хранится только до закрытия сессии.
    /// </summary>
    public interface IOpenWorldSession
    {
        string JoinCode { get; }
        Task HostAsync(OpenWorldSave world, CancellationToken cancellationToken);
        Task<OpenWorldSave> JoinAsync(string joinCode, CancellationToken cancellationToken);
        Task LeaveAsync();
    }
}
