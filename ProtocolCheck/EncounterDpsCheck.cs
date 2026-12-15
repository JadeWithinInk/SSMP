extern alias production;

using production::SSMP.Game.Client;
using production::SSMP.Game.Client.Save;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static class EncounterDpsCheck {
    private static void Require(bool ok, string reason) {
        if (!ok) throw new Exception(reason);
    }

    internal static void Run() {
        Require(ModVersion.HandshakeVersion != $"{ModVersion.Short}-9mr" &&
                ModVersion.HandshakeVersion != $"{ModVersion.Short}-10mr", "Old peers cannot exchange battle reports.");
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
        CheckReport();
        CheckIncomplete();
        CheckWipe();
        CheckShortcut();
        Console.WriteLine("Encounter DPS passed: shared clock, waves, retry, highlights, cheers and timed map taps.");
    }

    private static void CheckShortcut() {
        var key = new EncounterShortcut();
        bool Frame(double now, bool ready = true, bool listen = true, bool down = false, bool held = false,
            bool up = false) => key.Tick(now, ready, listen, down, held, up);

        Require(!Frame(0, false, false) && !key.Started && !Frame(15, held: true) && key.Remaining == 1 &&
                !Frame(15.03, up: true) && !Frame(15.4), "Cinematic or pre-held key activated the report.");
        Require(!Frame(16, false, down: true, held: true) && !Frame(16.09, false, up: true) &&
                !Frame(16.4, false) && Frame(16.5) && key.Closed && !Frame(16.6, down: true, up: true) &&
                !Frame(17), "Quick map control handoff lost a tap or reopened the report.");

        key = new EncounterShortcut();
        Require(!Frame(0, down: true, held: true) && !Frame(.3, up: true) && !Frame(.6),
            "Holding the map opened a report.");
        Require(!Frame(1, down: true, held: true) && !Frame(1.08, up: true) &&
                !Frame(1.2, down: true, held: true) && !Frame(1.28, up: true) && !Frame(1.6),
            "A double tap opened a report.");
        Require(!Frame(2, down: true, up: true) && !Frame(2.1, false, false) && !Frame(2.4) &&
                !Frame(3, down: true, up: true) && !Frame(4) && key.Remaining == .5f,
            "Lost focus or stalled control retained a pending tap.");
        Require(!Frame(7.7, down: true, held: true) && !Frame(7.8, up: true) &&
                !Frame(8) && key.Closed && key.Remaining == 0 && !Frame(9, down: true, up: true) && !Frame(10),
            "Pending or late tap escaped the deadline.");

        key = new EncounterShortcut();
        Require(!Frame(0) && !Frame(7.95, down: true, held: true) && !Frame(8.01, up: true) && key.Closed,
            "Release after expiry opened the report.");
        key = new EncounterShortcut();
        Require(!Frame(0) && !Frame(1, false, false) && !Frame(9, false, false) && key.Closed,
            "A blocked UI extended the deadline.");
        key = new EncounterShortcut();
        Frame(0, down: true, up: true);
        key.Close();
        Require(!Frame(.4), "Manual review or another fight did not cancel the pending tap.");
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
            Key = 33, Sequence = 6, Amounts = [100, 0, 0, 0, 0, 0, 24], PlayTime = 10f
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
        Require((late.Report!.Rows[0].Awards & EncounterTitle.Untouched) == 0, "Late player earned a full-round title.");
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
        a.Tick(2, data => b.Receive(Wire(data, 1)));
        b.Tick(2, data => a.Receive(Wire(data, 2)));
        a.Tick(0, data => b.Receive(Wire(data, 1)));
        Require(a.Report == null && b.Report == null, "Live totals appeared as a final report.");
        a.FinalBlow(true);
        a.Tick(2, data => b.Receive(Wire(data, 1)), true);
        var partial = a.Report!;
        a.Shortcut.Tick(10, true, true, false, false, false);
        Require(partial.TotalDamage == 0 && partial.TeamDps == 0 && partial.Highlight == null &&
                partial.Rows.All(r => r.Share == 0) && !partial.MutualRescue && !a.TryCheer(partial.Rows[1]),
            "An incomplete report showed team totals, an award or a missing player's cheer.");
        Require(!partial.Complete && partial.Rows.All(row => row.Awards == EncounterTitle.None),
            "Incomplete team earned titles before the final totals arrived.");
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
        a.Shortcut.Tick(18, true, true, false, false, false);
        Require(a.Shortcut.Closed && report.TotalDamage == 120 && report.TeamDps == 30 &&
                report.Highlight == first && report.MutualRescue, "Late totals restarted the window or lost the highlight.");
        Require(!a.TryCheer(first) && !a.TryCheer(b.Report!.Rows[1]) && a.TryCheer(second) &&
                !a.TryCheer(second) && a.Cheered == second.Name, "Invalid, stale or duplicate cheer accepted.");
        Require(report.Complete && report.Victory && !report.Arena && report.Seconds == 4 &&
                first.Local && !second.Local && first.Share == .5 && second.Share == .5 && second.Dps == 15 &&
                first.Damage == 60 && second.Damage == 60 && first.Parries == 3 && second.Parries == 3 &&
                first.Rescues == 1 && second.Rescues == 1 && second.Downs == 2 && second.Hits == 2,
            "Report counters, shares, assisted rescue or terminal clock incorrect.");
        Require(first.Awards == (EncounterTitle.Untouched | EncounterTitle.Healer | EncounterTitle.LastStanding |
                EncounterTitle.CloseCall | EncounterTitle.Butterfly) && second.Awards == EncounterTitle.Healer &&
                b.Report!.Rows[1].Awards == first.Awards, "Missing or duplicated awards, ties or broken parry streak.");
    }

    private static void CheckIncomplete() {
        var round = new EncounterRound("A", "Boss", 8, "A", "a");
        round.Add(2, "B", "b");
        var packet = new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.EncounterDps, Scene = "A", ObjectPath = "Boss", PlayerId = 2,
            Sequence = 8, Key = 12, PlayTime = 1, Amounts = [5, 1, 1, 2, 1, 1, 24]
        };
        round.Receive(packet);
        packet.Part = 1;
        foreach (var totals in new List<int>[] {
            [99], [99, 0, 1, 2, 1, 1, 24], [99, 1, 1, 2, 1, 2, 24], [99, 1, 1, 2, -1, 1, 24],
            [99, 1, 1, 2, 1, 1, 28], [99, 1, 1, 2, 1, 1, 32]
        }) {
            packet.Amounts = totals;
            round.Receive(packet);
        }

        round.Leave(2);
        packet.Amounts = [99, 1, 1, 2, 1, 1, 24];
        round.Receive(packet);
        round.Finish();
        var report = round.Report!;
        Require(!report.Complete && report.Rows[1].Damage == 5 && !report.Rows[1].Complete &&
                report.Rows.All(row => row.Awards == EncounterTitle.None), "Malformed totals or recycled player earned titles.");
        var retry = new EncounterRound("A", "Boss", 9, "A", "a");
        retry.Add(2, "B", "b");
        retry.Receive(packet);
        retry.Finish();
        Require(!retry.Report!.Complete && retry.Report.Rows[1].Damage == 0, "Final totals crossed round boundary.");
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
                row.Hits == 0 && row.Downs == 1 && row.Rescues == 0 && row.Parries == 0 && row.Awards == EncounterTitle.None,
            "Wipe awarded victory, changed counters, or divided by zero.");
    }
}
