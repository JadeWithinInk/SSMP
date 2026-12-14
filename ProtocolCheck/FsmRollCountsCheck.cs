extern alias production;

using production::SSMP.Game.Client.Save;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static class FsmRollCountsCheck {
    public static void Run() {
        WallClingerRollCheck.Run();
        AimSpreadCheck.Run();
        const int attack = 1, spike = 2, attackTell = 3, counterTell = 4, passive = 5, nestedAttack = 6;
        HashSet<int> hunter = [attack, attackTell, nestedAttack];
        HashSet<int> counter = [spike, counterTell];

        List<int> atEntry = [attack, 3, spike, 9, attackTell, 6, passive, 2, nestedAttack, 4];
        List<int> now = [attack, 5, spike, 10, attackTell, 7, counterTell, 1, passive, 8, nestedAttack, 5];
        var host = FsmRollCounts.Decode(atEntry);
        var guest = FsmRollCounts.Decode(atEntry);
        var hostSpike = FsmRollCounts.NextTellName(host, attackTell, "Hunter", "Attack");
        var hostCounter = FsmRollCounts.NextTellName(host, counterTell, "Hunter", "Counter");
        var guestCounter = FsmRollCounts.NextTellName(guest, counterTell, "Hunter", "Counter");
        FsmRollCounts.ReplaceOwned(guest, counter, now);
        var guestSpike = FsmRollCounts.NextTellName(guest, attackTell, "Hunter", "Attack");
        Require(hostCounter == guestCounter && hostSpike == guestSpike && guestSpike == "Hunter>Attack>7",
            "An intervening counter correction must leave the pending spike's summon name unchanged.");

        var hostStep = FsmRollCounts.Encode(host);
        Require(FsmRollCounts.SameOwned(hunter, hostStep, FsmRollCounts.Encode(guest)),
            "A sibling's different step must not make an identical attack miss.");
        guest[nestedAttack]++;
        Require(!FsmRollCounts.SameOwned(hunter, hostStep, FsmRollCounts.Encode(guest)),
            "A queued step must detect a diverged nested action.");
        FsmRollCounts.ReplaceOwned(guest, hunter, hostStep);
        Require(FsmRollCounts.SameOwned(hunter, hostStep, FsmRollCounts.Encode(guest)) &&
            guest[spike] == 10 && guest[counterTell] == 1 &&
            guest[passive] == 2, "Correcting a queued step must restore only the attack and its nested rolls.");
        FsmRollCounts.ReplaceOwned(guest, hunter, []);
        Require(!guest.ContainsKey(attackTell) && !guest.ContainsKey(nestedAttack) && guest[counterTell] == 1,
            "Missing owned rolls must reset to zero without discarding sibling summons.");

        var snapshot = FsmRollCounts.AtStateEntry(hunter, atEntry, now);
        Require(snapshot.SequenceEqual(new[] { attack, 3, spike, 10, attackTell, 6, counterTell, 1, passive, 8,
            nestedAttack, 4 }), "A room snapshot must combine entry-time owned counts with current passive counts.");

        guest[spike] = 99;
        guest[7] = 1;
        FsmRollCounts.RestoreSnapshot(guest, counter, null, snapshot);
        Require(guest[attackTell] == 6 && guest[nestedAttack] == 4 && guest[passive] == 8 && guest[spike] == 99 &&
            !guest.ContainsKey(7), "Entry must restore passive counts and leave siblings for their own snapshots.");
        guest[attackTell]++;
        guest[passive] = 4;
        FsmRollCounts.RestoreSnapshot(guest, counter, hunter, snapshot);
        Require(guest[attackTell] == 7 && guest[passive] == 8 && guest[spike] == 99,
            "A state already played locally must retain subsequent rolls and still receive current passive counts.");

        Require(ModVersion.HandshakeVersion.Split('-')[^1].Contains('r'), "The handshake must advertise per-machine rolls.");
        Console.WriteLine("FSM roll counts passed: climb, aim spread, retargeting, summons, correction and snapshots.");
    }

    private static void Require(bool condition, string message) {
        if (!condition) {
            throw new InvalidOperationException(message);
        }
    }
}
