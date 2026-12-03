using UnityEngine;

namespace JunkRace
{
    internal static class Wardrobe
    {
        internal enum Slot { Hat, Top, Bottom }

        internal readonly struct Item
        {
            public readonly string Model, Name;
            public Item(string model, string name) { Model = model; Name = name; }
        }

        public const int Unlocked = 3;
        public static readonly string[] Labels = { "Шапки", "Верхняя одежда", "Штаны" };

        public static readonly Item[][] Items =
        {
            new Item[]
            {
                new("earcup_helmet", "Шлем"), new("traffic_cone", "Конус"), new("paint_bucket", "Ведро"),
                new("colander_bow", "Дуршлаг"), new("lampshade", "Абажур"), new("wicker_basket", "Корзинка"),
            },
            new Item[]
            {
                new("neutral_shirt", "Футболка"), new("rescue_puffer", "Пуховик"), new("sailor_blouse", "Матроска"),
                new("hero_cape", "Плащ"), new("petrol_tailcoat", "Фрак"), new("ringmaster_jacket", "Мундир"),
                new("lightning_tank", "Майка"), new("chef_jacket", "Китель"), new("striped_one_shoulder", "Полосатый топ"),
            },
            new Item[]
            {
                new("neutral_shorts", "Шорты"), new("petrol_cargo_pants", "Карго"), new("denim_mixed_stockings", "Джинсовые шорты"),
                new("ochre_bellbottoms", "Клёш"), new("gingham_balloon_pants", "Клетчатые брюки"),
                new("asymmetric_trousers", "Асимметричные брюки"), new("runner_shorts", "Спортивные шорты"),
                new("striped_balloon_pants", "Полосатые брюки"),
            },
        };

        const string Preference = "JunkRace.Outfit";
        public static byte Local => Sanitize((byte)Mathf.Clamp(PlayerPrefs.GetInt(Preference), 0, 63));
        public static byte Sanitize(byte appearance) => (byte)(appearance & 63);
        public static int Choice(byte appearance, Slot slot) => (appearance >> (2 * (int)slot)) & 3;
        public static byte Select(byte appearance, Slot slot, int choice)
        {
            if (choice < 0 || choice > Unlocked) return appearance;
            int shift = 2 * (int)slot;
            return (byte)((appearance & ~(3 << shift)) | (choice << shift));
        }

        public static void Save(byte appearance)
        {
            PlayerPrefs.SetInt(Preference, Sanitize(appearance));
            PlayerPrefs.Save();
        }

        public static Texture2D Icon(Item item) => Resources.Load<Texture2D>("JunkRace/WardrobeIcons/" + item.Model);
        public static GameObject Model(Item item) => Resources.Load<GameObject>("JunkRace/Wardrobe/" + item.Model);
    }
}
