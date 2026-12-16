extern alias production;

using production::SSMP.Game.Client;
using production::SSMP.Game.Client.Save;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static class SharedGuardCheck {
    private static readonly GuardOffer Basic = new(8, 37, 1, 4f, "");

    internal static void Run() {
        Require(ModVersion.HandshakeVersion != $"{ModVersion.Short}-24mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-25mr", "Incompatible shield messages could mix.");
        var target = new GuardTarget();
        target.Consider(8, 36.1f);
        target.Consider(3, float.NaN);
        Require(target.Peer == null, "An invalid or distant teammate was selected.");
        target.Consider(8, 36f);
        Require(target.Peer == 8, "The six-unit limit was exclusive.");
        target.Consider(3, 4f);
        target.Consider(2, 4f);
        target.Consider(1, 5f);
        Require(target.Peer == 2, "Nearest teammate or deterministic tie break failed.");
        CheckWire();
        CheckTiming();
        CheckSelfGuard();
        CheckLinkedBlock();
        Console.WriteLine("Shared guard passed: consecutive parries, lower health, linked cooldown, receipts, silk and room changes.");
    }

    private static CoopSaveUpdate Wire(GuardOffer offer, ushort from, GuardMessage kind, ushort side = 0) {
        var packet = new Packet();
        var data = offer.Packet(kind, 119, "Room", 3, side).Copy();
        data.PlayerId = from;
        data.WriteData(packet);
        return new(new Packet(packet.ToArray()));
    }

    private static void CheckWire() {
        var packet = Wire(Basic, 3, GuardMessage.Offer);
        Require(packet.TargetId == 8 && GuardOffer.Read(packet, 119, "Room", 3) == (Basic with { Peer = 3 }) &&
            GuardOffer.Read(packet, 118, "Room", 3) == null && GuardOffer.Read(packet, 119, "Other", 3) == null &&
            GuardOffer.Read(packet, 119, "Room", 4) == null, "An offer crossed a session, room or visit.");
        foreach (var bad in new[] {
            Basic with { Serial = 0 }, Basic with { Run = 0 }, Basic with { Sent = float.NaN },
            Basic with { Link = "broken" }, Basic with { Link = Guid.Empty.ToString("N") }
        }) {
            Require(GuardOffer.Read(Wire(bad, 3, GuardMessage.Offer), 119, "Room", 3) == null, "Malformed shield offer.");
        }
        Require(GuardOffer.Read(Wire(Basic, 3, (GuardMessage) 77), 119, "Room", 3) == null &&
            GuardOffer.Read(Wire(Basic, 3, GuardMessage.SelfGuard), 119, "Room", 3) == null &&
            GuardOffer.Read(Wire(Basic, 3, GuardMessage.SelfBlocked), 119, "Room", 3) == null &&
            GuardOffer.Read(Wire(Basic, 3, GuardMessage.Accepted, 1), 119, "Room", 3) == null &&
            GuardOffer.Read(Wire(Basic, 3, GuardMessage.Blocked, 5), 119, "Room", 3) == null, "Invalid shield reply.");
    }

    private static void CheckTiming() {
        var guard = new SharedGuard();
        bool Receive(GuardOffer offer, float now, float? offset = 1f) => guard.Receive(offer, offset, 2f, now);
        Require(!guard.Consume(5f, out _) && !Receive(Basic, 5.1f, null) && !Receive(Basic, 5.1f, float.NaN) &&
            !Receive(Basic, 4.9f) && !Receive(Basic, 5.8f) && !guard.Receive(Basic, 1, 5.05f, 5.1f),
            "Uncertain clocks, pre-reset offers or late messages granted protection.");
        Require(Receive(Basic, 5.2f) && !Receive(Basic, 5.25f) &&
            !Receive(Basic with { Peer = 7, Sent = 4.3f }, 5.35f) &&
            guard.Consume(5.79f, out var used) && used == Basic && !guard.Consume(5.79f, out _),
            "A second player replaced, stacked or reused an active shield.");
        var next = Basic with { Serial = 2, Sent = 4.8f };
        Require(Receive(next, 5.81f) && guard.Consume(5.82f, out _) && !Receive(next, 5.83f),
            "A fresh basic guard was on cooldown or a duplicate restored one.");
        next = Basic with { Serial = 3, Sent = 4.85f };
        Require(Receive(next, 5.92f) && !guard.Consume(6.66f, out _) && guard.Active == null &&
            Receive(next with { Serial = 4, Sent = 5.67f }, 6.68f), "Basic expiry extended or imposed a cooldown.");
        var third = Basic with { Serial = 5, Sent = 8f };
        Require(Receive(third, 9f), "New guard was rejected.");
        guard.Cancel();
        Require(!guard.Consume(9.1f, out _) && !Receive(third, 9.11f), "Lost contact rearmed a shield.");
        guard.Clear();
        Require(Receive(Basic, 5.1f) && guard.Track(Basic, null), "Session reset did not restore guard.");
        guard.Forget(8, 5.2f);
        Require(!guard.Consume(5.21f, out _) && !guard.Reply(Basic, GuardMessage.Blocked, 5.21f, out _) &&
            !Receive(Basic, 5.25f), "A departing peer kept a shield or receipt.");
        guard.Clear();
        guard.Forget(8, 5.2f);
        Require(!Receive(Basic, 5.25f) && Receive(Basic with { Run = 39, Sent = 4.3f }, 5.35f),
            "A quick re-entry restored a stale shield or lost a new one.");
    }

    private static void CheckSelfGuard() {
        var other = new TeammateVitals(3, 9, 1, 3, 9);
        Require(GuardTarget.PreferSelf(3, 0, other) && !GuardTarget.PreferSelf(2, 2, other) &&
            !GuardTarget.PreferSelf(5, 0, other), "Effective health or the partner tie break was ignored.");
        var low = new SharedGuard();
        var partner = new SharedGuard();
        var linked = Basic with { Link = Guid.NewGuid().ToString("N") };
        Require(!low.ProtectSelf(Basic) && low.ProtectSelf(linked) && low.Active is { Self: true } &&
            !low.Receive(Basic, 0, 0, 4.1f) && low.Consume(4.2f, out var used) && used == linked &&
            !low.Consume(4.21f, out _), "Self protection stacked or consumed twice.");
        Require(low.Receive(Basic with { Serial = 2, Sent = 4.25f }, 0, 0, 4.3f) && low.Consume(4.31f, out _) &&
            !low.ProtectSelf(linked with { Serial = 3, Sent = 4.4f }), "Basic and linked cooldowns were coupled.");
        low.Clear(false);
        Require(!low.Receive(linked with { Serial = 4, Sent = 5.99f }, 0, 0, 6.01f) &&
            low.Receive(linked with { Serial = 5, Sent = 6f }, 0, 0, 6.05f) && low.Active is { Self: false } &&
            low.Consume(6.1f, out _) && !low.ProtectSelf(linked with { Serial = 6, Sent = 6.2f }),
            "Linked cooldown was reset by pause or depended on which player parried.");
        var start = GuardOffer.Read(Wire(linked, 3, GuardMessage.SelfGuard), 119, "Room", 3)!.Value;
        var hit = GuardOffer.Read(Wire(linked, 3, GuardMessage.SelfBlocked, 2), 119, "Room", 3)!.Value;
        Require(partner.ObservePartner(start, null, 1, 0, 5.1f) is { HitSide: null, Lease.Until: 6f } &&
            partner.Active == null && partner.ObservePartner(start, null, 1, 0, 5.15f) == null &&
            partner.ObservePartner(hit, 2, 1, 0, 5.3f) is { HitSide: 2 } &&
            partner.ObservePartner(hit, 2, 1, 0, 5.4f) == null &&
            !partner.Reply(hit, GuardMessage.Blocked, 5.4f, out _),
            "Self protection armed the other player, billed twice or recorded a teammate guard.");
        partner.Clear();
        Require(partner.ObservePartner(hit, 2, 1, 0, 5.3f) == null &&
            partner.ObservePartner(start, null, 1, 0, 5.4f) is { HitSide: 2 } &&
            partner.ObservePartner(start, null, 1, 0, 5.5f) == null,
            "Reordered self-block signals lost the charge or replayed the shield.");
        partner.Forget(3, 5.6f);
        Require(partner.ObservePartner(hit, 2, 1, 0, 5.7f) == null &&
            partner.ObservePartner(start, null, 1, 0, 5.8f) == null, "A stale self-block survived departure.");
    }

    private static void CheckLinkedBlock() {
        var a = new CrossSilk();
        var b = new CrossSilk();
        void Join() {
            a.Offer(8, 0);
            b.Offer(3, 0);
            Require(a.GuardLink(8) == null && b.Advance(3, a.Signal, .1f, .1f, () => true) &&
                a.Advance(8, b.Signal, .2f, .2f, () => true) && a.GuardLink(8) == null &&
                b.Advance(3, a.Signal, .3f, .3f, () => true) && a.Advance(8, b.Signal, .4f, .4f, () => true) &&
                a.GuardLink(8) != null && a.GuardLink(8) == b.GuardLink(3) && a.GuardLink(3) == null,
                "A partial or different link allowed a shield.");
        }
        Join();
        var sender = new SharedGuard();
        var receiver = new SharedGuard();
        var round = new EncounterRound("Room", "Boss", 4, "A", "a");
        var offer = Basic with { Link = a.GuardLink(8)! };
        var incoming = GuardOffer.Read(Wire(offer, 3, GuardMessage.Offer), 119, "Room", 3)!.Value;
        Require(sender.Track(offer, round) && receiver.Receive(incoming, 1, 0, 5.2f), "Linked grant failed.");
        var accepted = GuardOffer.Read(Wire(incoming, 8, GuardMessage.Accepted), 119, "Room", 3)!.Value;
        Require(sender.Reply(accepted, GuardMessage.Accepted, 4.3f, out var pending) && pending == null &&
            !sender.Reply(accepted, GuardMessage.Accepted, 4.31f, out _) &&
            sender.Track(offer with { Serial = 2, Sent = 4.45f }, round), "Duplicate acceptance or overlapping sends.");
        Require(receiver.Consume(5.96f, out var block) && !receiver.Consume(5.97f, out _),
            "A funded link did not last one second or blocked twice.");
        var silkA = 2;
        var silkB = 1;
        block.Settle(b, () => --silkB > 0, b.Clear);
        var receipt = GuardOffer.Read(Wire(block, 8, GuardMessage.Blocked, 2), 119, "Room", 3)!.Value;
        Require(!sender.Reply(receipt with { Peer = 7 }, GuardMessage.Blocked, 5f, out _) &&
            !sender.Reply(receipt with { Link = "" }, GuardMessage.Blocked, 5f, out _) &&
            !sender.Reply(receipt with { Run = 2 }, GuardMessage.Blocked, 5f, out _), "Wrong peer or link settled.");
        Require(sender.Reply(receipt, GuardMessage.Blocked, 5.12f, out var credit) && credit == round,
            "A valid block receipt was lost after a newer offer.");
        credit!.Guard();
        receipt.Settle(a, () => --silkA > 0, a.Clear);
        Require(!sender.Reply(receipt, GuardMessage.Blocked, 5.13f, out _) &&
            !sender.Reply(receipt, GuardMessage.Accepted, 5.14f, out _) &&
            silkA == 1 && silkB == 0 && !b.Joined && a.Joined, "A block was charged twice or empty silk kept a link.");
        round.Finish();
        Require(round.Report!.Rows[0].Guards == 1, "Only actual blocks should appear in the report.");
        a.Clear();
        Join();
        receipt.Settle(a, () => --silkA > 0, a.Clear);
        Basic.Settle(a, () => --silkA > 0, a.Clear);
        Require(a.Joined && silkA == 1, "An old or basic guard charged a new link.");
        var early = offer with { Serial = 3, Sent = 6f };
        Require(sender.Track(early, null) && sender.Reply(early, GuardMessage.Blocked, 6.2f, out _) &&
            !sender.Reply(early, GuardMessage.Accepted, 6.3f, out _) && sender.Track(offer, null) &&
            !sender.Reply(offer, GuardMessage.Blocked, 7f, out _), "Reordered or expired receipts restored a shield.");
    }

    private static void Require(bool ok, string reason) {
        if (!ok) throw new InvalidOperationException(reason);
    }
}
