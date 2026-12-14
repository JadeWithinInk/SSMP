extern alias production;

using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class HandholdSessionCheck {
    internal static void Run() {
        var a = new HandholdSession();
        var b = new HandholdSession();
        var c = new HandholdSession();
        Require(a.Invite(2, 1f) && !a.Invite(3, 1f) && a.For(3) == default, "Only invite the chosen player.");
        var invite = Wire(a.For(2), 1, 2);
        Require(!b.Advance(1, invite, 1f) && !b.Linked && a.Advance(2, default, 2f),
            "An invitation alone must wait for input.");
        Require(b.Accept(1, invite, 2f) && !b.Accept(1, invite, 2f) && !b.Invite(3, 2f) &&
            b.Advance(1, invite, 2.1f), "Repeated invitations must not replace the answer.");
        var accept = Wire(b.For(1), 2, 1);
        Require(c.Accept(1, invite, 2.1f) && !a.Advance(3, c.Signal, 2.1f) &&
            a.Advance(2, accept, 2.2f) && !a.Linked && a.Advance(2, accept, 2.3f),
            "The intended partner alone can confirm.");
        var confirm = Wire(a.For(2), 1, 2);
        Require(!c.Advance(1, confirm, 2.3f) && b.Advance(1, confirm, 2.3f) && b.Linked &&
            b.Advance(1, confirm, 2.4f), "The reply token must match and repeated confirmation must be harmless.");
        var linked = Wire(b.For(1), 2, 1);
        Require(a.Advance(2, linked, 2.5f) && a.Linked && b.Advance(1, a.Signal, 2.6f) &&
            a.Advance(2, b.Signal, 10f) && b.Advance(1, a.Signal, 10f) && a.For(3) == default,
            "A live pair should stay together without advertising to a third player.");
        b.Clear();
        Require(!a.Advance(2, default, 10.1f) && !b.Advance(1, confirm, 10.1f),
            "Release or missing heartbeats must end a linked pair.");
        a.Clear();
        Require(a.Invite(2, 11f) && a.Signal != invite && !a.Advance(2, accept, 11.1f) &&
            !a.Advance(2, linked, 11.1f) && !a.Linked, "Packets from an old pairing were reused.");
        Require(!a.Advance(2, default, 16f), "Invitations must expire.");
        a.Clear();
        Require(a.Invite(2, 17f) && b.Accept(1, a.Signal, 17f) && a.Advance(2, b.Signal, 17.1f) &&
            !b.Advance(1, a.Signal, 19f) && !a.Advance(2, b.Signal, 19.2f),
            "Delayed answers must not revive an expired handshake.");
        a.Clear();
        b.Clear();
        Require(a.Invite(2, 20f) && b.Invite(1, 20f), "Both partners should be able to invite.");
        for (var i = 0; i < 5; i++) {
            var outgoingA = a.For(2);
            var outgoingB = b.For(1);
            Require(a.Advance(2, outgoingB, 20 + i * .1f) && b.Advance(1, outgoingA, 20 + i * .1f),
                "Crossed invitations did not converge.");
        }
        Require(a.Linked && b.Linked && a.Signal == b.Signal, "Crossed invitations started different sessions.");
        a.Clear();
        Require(!b.Advance(1, a.For(2), 21f), "The other partner could not release.");
        Require(HandholdSignal.Decode(5, linked.Offer!, linked.Reply!) == default &&
            HandholdSignal.Decode(6, "bad", "") == default && HandholdSignal.Decode(6, linked.Offer!, linked.Reply!) == default &&
            HandholdSignal.Decode(7, linked.Offer!, "") == default && HandholdSignal.Decode(8, linked.Offer!, linked.Offer!) == default &&
            HandholdSignal.Decode(9, linked.Offer!, Guid.Empty.ToString("N")) == default,
            "Malformed or unrelated signals were accepted.");
        var sample = new VitalsSample();
        bool Update(ulong sequence, HandholdSignal signal, bool ready = false, int hp = 4) =>
            sample.Receive(1, "room", 7, 1, "room", sequence, [hp, 5, 0, 4, 9], 10f, handhold: signal, canInvite: ready);
        Require(Update(1, default, true) && sample.CanInvite(7, 10.2f) && !sample.CanInvite(8, 10.2f) &&
            Update(2, linked) && !sample.CanInvite(7, 10.2f) && sample.Handhold(7, 10.2f) == linked &&
            sample.Handhold(7, 11f) == default && sample.Handhold(8, 10.2f) == default &&
            Update(4, default) && !Update(3, linked) && sample.Handhold(7, 10.3f) == default &&
            Update(5, linked, hp: 0) && sample.Handhold(7, 10.2f) == default,
            "A stale, released, downed or cross-room partner remained linked.");
        Console.WriteLine("Handholding passed: consent, directed messages, crossed invitations, cancellation, expiry and replay.");
    }

    private static HandholdSignal Wire(HandholdSignal signal, ushort from, ushort to) {
        var packet = new Packet();
        new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.TeammateVitals, Key = 13, Scene = "A", PlayerId = from, TargetId = to,
            Sequence = 5, Amounts = [4, 5, 0, 8, 9], Part = (ushort) signal.Mode, PartnerKey = "aid",
            ObjectPath = signal.Offer ?? "", FsmName = signal.Reply ?? ""
        }.Copy().WriteData(packet);
        var update = new CoopSaveUpdate(new Packet(packet.ToArray()));
        var decoded = HandholdSignal.Decode(update.Part, update.ObjectPath, update.FsmName);
        Require(update.IsReliable && update.PlayerId == from && update.TargetId == to &&
            update.PartnerKey == "aid" && decoded == signal &&
            TetherSignal.Decode(update.Part, update.ObjectPath, update.FsmName) == default,
            "Handholding changed vitals, recipients or the tether channel.");
        return decoded;
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
