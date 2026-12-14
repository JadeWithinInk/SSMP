extern alias production;

using production::SSMP.Game.Client.Save;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;

namespace ProtocolCheck;

internal static class SharedGuardCheck {
    internal static void Run() {
        var ledger = new SharedGuard();
        var swing = new GuardAttack("Knight[1]/Slash", 3, "Slash", 102, 42, 2, 1, 1);
        var shot = new GuardAttack("#Throw3/4|Hit", 3, "", 0, 0, 0, 2, 1);
        CheckWire(swing);
        CheckWire(shot);
        bool Receive(ulong serial, GuardAttack attack, float? offset = 1, float sent = 4, float now = 5.05f,
            ushort peer = 8) => ledger.Receive(attack, peer, 37, serial, sent, offset, .25f, now);
        bool Blocks(GuardAttack attack, float localAge = .33f, float now = 5.08f, bool near = true) =>
            ledger.Consume(attack, localAge, now, id => id == 8 && near);

        Require(!Receive(1, swing, null) && !Receive(1, swing, float.NaN) && !Receive(1, swing, sent: 3) &&
            !Receive(1, swing, sent: 4.2f) && !Receive(0, swing) && !Receive(1, swing with { Step = 0 }) &&
            !Receive(1, swing with { Leader = 0 }) && !Receive(1, shot with { Visit = 0 }) &&
            !Receive(1, shot with { Damage = 0 }), "An uncertain clock, identity or invalid event armed a block.");
        Require(!Blocks(swing) && Receive(1, swing) && !Receive(1, swing), "A parry must arrive before the hit.");
        foreach (var unrelated in new[] {
            swing with { Path = "Knight[2]/Slash" }, swing with { Path = "Knight[1]/Body" },
            swing with { Visit = 4 }, swing with { State = "Double Slash" }, swing with { Step = 103 },
            swing with { Leader = 43 }, swing with { Life = 3 }, swing with { Damage = 2 },
            swing with { Hazard = 2 }, shot
        }) {
            Require(!Blocks(unrelated), $"Unrelated hit blocked: {unrelated}");
        }
        Require(!Blocks(swing, localAge: 1f) && Blocks(swing) && !Blocks(swing) &&
            !Receive(1, swing, peer: 7) && !Receive(2, swing) && !Blocks(swing),
            "Two parries, duplicated contacts or a different activation granted extra immunity.");
        Require(Receive(3, shot) && !Blocks(shot with { Path = "#Throw3/5|Hit" }) && Blocks(shot),
            "A consecutive throw reused the previous projectile's identity.");
        Require(!Receive(2, shot) && !Blocks(shot, now: 5.3f), "A late duplicate restored a consumed block.");

        ledger.Clear();
        Require(Receive(1, swing) && !Blocks(swing, now: 5.19f) && !ledger.Pending, "Transit time extended the block.");
        Require(Receive(2, swing) && !Blocks(swing, near: false) && !Blocks(swing),
            "A player moved away at impact, then reused a block.");
        Require(Receive(3, shot), "Missing contact.");
        ledger.Forget(8);
        Require(!Blocks(shot), "A disconnected player's guard was retained.");
        Require(Receive(1, swing), "First parry after reconnect was discarded.");
        ledger.Clear();
        Require(!Blocks(swing), "A disabled action or room change kept a pending guard.");
        Console.WriteLine("Shared guard passed: same swing or throw only, source, clock, age, duplicates, distance and reset.");
    }

    private static void CheckWire(GuardAttack hit) {
        var packet = new Packet();
        new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.CoopGuard, PlayerId = 8, TargetId = 3, Key = 119, Scene = "Room",
            Sequence = 45, PlayTime = 4f, ObjectPath = hit.Path, StateName = hit.State, Part = hit.Life,
            Values = [.25f], Amounts = [37, hit.Visit, hit.Step, unchecked((int) hit.Leader), hit.Damage, hit.Hazard]
        }.Copy().WriteData(packet);
        var update = new CoopSaveUpdate(new Packet(packet.ToArray()));
        Require(update is {
            Kind: CoopSaveUpdateKind.CoopGuard, PlayerId: 8, TargetId: 3, Key: 119, Scene: "Room",
            Sequence: 45, PlayTime: 4f, Values: [.25f], Amounts: [37, var visit, var step, var run, var damage, var hazard]
        } &&
            hit == new GuardAttack(update.ObjectPath, visit, update.StateName, step, unchecked((uint) run),
                update.Part, damage, hazard), "Guard identity or recipient changed in transit.");
    }

    private static void Require(bool ok, string reason) {
        if (!ok) throw new InvalidOperationException(reason);
    }
}
