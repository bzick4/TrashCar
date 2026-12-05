using System;

namespace JunkRace
{
    sealed class WardrobeViewModel
    {
        internal ushort Outfit { get; private set; }
        internal event Action Changed;

        internal void Load() => Outfit = Wardrobe.Local;
        internal void Save() => Wardrobe.Save(Outfit);
        internal bool IsSelected(Wardrobe.Slot slot, int option) => Wardrobe.Choice(Outfit, slot) == option;
        internal bool IsLocked(Wardrobe.Slot slot, int option) => !Wardrobe.CanSelect(slot, option);

        internal void Select(Wardrobe.Slot slot, int option)
        {
            ushort next = Wardrobe.Select(Outfit, slot, option);
            if (next == Outfit) return;
            Outfit = next;
            Changed?.Invoke();
        }
    }
}
