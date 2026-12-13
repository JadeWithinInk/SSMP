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
        Require(ModVersion.HandshakeVersion != $"{ModVersion.Short}-8mr", "Old peers cannot exchange DPS totals.");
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
        Console.WriteLine("Encounter DPS passed: effective damage, shared clock, waves, pause, retry, final hits and fade.");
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
            Key = 33, Sequence = 6, Amounts = [100], PlayTime = 10f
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
        data.Amounts = [40];
        round.Receive(data);
        data.Amounts = [30];
        round.Receive(data);
        data.Key++;
        data.Amounts = [120];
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
    }
}
