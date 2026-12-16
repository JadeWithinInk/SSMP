extern alias production;

using production::SSMP.Game.Client.Save;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static class PerfectParryCheck {
    private static readonly ParryEnemy Enemy = new("Hall/Knight [1]", 2, 0x81234567fedcba98);
    private static readonly ParryEvent First = new(Enemy, 71, 23, 10f);
    private static readonly ParryEvent Second = new(Enemy, 81, 18, 7.2f);

    internal static void Run() {
        Require(ModVersion.HandshakeVersion != $"{ModVersion.Short}-26mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-27mr", "Projectile parries require older rules.");
        CheckWire();
        CheckWindow();
        CheckSettlement();
        CheckTwoGuests();
        Console.WriteLine("Perfect parry passed: host routing, event time, enemy lives, pairing, duplicates and one strike.");
    }

    private static CoopSaveUpdate Wire(ParryEvent hit, ParryMessage kind, ushort peer, ushort target, ushort partner) {
        var outgoing = hit.Packet(887, "Hall", 4, kind, target, partner);
        outgoing.PlayerId = peer;
        var packet = new Packet();
        outgoing.Copy().WriteData(packet);
        return new(new Packet(packet.ToArray()));
    }

    private static void CheckWire() {
        foreach (var kind in new[] { ParryMessage.Contact, ParryMessage.Reward, ParryMessage.Strike }) {
            var host = kind != ParryMessage.Contact;
            var peer = host ? (ushort) 9 : ParryEvent.Host;
            var wire = Wire(First, kind, 3, 8, peer);
            Require(wire.TargetId == 8 && wire.PlayerId == 3 && wire.Part == (ushort) kind &&
                ParryEvent.Read(wire, 887, "Hall", 4, out var hit, out var other) && other == peer && hit == First,
                "Parry contact changed on the wire.");
            Require(ParryEvent.Route(wire.Part, host, !host) && !ParryEvent.Route(wire.Part, !host, host) &&
                !ParryEvent.Route(wire.Part, false, false) && !ParryEvent.Route(wire.Part, true, true),
                "A client awarded silk or an authority accepted its own contact.");
            Require(!ParryEvent.Read(wire, 887, "Hall", 5, out _, out _) &&
                !ParryEvent.Read(wire, 886, "Hall", 4, out _, out _) &&
                !ParryEvent.Read(wire, 887, "Gate", 4, out _, out _), "A result crossed a room or session.");
        }
        foreach (var invalid in new[] {
            First with { Run = 0 }, First with { Time = float.NaN }, First with { Serial = 0 },
            First with { Enemy = Enemy with { Path = "" } }, First with { Enemy = Enemy with { Path = new string('a', 1025) } }
        }) {
            var data = Wire(invalid, ParryMessage.Contact, 7, 3, ParryEvent.Host);
            Require(!ParryEvent.Read(data, 887, "Hall", 4, out _, out _), "Malformed parry accepted.");
        }
        Require(!ParryEvent.Route(33, true, false) &&
            !ParryEvent.Read(Wire(First, ParryMessage.Contact, 4, 5, 7), 887, "Hall", 4, out _, out _),
            "A client selected its own partner.");
    }

    private static void CheckWindow() {
        var host = new PerfectParry();
        static bool Open(ushort a, ushort b) => a != b;
        ParryPair? Send(ushort id, ParryEvent hit, float offset, float now = 10.42f, int instance = 55) =>
            host.Match(id, hit, instance, offset, now, Open);
        Require(host.Match(2, First, 55, null, 10f, Open) == null && Send(2, First, float.NaN) == null &&
            Send(2, First, .6f) == null && Send(2, First, -1f) == null && Send(1, First, 0) == null,
            "A missing, uncertain or expired timestamp triggered a pair.");
        Require(Send(1, Second, 3) == null && Send(3, Second, 3, instance: 99) == null &&
            Send(4, Second with { Enemy = Enemy with { Sets = 3 } }, 3) == null &&
            Send(5, Second with { Enemy = Enemy with { Deaths = 3 } }, 3) == null &&
            Send(6, Second with { Enemy = Enemy with { Path = "Hall/Knight [2]" } }, 3) == null,
            "A solo, different enemy, recycled body or new phase was paired.");
        host.Clear(9);
        Require(Send(2, Second, 3) == null && Send(1, First, 0, 10.78f) is { First.Peer: 1, Second.Peer: 2 },
            "Arrival order or transport delay changed the parry order.");
        Require(Send(1, First, 0, 10.8f) == null && Send(2, Second, 3, 10.81f) == null &&
            Send(3, First, 0, 10.82f) == null, "Repeated contacts or a third player reused a matched hit.");
        host.Clear(9);
        Require(Send(1, First, 0) == null && Send(2, Second with { Time = 10.301f }, 0) == null,
            "The 300 ms window was widened by latency.");
        host.Clear(9);
        Require(Send(1, First, 0) == null &&
            Send(2, Second with { Time = 10.3f }, 0) is { First.Peer: 1, Second.Peer: 2 },
            "The 300 ms boundary was excluded.");
        host.Clear(9);
        Require(Send(1, First, 0) == null && host.Match(2, Second, 55, 3, 10.4f, (_, _) => false) == null,
            "A pair crossed a wall.");
        host.Forget(1, 10.45f);
        Require(Send(1, First, 0, 10.5f) == null && Send(3, First, 0, 10.6f) is { First.Peer: 3, Second.Peer: 2 },
            "A departing player stole another pair.");
        host.Clear(10.7f);
        Require(Send(1, First, 0, 10.8f) == null && Send(2, Second, 3, 10.9f) == null,
            "A pre-reset parry survived.");
    }

    private static void CheckSettlement() {
        var host = new PerfectParry();
        var guest = new PerfectParry();
        Require(host.Remember(First, 22) && guest.Remember(Second, 77), "Parry was not remembered.");
        Require(host.Match(ParryEvent.Host, First, 22, 0, 10f, (_, _) => true) == null, "Unpaired local reward.");
        var pair = host.Match(3, Second, 22, 3f, 10.4f, (_, _) => true)!.Value;
        var data = Wire(pair.Second.Contact, ParryMessage.Strike, 1, 3, pair.First.Peer);
        Require(ParryEvent.Read(data, 887, "Hall", 4, out var result, out var other) && other == ParryEvent.Host &&
            result == Second, "The host participant was not identified.");
        Require(!guest.Redeem(First, 1, 7.45f, out _) &&
            !guest.Redeem(result with { Serial = 19 }, 1, 7.45f, out _) &&
            !guest.Redeem(result with { Enemy = Enemy with { Sets = 4 } }, 1, 7.45f, out _) &&
            host.Redeem(pair.First.Contact, 3, 10.41f, out var first) && first == 22 &&
            guest.Redeem(result, 1, 7.5f, out var second) && second == 77 &&
            !host.Redeem(pair.First.Contact, 3, 10.5f, out _) && !guest.Redeem(result, 1, 7.61f, out _),
            "Unmatched or repeated awards paid twice or used a foreign instance.");
        Require(guest.Remember(Second, 77) && !guest.Redeem(Second, 1, 11f, out _), "Stale replay paid out.");
        guest.Remember(Second, 77);
        guest.Forget(1, 7.3f);
        Require(!guest.Redeem(Second, 1, 7.4f, out _), "An old award survived room re-entry.");
    }

    private static void CheckTwoGuests() {
        var host = new PerfectParry();
        var guests = new Dictionary<ushort, PerfectParry> { [3] = new(), [7] = new() };
        Require(guests[3].Remember(First, 42) && !guests[3].Remember(First, 42) && guests[7].Remember(Second, 83),
            "A guest recorded a duplicate contact.");
        Require(host.Match(7, Second, 56, 3, 10.21f, (_, _) => true) == null, "One guest paired alone.");
        var pair = host.Match(3, First, 56, 0, 10.32f, (_, _) => true)!.Value;
        var silk = 0;
        var strikes = 0;
        pair.Award((player, other, kind) => {
            var data = Wire(player.Contact, kind, 1, player.Peer, other);
            Require(ParryEvent.Read(data, 887, "Hall", 4, out var contact, out var partner) &&
                partner == (player.Peer == 3 ? 7 : 3), "A guest received the host as its partner.");
            var ledger = guests[data.TargetId];
            for (var copy = 0; copy < 2; copy++) {
                if (!ledger.Redeem(contact, partner, contact.Time + .5f, out var instance)) continue;
                silk++;
                if (kind != ParryMessage.Strike) continue;
                Require(data.TargetId == 7 && instance == 83, "The earlier guest or the wrong enemy struck.");
                strikes++;
            }
        });
        Require(silk == 2 && strikes == 1, "Guest pair did not earn exactly two silk and one strike.");
        Require(!ParryEvent.Read(Wire(First, ParryMessage.Strike, 1, 3, 3), 887, "Hall", 4, out _, out _),
            "A player paired with itself.");
    }

    private static void Require(bool ok, string reason) {
        if (!ok) throw new InvalidOperationException(reason);
    }
}
