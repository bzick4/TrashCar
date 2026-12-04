using UnityEngine;

namespace JunkRace
{
    internal static class Wardrobe
    {
        internal enum Slot { Hat, Top, Bottom }

        internal readonly struct Item
        {
            public readonly string Model, Name;
            public readonly bool Locked;
            public Item(string model, string name, bool locked = false)
            {
                Model = model;
                Name = name;
                Locked = locked;
            }
        }

        public static readonly string[] Labels = { "Шапки", "Верхняя одежда", "Штаны" };

        public static readonly Item[][] Items =
        {
            new Item[]
            {
                new("earcup_helmet", "Шлем"), new("traffic_cone", "Конус"), new("paint_bucket", "Ведро"),
                new("colander_bow", "Дуршлаг"), new("lampshade", "Абажур"), new("wicker_basket", "Корзинка"),
                new("JunkRace-hat-foam-crown", "Корона из пены", locked: true),
                new("JunkRace-hat-mushroom", "Гриб", locked: true),
                new("JunkRace-hat-pigeon", "Голубь", locked: true),
                new("JunkRace-hat-propeller-ushanka", "Ушанка с пропеллером", locked: true),
            },
            new Item[]
            {
                new("neutral_shirt", "Футболка"), new("rescue_puffer", "Пуховик"), new("sailor_blouse", "Матроска"),
                new("hero_cape", "Плащ"), new("petrol_tailcoat", "Фрак"), new("ringmaster_jacket", "Мундир"),
                new("lightning_tank", "Майка"), new("chef_jacket", "Китель"), new("striped_one_shoulder", "Полосатый топ"),
                new("JunkRace-top-ballet-puffer", "Балетный пуховик", locked: true),
                new("JunkRace-top-champion", "Чемпионский верх", locked: true),
                new("JunkRace-top-double-shoulder-jacket", "Куртка с двойными плечами", locked: true),
                new("JunkRace-top-turtleneck", "Водолазка", locked: true),
            },
            new Item[]
            {
                new("neutral_shorts", "Шорты"), new("petrol_cargo_pants", "Карго"), new("denim_mixed_stockings", "Джинсовые шорты"),
                new("ochre_bellbottoms", "Клёш"), new("gingham_balloon_pants", "Клетчатые брюки"),
                new("asymmetric_trousers", "Асимметричные брюки"), new("runner_shorts", "Спортивные шорты"),
                new("striped_balloon_pants", "Полосатые брюки"),
                new("JunkRace-pants-accordion", "Брюки-гармошка", locked: true),
                new("JunkRace-pants-half-parade", "Полупарадные брюки", locked: true),
                new("JunkRace-pants-high-waist", "Брюки с высокой талией", locked: true),
                new("JunkRace-pants-quilted-barrels", "Стёганые брюки-бочонки", locked: true),
            },
        };

        const string LegacyPreference = "JunkRace.Outfit";
        const string Preference = "JunkRace.Outfit.V2";
        const int BitsPerSlot = 4;
        const int SlotMask = (1 << BitsPerSlot) - 1;

        public static ushort Local
        {
            get
            {
                if (PlayerPrefs.HasKey(Preference))
                    return Sanitize((ushort)Mathf.Clamp(PlayerPrefs.GetInt(Preference), 0, ushort.MaxValue));
                int legacy = Mathf.Clamp(PlayerPrefs.GetInt(LegacyPreference), 0, 63);
                return (ushort)((legacy & 3) | ((legacy & 12) << 2) | ((legacy & 48) << 4));
            }
        }

        public static bool CanSelect(Slot slot, int choice)
        {
            var items = Items[(int)slot];
            return choice == 0 || (choice > 0 && choice <= items.Length && !items[choice - 1].Locked);
        }

        public static ushort Sanitize(ushort appearance)
        {
            ushort result = 0;
            for (int i = 0; i < Items.Length; i++)
            {
                var slot = (Slot)i;
                result = Select(result, slot, Choice(appearance, slot));
            }
            return result;
        }

        public static int Choice(ushort appearance, Slot slot) => (appearance >> (BitsPerSlot * (int)slot)) & SlotMask;

        public static ushort Select(ushort appearance, Slot slot, int choice)
        {
            if (!CanSelect(slot, choice)) return appearance;
            int shift = BitsPerSlot * (int)slot;
            return (ushort)((appearance & ~(SlotMask << shift)) | (choice << shift));
        }

        public static void Save(ushort appearance)
        {
            PlayerPrefs.SetInt(Preference, Sanitize(appearance));
            PlayerPrefs.Save();
        }

        public static Texture2D Icon(Item item) => Resources.Load<Texture2D>("JunkRace/WardrobeIcons/" + item.Model);
        public static GameObject Model(Item item) => Resources.Load<GameObject>("JunkRace/Wardrobe/" + item.Model);
    }
}
