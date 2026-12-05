namespace JunkRace
{
    sealed class YardHudViewModel
    {
        const float StatusSeconds = 3f;
        string status;
        float statusUntil;
        int storageCount = -1, cargoUnits = -1, cargoCapacity = -1;
        string depotHint, cargoHint;

        internal void ShowStatus(string text, float now)
        {
            status = text;
            statusUntil = string.IsNullOrEmpty(text) ? 0f : now + StatusSeconds;
        }

        internal string ReadStatus(float now)
        {
            if (now >= statusUntil) status = null;
            return status ?? "";
        }

        internal string DepotHint(int count)
        {
            if (storageCount == count) return depotHint;
            storageCount = count;
            return depotHint = $"U — разгрузить прицеп   I — взять из гаража ({count})";
        }

        internal string CargoHint(int used, int capacity)
        {
            if (cargoUnits == used && cargoCapacity == capacity) return cargoHint;
            cargoUnits = used;
            cargoCapacity = capacity;
            return cargoHint = $"Y — положить деталь в прицеп ({used}/{capacity})";
        }

        internal static string DiscoveryTitle(RaceBiome biome) =>
            $"Найдена новая свалка · {GameSession.BiomeName(biome)}";
    }
}
