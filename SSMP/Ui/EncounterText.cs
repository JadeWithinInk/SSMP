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

    internal static string Damage(EncounterReport report) =>
        Pick($"Damage {report.TotalDamage:N0}", $"总伤害 {report.TotalDamage:N0}");

    internal static string Summary(EncounterReport report, bool compact) {
        var elapsed = TimeSpan.FromSeconds(report.Seconds);
        var time = $"{(int) elapsed.TotalMinutes:00}:{elapsed.Seconds:00}.{elapsed.Milliseconds / 100}";
        if (report.Wave > 0) {
            time += "   ·   " + Pick($"Wave {report.Wave}", $"第 {report.Wave} 波");
            if (compact) return time;
        }
        if (!report.Complete) return time;
        if (!compact) time += "   ·   " + Damage(report);
        return time + "   ·   " + Pick($"Team DPS {report.TeamDps:F1}", $"团队 DPS {report.TeamDps:F1}");
    }
}
