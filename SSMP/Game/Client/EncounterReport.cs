using System.Collections.Generic;
using System.Linq;

namespace SSMP.Game.Client;

internal sealed class EncounterReportRow(string name, bool local, bool complete, EncounterStats stats,
    long total, double seconds) {
    internal string Name => name;
    internal bool Local => local;
    internal bool Complete => complete;
    internal int Damage { get; } = stats.Damage;
    internal double Share => total > 0 ? Damage / (double) total : 0;
    internal double Dps => seconds > 0 ? Damage / seconds : 0;
    internal int Hits { get; } = stats.Hits;
    internal int Downs { get; } = stats.Downs;
    internal int Rescues { get; } = stats.Rescues;
    internal int Parries { get; } = stats.Parries;
}

internal sealed class EncounterReport {
    internal string Scene { get; }
    internal string Id { get; }
    internal bool Victory { get; }
    internal bool Arena { get; }
    internal double Seconds { get; }
    internal int Wave { get; }
    internal long TotalDamage { get; }
    internal double TeamDps => Seconds > 0 ? TotalDamage / Seconds : 0;
    internal bool MutualRescue => Complete && Rows.Count == 2 && Rows[0].Rescues > 0 && Rows[1].Rescues > 0;
    internal bool Complete { get; }
    internal IReadOnlyList<EncounterReportRow> Rows { get; }

    internal EncounterReport(string scene, string id, bool arena, bool victory, double seconds,
        List<(string Name, EncounterStats Stats, bool Complete)> players, int wave = 0) {
        Scene = scene;
        Id = id;
        Arena = arena;
        Victory = victory;
        Seconds = seconds;
        Complete = players.All(p => p.Complete);
        Wave = arena ? wave : 0;
        TotalDamage = Complete ? players.Sum(p => (long) p.Stats.Damage) : 0;
        Rows = players.Select((p, index) =>
            new EncounterReportRow(p.Name, index == 0, p.Complete, p.Stats, TotalDamage, seconds)).ToArray();
    }
}

internal sealed class EncounterStats {
    internal int Damage;
    internal int Hits;
    internal int Downs;
    internal int Rescues;
    internal int Parries;
    internal bool Down;
    internal bool Reliable = true;
    private int _legacyCounter;

    internal List<int> Pack() => [
        Damage, Hits, Downs, Rescues, Parries, 0, (Down ? 1 : 0) | (Reliable ? 16 : 0)
    ];

    internal static bool Valid(List<int> values) =>
        values.Count == 7 && values[0] >= 0 && values[1] >= 0 && values[2] >= 0 && values[3] >= 0 &&
        values[4] >= 0 && values[5] >= 0 && values[5] <= values[4] && values[6] is >= 0 and < 32 &&
        ((values[6] & 1) == 0 || values[2] > 0) && ((values[6] & 2) == 0 || values[0] > 0) &&
        ((values[6] & 4) == 0 || (values[6] & 2) != 0);

    internal bool Accept(List<int> values) {
        if (values[0] < Damage || values[1] < Hits || values[2] < Downs || values[3] < Rescues ||
            values[4] < Parries || values[5] < _legacyCounter) return false;
        Damage = values[0];
        Hits = values[1];
        Downs = values[2];
        Rescues = values[3];
        Parries = values[4];
        _legacyCounter = values[5];
        Down = (values[6] & 1) != 0;
        Reliable = (values[6] & 16) != 0;
        return true;
    }
}
