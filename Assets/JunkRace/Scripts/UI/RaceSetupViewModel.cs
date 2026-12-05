namespace JunkRace
{
    sealed class RaceSetupViewModel
    {
        internal RaceKind Kind => GameSession.Kind;
        internal RaceSize Size => GameSession.Size;
        internal RaceShape Shape => GameSession.Shape;
        internal RaceBiome Biome => GameSession.Biome;
        internal int Laps => GameSession.Laps;
        internal bool CanReduceLaps => Laps > 1;
        internal bool CanAddLap => Laps < GameSession.MaxLaps;

        internal string DescribeSize(RaceSize size) =>
            $"{GameSession.SizeName(Kind, size)}  ·  {GameSession.SizeTime(Kind, size)}";

        internal void Select(RaceKind kind) { GameSession.Kind = kind; Save(); }
        internal void Select(RaceSize size) { GameSession.Size = size; Save(); }
        internal void Select(RaceShape shape) { GameSession.Shape = shape; Save(); }
        internal void Select(RaceBiome biome) { GameSession.Biome = biome; Save(); }
        internal void ChangeLaps(int amount) { GameSession.Laps += amount; Save(); }
        internal void Save() => GameSession.SaveRace();
    }
}
