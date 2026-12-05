using System.Collections.Generic;

namespace JunkRace
{
    sealed class RaceResultsViewModel
    {
        internal readonly struct Row
        {
            internal readonly string Place, Name, Time, Parts;
            internal readonly bool IsLocal;

            internal Row(int index, RaceTimer.Racer racer, ulong localId)
            {
                Place = $"{index + 1}.";
                Name = racer.Name;
                Time = racer.Finished ? RaceTimer.FormatTime(racer.Time) : "не доехал";
                Parts = racer.Finished ? $"деталей: {racer.Parts}" : "";
                IsLocal = racer.Id == localId;
            }
        }

        readonly List<Row> rows = new();
        int revision = -1;
        ulong localId;

        internal IReadOnlyList<Row> Read(RaceTimer race)
        {
            ulong currentLocalId = World.LocalId;
            if (revision == race.ResultsRevision && localId == currentLocalId) return rows;
            revision = race.ResultsRevision;
            localId = currentLocalId;
            rows.Clear();
            var racers = race.Standings();
            for (int i = 0; i < racers.Count; i++) rows.Add(new Row(i, racers[i], localId));
            return rows;
        }
    }
}
