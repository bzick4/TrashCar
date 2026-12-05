using System;
using System.Collections.Generic;
using System.IO;

namespace JunkRace
{
    sealed class WorldSavesViewModel
    {
        readonly IOpenWorldSaveStore store;

        internal WorldSavesViewModel(IOpenWorldSaveStore store) => this.store = store;

        internal string NewWorldName { get; set; } = "";
        internal OpenWorldSave PendingDeletion { get; private set; }
        internal OpenWorldSave OfflineWorld { get; set; }

        internal static string Title(OpenWorldSave save) => $"{save.Name} · {save.Seed}";
        internal string ConfirmationTitle => $"«{PendingDeletion.Name}» · {PendingDeletion.Seed}";

        internal IReadOnlyList<OpenWorldSave> List(out string error)
        {
            error = null;
            try { return store.List(); }
            catch (IOException) { error = "Не удалось открыть список сохранений."; }
            catch (UnauthorizedAccessException) { error = "Нет доступа к папке сохранений."; }
            return Array.Empty<OpenWorldSave>();
        }

        internal OpenWorldSave Create(out string error)
        {
            if (string.IsNullOrWhiteSpace(NewWorldName))
            {
                error = "Введите название мира.";
                return null;
            }
            var world = OpenWorldSave.Create(NewWorldName.Trim());
            try
            {
                store.Create(world);
                NewWorldName = "";
                error = null;
                return world;
            }
            catch (IOException) { error = "Не удалось сохранить новый мир."; }
            catch (UnauthorizedAccessException) { error = "Нет доступа к папке сохранений."; }
            return null;
        }

        internal void RequestDeletion(OpenWorldSave world) => PendingDeletion = world;
        internal void CancelDeletion() => PendingDeletion = null;

        internal string DeletePending()
        {
            var world = PendingDeletion;
            if (world == null) return null;
            PendingDeletion = null;
            try
            {
                store.Delete(world.WorldId);
                if (OfflineWorld?.WorldId == world.WorldId) OfflineWorld = null;
                return null;
            }
            catch (IOException) { return "Не удалось удалить сохранение."; }
            catch (UnauthorizedAccessException) { return "Нет доступа к сохранению."; }
        }
    }
}
