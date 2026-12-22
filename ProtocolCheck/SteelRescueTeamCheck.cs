using SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class SteelRescueTeamCheck {
    internal static void Run() {
        var team = new SteelRescueTeam([1, 2]);
        Expect(false, team.IsWiped([1, 2], []), "first death with both teammates alive");
        Expect(false, team.IsWiped([1, 2], [2]), "one teammate is still alive or only knocked out");
        Expect(false, team.IsWiped([1, 2, 3], [1, 2]), "a newly checked teammate is still alive");
        Expect(true, team.IsWiped([1, 2, 3], [3, 2, 1, 1]), "all teammates fell, including the late joiner");

        team = new SteelRescueTeam([1, 2]);
        Expect(false, team.IsWiped([1], [1]), "a survivor left instead of falling");
        Expect(false, team.IsWiped([1, 2], [1, 2]), "a departed connection ID cannot settle the old wait");

        team = new SteelRescueTeam([1, 2]);
        team.MemberLeft(2);
        Expect(false, team.IsWiped([1, 2], [1, 2]), "departure between local updates");
        Expect(false, new SteelRescueTeam([]).IsWiped([], []), "an empty team is not a co-op wipe");

        team = new SteelRescueTeam([1, 2]);
        Expect(false, team.ConfirmsWipe(7, [1, 2], 1, [2], ["6"]), "a wipe from a previous rescue");
        Expect(false, team.ConfirmsWipe(7, [1, 2], 1, [65538], ["7"]), "an invalid or missing teammate ID");
        Expect(true, team.ConfirmsWipe(7, [1, 2], 1, [2], ["7"]), "the last player died directly instead of offering a cocoon");
        CheckRepeatedRescue();
        CheckCrossingLosses();
        CheckOtherMembers();
        CheckIncompleteReport();
        Console.WriteLine("Rescue loss reports and Steel Soul rescue team passed.");
    }

    private const ulong Local = 0xe2345678UL << 32;
    private const ulong Other = 0x12345678UL << 32;

    private static void CheckRepeatedRescue() {
        var last = new CoopSave(0);
        var victim = new CoopSave(1);
        last.Connect(victim);
        victim.Connect(last);
        victim.WaitForRescue(Local + 7);
        last.SeeOffer(victim, Local + 7);
        var late = last.ReportLoss();
        victim.WaitForRescue(Local + 8);
        victim.ReceiveLoss(last, late);
        Expect(false, victim.RescueEnded, "a late lethal report for cocoon 7 ended rescue 8");
        Expect(false, victim.Sent.Any(), "a stale report was passed on as a new death");

        last.SeeOffer(victim, Local + 8);
        var current = last.ReportLoss();
        current.Scene = "OtherRoom";
        victim.ReceiveLoss(last, current);
        victim.ReceiveLoss(last, current);
        Expect(true, victim.RescueEnded && victim.Sent.Count == 1, "current cross-room report should settle once");

        victim.WaitForRescue(Local + 8, steel: true);
        victim.ReceiveLoss(last, late);
        Expect(false, victim.RescueEnded, "old Steel Soul report");
        victim.ReceiveLoss(last, current);
        Expect(true, victim.RescueEnded, "current Steel Soul report");
    }

    private static void CheckCrossingLosses() {
        foreach (var lethal in new[] { false, true }) {
            var first = new CoopSave(0);
            var second = new CoopSave(1);
            first.Connect(second);
            second.Connect(first);
            first.WaitForRescue(Other + 3, lethal);
            second.WaitForRescue(Local + 8, lethal);
            first.SeeOffer(second, Local + 8, lethal);
            second.SeeOffer(first, Other + 3, lethal);
            Expect(true, first.AllOthersDown && second.AllOthersDown, "simultaneous offers still settle locally");
            first.ReceiveLoss(second, second.ReportLoss(lethal));
            second.ReceiveLoss(first, first.ReportLoss(lethal));
            Expect(true, first.RescueEnded && second.RescueEnded, "crossing lethal or non-lethal reports");
        }
    }

    private static void CheckOtherMembers() {
        var last = new CoopSave(0);
        var victim = new CoopSave(1);
        var third = new CoopSave(2);
        last.Connect(victim);
        last.Connect(third);
        victim.Connect(last);
        victim.Connect(third);
        victim.WaitForRescue(Local + 8);
        last.SeeOffer(third, Local + 8);
        last.SeeOffer(victim, Local + 7);
        var old = last.ReportLoss();
        last.SeeOffer(victim, Local + 8);
        victim.ReceiveLoss(last, last.ReportLoss());
        Expect(false, victim.RescueEnded, "a third player is still standing here");
        victim.SeeOffer(third, Local + 8);
        victim.ReceiveLoss(last, old);
        Expect(false, victim.RescueEnded, "a teammate's key must not override an old local key");
        victim.ReceiveLoss(last, last.ReportLoss());
        Expect(true, victim.RescueEnded, "current key among other players' keys");
    }

    private static void CheckIncompleteReport() {
        var last = new CoopSave(3);
        var relay = new CoopSave(0);
        var victim = new CoopSave(1);
        var third = new CoopSave(2);
        last.Connect(relay);
        relay.Connect(last);
        relay.WaitForRescue(Other + 2);
        last.SeeOffer(relay, Other + 2);
        victim.Connect(relay);
        victim.WaitForRescue(Local + 8);
        relay.ReceiveLoss(last, last.ReportLoss());
        victim.ReceiveLoss(relay, relay.Sent.Dequeue());
        Expect(true, victim.RescueEnded, "a relay sent before seeing any offers");

        relay.Connect(third);
        relay.SeeOffer(third, Other + 7);
        victim.WaitForRescue(Local + 9);
        victim.ReceiveLoss(relay, relay.ReportLoss());
        Expect(true, victim.RescueEnded, "a relay has only an unknown player's offer");
        relay.Connect(victim);
        victim.Connect(third);
        victim.SeeOffer(third, Other + 7);
        victim.WaitForRescue(Local + 10, lethal: false);
        relay.SeeOffer(victim, Local + 10, lethal: false);
        victim.ReceiveLoss(relay, relay.ReportLoss());
        Expect(true, victim.RescueEnded, "a lethal report omits the non-lethal victim");

        relay.SeeOffer(third, Local + 7);
        victim.WaitForRescue(Local + 11);
        victim.ReceiveLoss(relay, relay.ReportLoss());
        Expect(true, victim.RescueEnded, "a known teammate's key shares the local prefix");
    }

    private static void Expect(bool expected, bool actual, string scenario) {
        if (expected != actual) throw new InvalidOperationException($"Rescue: {scenario}");
    }
}
