using System;
using System.Collections.Generic;
using System.Linq;
using SSMP.Util;

namespace SSMP.Game.Client;

[Flags]
internal enum EncounterTitle {
    None = 0,
    Untouched = 1,
    Healer = 2,
    LastStanding = 4,
    CloseCall = 8,
    Butterfly = 16
}

internal sealed class EncounterReportRow(string name, bool local, bool complete, EncounterStats stats,
    long total, double seconds, EncounterTitle awards) {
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
    internal EncounterTitle Awards => awards;

    internal string Titles {
        get {
            List<string> titles = [];
            if ((Awards & EncounterTitle.Untouched) != 0) titles.Add(Lang.Pick("Untouched", "一丝不伤"));
            if ((Awards & EncounterTitle.Healer) != 0) titles.Add(Lang.Pick("Helping Hand", "妙手回春"));
            if ((Awards & EncounterTitle.LastStanding) != 0) titles.Add(Lang.Pick("Last One Standing", "孤军奋战"));
            if ((Awards & EncounterTitle.CloseCall) != 0) titles.Add(Lang.Pick("By a Thread", "命悬一线"));
            if ((Awards & EncounterTitle.Butterfly) != 0) titles.Add(Lang.Pick("Butterfly Dance", "蝶舞穿花"));
            return string.Join(" · ", titles);
        }
    }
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
    internal EncounterReportRow? Highlight { get; }

    internal EncounterReport(string scene, string id, bool arena, bool victory, double seconds,
        List<(string Name, EncounterStats Stats, bool Complete, double Time)> players, int wave = 0) {
        Scene = scene;
        Id = id;
        Arena = arena;
        Victory = victory;
        Seconds = seconds;
        Complete = players.All(p => p.Complete);
        Wave = arena ? wave : 0;
        TotalDamage = Complete ? players.Sum(p => (long) p.Stats.Damage) : 0;
        var mostRescues = players.Max(p => p.Stats.Rescues);
        var standing = players.Count(p => !p.Stats.Down);
        var finishers = players.Count(p => p.Stats.Finisher);
        var longest = players.Max(p => p.Time);
        List<EncounterReportRow> rows = [];
        foreach (var (name, stats, complete, time) in players) {
            var awards = EncounterTitle.None;
            if (Complete) {
                if (victory && stats.FromStart && time > 0 && time + .5 >= longest && stats.Hits == 0 && stats.Downs == 0) {
                    awards |= EncounterTitle.Untouched;
                }
                if (mostRescues > 0 && stats.Rescues == mostRescues) awards |= EncounterTitle.Healer;
                if (victory && players.Count > 1 && standing == 1 && !stats.Down) awards |= EncounterTitle.LastStanding;
                if (victory && finishers == 1 && stats.Finisher && stats.OneMask) awards |= EncounterTitle.CloseCall;
                if (stats.BestStreak >= 3) awards |= EncounterTitle.Butterfly;
            }

            rows.Add(new EncounterReportRow(name, rows.Count == 0, complete, stats, TotalDamage, seconds, awards));
        }

        Rows = rows;
        if (Complete) {
            Highlight = rows.Find(r => (r.Awards & EncounterTitle.CloseCall) != 0)
                ?? rows.Find(r => (r.Awards & EncounterTitle.LastStanding) != 0)
                ?? rows.Find(r => (r.Awards & EncounterTitle.Healer) != 0)
                ?? rows.Find(r => r.Awards != EncounterTitle.None);
        }
    }
}

internal sealed class EncounterStats {
    internal int Damage;
    internal int Hits;
    internal int Downs;
    internal int Rescues;
    internal int Parries;
    internal int BestStreak;
    internal bool Down;
    internal bool Finisher;
    internal bool OneMask;
    internal bool FromStart = true;
    internal bool Reliable = true;

    internal List<int> Pack() => [
        Damage, Hits, Downs, Rescues, Parries, BestStreak,
        (Down ? 1 : 0) | (Finisher ? 2 : 0) | (OneMask ? 4 : 0) | (FromStart ? 8 : 0) | (Reliable ? 16 : 0)
    ];

    internal static bool Valid(List<int> values) =>
        values.Count == 7 && values[0] >= 0 && values[1] >= 0 && values[2] >= 0 && values[3] >= 0 &&
        values[4] >= 0 && values[5] >= 0 && values[5] <= values[4] && values[6] is >= 0 and < 32 &&
        ((values[6] & 1) == 0 || values[2] > 0) && ((values[6] & 2) == 0 || values[0] > 0) &&
        ((values[6] & 4) == 0 || (values[6] & 2) != 0);

    internal bool Accept(List<int> values) {
        if (values[0] < Damage || values[1] < Hits || values[2] < Downs || values[3] < Rescues ||
            values[4] < Parries || values[5] < BestStreak) return false;
        Damage = values[0];
        Hits = values[1];
        Downs = values[2];
        Rescues = values[3];
        Parries = values[4];
        BestStreak = values[5];
        Down = (values[6] & 1) != 0;
        Finisher = (values[6] & 2) != 0;
        OneMask = (values[6] & 4) != 0;
        FromStart = (values[6] & 8) != 0;
        Reliable = (values[6] & 16) != 0;
        return true;
    }
}
