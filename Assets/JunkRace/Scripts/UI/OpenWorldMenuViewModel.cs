using System;

namespace JunkRace
{
    sealed class OpenWorldMenuViewModel
    {
        internal string Title { get; }
        internal string SeedLabel { get; }
        internal bool MaySave { get; }
        internal string ExitLabel => MaySave ? "Сохранить и выйти" : "Покинуть мир";
        internal string Status { get; private set; } = "";
        internal event Action StatusChanged;

        internal OpenWorldMenuViewModel(OpenWorldSave world, bool maySave)
        {
            Title = world.Name;
            SeedLabel = $"Seed: {world.Seed}";
            MaySave = maySave;
        }

        internal void SetStatus(string value)
        {
            if (Status == value) return;
            Status = value;
            StatusChanged?.Invoke();
        }
    }
}
