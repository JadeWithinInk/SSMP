using System;
using System.Globalization;
using SSMP.Game.Client;
using static SSMP.Util.Lang;

namespace SSMP.Ui;

internal static class EncounterText {
    internal static string Name(EncounterReportRow row) {
        var name = row.Name.Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ')
            .Replace('\u2028', ' ').Replace('\u2029', ' ');
        var value = new StringInfo(name);
        return value.LengthInTextElements > 13 ? value.SubstringByTextElements(0, 12) + "…" : name;
    }

    internal static string Outcome(EncounterReport report) =>
        report.Victory ? Pick("Victory", "胜利") : Pick("Party down", "全员倒地");

    internal static string Kind(EncounterReport report) => report.Arena ? Pick("Arena", "竞技场") : Pick("Boss", "首领战");

    internal static string Summary(EncounterReport report, bool compact) {
        var elapsed = TimeSpan.FromSeconds(report.Seconds);
        var time = $"{(int) elapsed.TotalMinutes:00}:{elapsed.Seconds:00}.{elapsed.Milliseconds / 100}";
        if (report.Wave > 0) {
            time += "   ·   " + Pick($"Wave {report.Wave}", $"第 {report.Wave} 波");
            if (compact) return time;
        }
        if (!report.Complete) return time;
        if (!compact) time += "   ·   " + Pick($"Damage {report.TotalDamage:N0}", $"总伤害 {report.TotalDamage:N0}");
        return time + "   ·   " + Pick($"Team DPS {report.TeamDps:F1}", $"团队 DPS {report.TeamDps:F1}");
    }

    internal static string Feat(EncounterReportRow row) {
        var awards = row.Awards;
        if ((awards & EncounterTitle.CloseCall) != 0) return Pick("Landed the last hit with one mask left", "只剩一格血，打出了最后一击");
        if ((awards & EncounterTitle.LastStanding) != 0) return Pick("The only one standing at the end", "战斗结束时唯一站着的人");
        if ((awards & EncounterTitle.Healer) != 0) return Pick($"Helped break {row.Rescues} cocoons", $"帮队友破茧 {row.Rescues} 次");
        if ((awards & EncounterTitle.Untouched) != 0) return Pick("Won without taking a hit", "从开战到胜利，一次伤都没受");
        if ((awards & EncounterTitle.Butterfly) != 0) return Pick("Parried at least 3 times without a hit", "未受伤连续格挡至少 3 次");
        return Pick($"{row.Damage:N0} damage, {row.Parries} parries", $"造成 {row.Damage:N0} 伤害，格挡 {row.Parries} 次");
    }
}
