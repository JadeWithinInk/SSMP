extern alias production;

using production::SSMP.Game.Client;
using production::SSMP.Game.Client.Save;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Ui;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static class EncounterDpsCheck {
    private static void Require(bool ok, string reason) {
        if (!ok) throw new Exception(reason);
    }

    internal static void Run() {
        Require(ModVersion.HandshakeVersion != $"{ModVersion.Short}-9mr" &&
                ModVersion.HandshakeVersion != $"{ModVersion.Short}-10mr" &&
                ModVersion.HandshakeVersion != $"{ModVersion.Short}-19mr", "Old peers cannot exchange battle reports.");
        Require(EncounterDamage.Credited(10, 19, true, false, false) == 10 &&
                EncounterDamage.Credited(12, 4, null, true, false) == 4 &&
                EncounterDamage.Credited(12, 4, null, false, false) == 0 &&
                EncounterDamage.Credited(12, 4, false, true, false) == 0 &&
                EncounterDamage.Credited(12, 4, true, true, true) == 0 &&
                EncounterDamage.Credited(0, 7, true, true, false) == 0 &&
                EncounterDamage.Credited(7, -1, true, true, false) == 0, "Invalid local damage attribution.");
        Require(!EncounterRound.CanEnterArena(false, false, -1, false) &&
                !EncounterRound.CanEnterArena(true, false, 0, false) &&
                !EncounterRound.CanEnterArena(true, true, -1, false) &&
                !EncounterRound.CanEnterArena(true, true, 0, true) &&
                EncounterRound.CanEnterArena(true, true, 0, false) &&
                EncounterRound.CanEnterArena(true, true, 4, false), "Arena counted an observer, intro or old victory.");
        CheckTiming();
        CheckTeam();
        CheckRetry();
        CheckDelayedEntry();
        CheckQuickWin();
        CheckReportEntry();
        CheckReport();
        CheckIncomplete();
        CheckWipe();
        CheckSummaryTimer();
        Console.WriteLine("Encounter DPS passed: shared clock, waves, retry, team totals, incomplete reports and summary timing.");
    }

    private static void CheckReportEntry() {
        var empty = new BattleReportView(true, null);
        Require(empty.Visible && empty.Report == null, "Online pause menu hides Last battle before the first result.");
        var report = new EncounterReport("Room", "Boss", false, true, 10, [("You", new EncounterStats(), true)]);
        var ready = new BattleReportView(true, report);
        Require(ready.Visible && ready.Report == report, "Last battle did not show the current result.");
        var offline = new BattleReportView(false, report);
        Require(!offline.Visible && offline.Report == null, "Offline menu retained a previous session's result.");
    }

    private static void CheckSummaryTimer() {
        var timer = new EncounterSummaryTimer();
        timer.Tick(0, false);
        timer.Tick(15, false);
        Require(!timer.Started && !timer.Closed, "Summary expired before control returned.");
        timer.Tick(16, true);
        Require(timer.Started && timer.Remaining == 1, "Summary did not start at full duration.");
        timer.Tick(17, false);
        timer.Tick(20, true);
        Require(timer.Remaining == .5f, "Temporary HUD suppression extended the summary.");
        timer.Tick(23.99, true);
        Require(!timer.Closed && timer.Remaining > 0, "Summary ended before eight seconds.");
        timer.Tick(24, false);
        timer.Tick(25, true);
        Require(timer.Closed && timer.Remaining == 0, "Summary outlived its deadline or reopened.");

        timer = new EncounterSummaryTimer();
        timer.Close();
        timer.Tick(1, true);
        Require(!timer.Started && timer.Closed && timer.Remaining == 0, "Cancelled summary started after review.");
    }

    private static void CheckTiming() {
        var round = new EncounterRound("A", EncounterRound.Title, 1, "local", "a");
        void Solo(float seconds) => round.Tick(seconds, _ => throw new Exception("Unexpected multiplayer traffic."));
        round.Record(40);
        Solo(2);
        round.Promote("BattleScene:trial");
        round.Promote("Boss");
        Solo(0);
        Require(round.Id == "BattleScene:trial" && round.Rows.Single().Dps == 20, "Changed phase or pause reset the fight.");
        round.Record(60);
        Solo(3);
        round.Finish();
        round.Record(777);
        Solo(0);
        Require(!round.Running && round.Rows.Single() == ("local", 20d, true), "End of encounter kept counting.");
        Solo(8);
        round.Finish();
        Require(round.Opacity == 1, "Result disappeared too early.");
        Solo(.25f);
        Require(round.Opacity == .5f, "Missing fade.");
        Solo(.25f);
        Require(round.Opacity == 0, "Result lingered.");
    }

    private static CoopSaveUpdate Wire(CoopSaveUpdate update, ushort sender) {
        var packet = new Packet();
        update.PlayerId = sender;
        update.Copy().WriteData(packet);
        return new CoopSaveUpdate(new Packet(packet.ToArray()));
    }

    private static void CheckTeam() {
        var scores = Enumerable.Range(0, 4).Select(i =>
            new EncounterRound("Town", "Boss", (ulong) i + 1, $"p{i}", $"key{i}")).ToArray();
        for (ushort i = 0; i < scores.Length; i++) {
            for (ushort j = 0; j < scores.Length; j++) {
                if (i != j) scores[i].Add(j, $"p{j}", $"key{j}");
            }

            scores[i].Record((i + 1) * 100);
        }

        var queue = new List<CoopSaveUpdate>();
        void Step(float seconds) {
            for (ushort i = 0; i < scores.Length; i++) {
                scores[i].Tick(seconds, data => queue.Add(Wire(data, i)));
            }

            queue.Reverse();
            foreach (var update in queue) {
                scores[update.TargetId].Receive(update);
                scores[update.TargetId].Receive(update);
            }

            queue.Clear();
        }

        Step(1);
        Step(0);
        Step(0);
        Step(4);
        scores[2].Down();
        scores[3].Down();
        scores[0].Help(2, 125);
        scores[0].Help(3, 241);
        scores[1].Help(2, 125);
        scores[1].Help(2, 125);
        scores[1].ConfirmRescue(3, 241);
        scores[0].ConfirmRescue(3, 241);
        scores[3].Revived();
        foreach (var helper in scores.Take(2)) {
            helper.ConfirmRescue(2, 125);
            helper.ConfirmRescue(2, 125);
        }

        scores[2].Revived();
        Step(0);
        for (var i = 0; i < scores.Length; ++i) {
            var score = scores[i];
            Require(score.Rows.Count == 4 && score.Rows[0] == ($"p{i}", 20d * (i + 1), true),
                "Invalid roster, local marker or clock.");
            score.Record(50);
            score.Tick(i, _ => { });
            score.Finish();
        }

        Step(0);
        Step(.25f);
        foreach (var score in scores) {
            Require(score.Report is { Complete: true } report &&
                    report.Rows.OrderBy(row => row.Name).Select(row => row.Rescues).SequenceEqual([2, 1, 0, 0]),
                "Four-player assist counts diverged after overlapping cocoons and duplicate confirmations.");
            for (var i = 0; i < scores.Length; i++) {
                Require(score.Rows.Single(r => r.Name == $"p{i}").Dps == (100 * (i + 1) + 50) / 5d,
                    "Late final hit lost, counted twice or divided by a different battle duration.");
            }
        }
    }

    private static void CheckRetry() {
        var round = new EncounterRound("A", "Arena", 7, "local", "a");
        round.Add(2, "partner", "b");
        var data = new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.EncounterDps, PlayerId = 2, Scene = "A", ObjectPath = "Arena",
            Key = 33, Sequence = 6, Amounts = [100, 0, 0, 0, 0, 0, 1], PlayTime = 10f
        };
        round.Receive(data);
        data.Sequence = 7;
        data.Scene = "B";
        round.Receive(data);
        data.Scene = "A";
        data.ObjectPath = "Elsewhere";
        round.Receive(data);
        data.ObjectPath = "Arena";
        data.PlayTime = float.NaN;
        round.Receive(data);
        data.PlayTime = 1;
        data.PlayerId = 3;
        round.Receive(data);
        round.Tick(1, _ => { });
        Require(round.Rows[1].Dps == 0, "Stale room, round or nonparticipant contributed.");
        data.PlayerId = 2;
        data.Amounts[0] = 40;
        round.Receive(data);
        data.Amounts[0] = 30;
        round.Receive(data);
        data.Key++;
        data.Amounts[0] = 120;
        round.Receive(data);
        round.Tick(1, _ => { });
        Require(round.Rows[1].Dps == 20, "Out of order totals, round or echo replaced newer data.");
        round.Leave(2);
        data.Key--;
        round.Receive(data);
        round.Tick(2, _ => throw new Exception("Sent a stale total to a reused player ID."));
        Require(round.Rows[1].Dps == 10, "A replacement connection took over the old slot.");
    }

    private static void CheckQuickWin() {
        var a = new EncounterRound("A", "Boss", 11, "a", "a");
        var b = new EncounterRound("A", "Boss", 12, "b", "b");
        a.Add(2, "b", "b");
        b.Add(1, "a", "a");
        a.Record(5);
        b.Record(8);
        var packets = new List<CoopSaveUpdate>();
        a.Tick(.25f, data => packets.Add(Wire(data, 1)), true);
        b.Tick(.25f, data => packets.Add(Wire(data, 2)), true);
        a.Receive(packets[1]);
        b.Receive(packets[0]);
        a.Tick(.25f, data => b.Receive(Wire(data, 1)));
        b.Tick(.25f, data => a.Receive(Wire(data, 2)));
        a.Tick(.25f, _ => { });
        Require(a.Rows[1].Dps == 32 && b.Rows[1].Dps == 20, "Victory before the first exchange lost damage.");
    }

    private static void CheckDelayedEntry() {
        var early = new EncounterRound("A", "Boss", 3, "early", "a");
        var late = new EncounterRound("A", EncounterRound.Title, 8, "late", "b");
        early.Add(2, "late", "b");
        late.Add(1, "early", "a");
        early.Record(90);
        early.Tick(2, _ => { });
        late.Tick(0, data => early.Receive(Wire(data, 2)));
        early.Tick(0, data => late.Receive(Wire(data, 1)));
        late.Promote("Boss");
        late.Record(12);
        late.Tick(0, data => early.Receive(Wire(data, 2)));
        early.Tick(1, data => late.Receive(Wire(data, 1)));
        late.Tick(1, data => early.Receive(Wire(data, 2)));
        early.Finish();
        late.Finish();
        early.Tick(0, data => late.Receive(Wire(data, 1)));
        late.Tick(0, data => early.Receive(Wire(data, 2)));
        early.Tick(.25f, _ => { });
        Require(early.Rows[1].Dps == 4 && late.Rows[1].Dps == 30 && late.Rows[0].Dps == 4,
            "A late start lost earlier hits or replaced the shared clock.");
        Require(late.Report is { Complete: true, TotalDamage: 102, TeamDps: 34 },
            "Late entry produced incomplete totals or used the wrong duration.");
    }

    private static void CheckReport() {
        var a = new EncounterRound("A", "Boss", 7, "A", "a");
        var b = new EncounterRound("A", "Boss", 9, "B", "b");
        a.Add(2, "B", "b");
        b.Add(1, "A", "a");
        a.Record(60);
        b.Record(40);
        a.Help(2, 15);
        a.Help(2, 15);
        a.ConfirmRescue(2, 14);
        a.ConfirmRescue(2, 15);
        a.Help(2, 15);
        a.ConfirmRescue(2, 15);
        b.ConfirmRescue(1, 12);
        b.Help(1, 12);
        b.ConfirmRescue(1, 12);
        b.Parry();
        b.Parry();
        b.Guard();
        b.Hit();
        b.Parry();
        b.Down();
        b.Down();
        b.Hit();
        b.Revived();
        b.Hit();
        b.Down();
        a.Parry();
        a.Parry();
        a.Parry();
        a.Guard();
        a.Guard();
        a.Tick(2, data => b.Receive(Wire(data, 1)));
        b.Tick(2, data => a.Receive(Wire(data, 2)));
        a.Tick(0, data => b.Receive(Wire(data, 1)));
        Require(a.Report == null && b.Report == null, "Live totals appeared as a final report.");
        a.Tick(2, data => b.Receive(Wire(data, 1)), true);
        var partial = a.Report!;
        a.SummaryTimer.Tick(10, true);
        Require(!partial.Complete && partial.Rows[0].Complete && !partial.Rows[1].Complete &&
                partial.TotalDamage == 0 && partial.TeamDps == 0 && partial.Rows.All(r => r.Share == 0) &&
                !partial.MutualRescue, "Unconfirmed results changed individual status or exposed team totals.");
        b.Record(20);
        b.Tick(2, _ => { }, true);
        CoopSaveUpdate? retransmit = null;
        b.Tick(.5f, data => retransmit = Wire(data, 2));
        Require(retransmit != null, "Final contribution was not retransmitted.");
        a.Receive(retransmit!);
        var report = a.Report!;
        a.Receive(retransmit!);
        a.Tick(1, _ => { });
        Require(ReferenceEquals(report, a.Report) && !ReferenceEquals(report, partial) && partial.Rows[1].Damage == 40,
            "Late packet mutated a snapshot or duplicated a report.");
        var first = report.Rows[0];
        var second = report.Rows[1];
        a.SummaryTimer.Tick(18, true);
        Require(a.SummaryTimer.Closed && report.TotalDamage == 120 && report.TeamDps == 30 && report.MutualRescue,
            "Late totals restarted the summary or lost team results.");
        Require(report.Complete && report.Victory && !report.Arena && report.Seconds == 4 &&
                first.Local && !second.Local && first.Share == .5 && second.Share == .5 && second.Dps == 15 &&
                first.Damage == 60 && second.Damage == 60 && first.Parries == 3 && second.Parries == 3 &&
                first.Guards == 2 && second.Guards == 1 && first.Rescues == 1 && second.Rescues == 1 &&
                second.Downs == 2 && second.Hits == 2,
            "Report counters, shares, assisted rescue or terminal clock incorrect.");
    }

    private static void CheckIncomplete() {
        var round = new EncounterRound("A", "Boss", 8, "A", "a");
        round.Add(2, "B", "b");
        var packet = new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.EncounterDps, Scene = "A", ObjectPath = "Boss", PlayerId = 2,
            Sequence = 8, Key = 12, PlayTime = 1, Amounts = [5, 1, 1, 2, 1, 1, 1]
        };
        round.Receive(packet);
        packet.Part = 1;
        foreach (var totals in new List<int>[] {
            [99], [99, 0, 1, 2, 1, 1, 1], [99, 1, 1, 2, 0, 1, 1], [99, 1, 1, 2, -1, 1, 1],
            [99, 1, 1, 2, 1, 1], [99, 1, 1, 2, 1, 0, 1], [99, 1, 1, 2, 1, -1, 1], [99, 1, 1, 2, 1, 1, 24]
        }) {
            packet.Amounts = totals;
            round.Receive(packet);
        }

        round.Leave(2);
        packet.Amounts = [99, 1, 1, 2, 1, 1, 1];
        round.Receive(packet);
        round.Finish();
        var report = round.Report!;
        Require(!report.Complete && report.Rows[1].Damage == 5 && !report.Rows[1].Complete,
            "Malformed totals or recycled player completed the report.");
        var retry = new EncounterRound("A", "Boss", 9, "A", "a");
        retry.Add(2, "B", "b");
        retry.Receive(packet);
        retry.Finish();
        Require(!retry.Report!.Complete && retry.Report.Rows[1].Damage == 0, "Final totals crossed round boundary.");

        var untracked = new EncounterRound("A", "Boss", 10, "A", "a", reliable: false);
        untracked.Add(2, "B", "b");
        untracked.Record(8);
        untracked.Parry();
        untracked.Down();
        untracked.Tick(1, data => Require(Wire(data, 1).Amounts.SequenceEqual([8, 0, 1, 0, 1, 0, 0]),
            "Unexpected counter layout or reliability flag."), true);
        packet.Sequence = 10;
        untracked.Receive(packet);
        Require(untracked.Report is { Complete: false, TotalDamage: 0, TeamDps: 0 } incomplete &&
                !incomplete.Rows[0].Complete && incomplete.Rows[1].Complete && incomplete.Rows.All(r => r.Share == 0),
            "Missing local health tracking exposed team totals or suppressed the verified player's stats.");
    }

    private static void CheckWipe() {
        var round = new EncounterRound("A", "BattleScene:test", 1, "A", "a");
        round.RecordWave("BattleScene:other", 8);
        round.RecordWave(round.Id, 2);
        round.RecordWave(round.Id, 1);
        round.Down();
        round.Finish(false);
        round.RecordWave(round.Id, 6);
        round.Finish();
        round.ConfirmRescue(2, 1);
        round.Parry();
        round.Revived();
        round.Record(10);
        var report = round.Report!;
        var row = report.Rows.Single();
        Require(!report.Victory && report.Arena && report.Wave == 3 && report.TeamDps == 0 &&
                row.Damage == 0 && row.Share == 0 && row.Dps == 0 &&
                row.Hits == 0 && row.Downs == 1 && row.Rescues == 0 && row.Parries == 0,
            "Wipe awarded victory, changed counters, or divided by zero.");
    }
}
