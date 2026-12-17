extern alias production;

using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using SSMP.Game.Client.Save;
using BounceWindow = production::SSMP.Game.Client.Save.CoopBounceWindow;
using Target = production::SSMP.Game.Client.Save.CoopTarget;

namespace ProtocolCheck;

internal static class TetherSessionCheck {
    internal static void Run() {
        CheckAnchorClock();
        var boost = new BounceWindow();
        Require(boost.TryUse(0f, false) && !boost.TryUse(.1f, false), "A downstrike cannot boost twice.");
        boost.EndStrike();
        Require(!boost.Ready(.2f), "A boost bypassed its cooldown before offering silk.");
        var upper = new TetherSession();
        var lower = new TetherSession();
        var third = new TetherSession();
        upper.Offer(2, 1f);
        var offer = Wire(upper.For(2), 1, 2);
        upper.Offer(3, 1.01f);
        Require(upper.Peer == 2 && upper.For(2) == offer && upper.For(3) == default &&
            !third.Accept(1, upper.For(3), 1f), "A throw must target one player from its first packet.");
        Require(!lower.BeginPull(1, offer, 1) && lower.Mode == TetherMode.Idle,
            "Receiving an offer must not move a player.");
        Require(lower.Accept(1, offer, 1) && !lower.Accept(1, offer, 1) && lower.For(3) == default,
            "The target should acknowledge a needle once and only to its sender.");
        var request = Wire(lower.For(1), 2, 1);
        Require(!upper.Grant(3, request, 1.05f) && upper.Grant(2, request, 1.1f) && upper.For(3) == default,
            "A second teammate must not take over the tether.");
        var grant = Wire(upper.For(2), 1, 2);
        Require(!third.BeginPull(1, grant, 1.2f) && !lower.BeginPull(3, grant, 1.2f) &&
            lower.BeginPull(1, grant, 1.2f) && !lower.BeginPull(1, grant, 1.25f),
            "Only the targeted player should start moving, exactly once.");
        Require(upper.Matches(2, Wire(lower.For(1), 2, 1), 1.3f) && lower.Matches(1, grant, 1.3f) &&
            !lower.Matches(1, grant, 3f), "Pinned peers or pull deadline failed.");
        upper.Clear();
        Require(!lower.Matches(1, upper.For(2), 1.4f), "Releasing the upper end did not end the pull.");
        lower.Clear();
        Require(!lower.BeginPull(1, grant, 1.45f), "Late grant restarted a cancelled pull.");
        upper.Offer(2, 2f);
        Require(!upper.Grant(2, request, 2f) && lower.Accept(1, upper.For(2), 2f) &&
            !lower.BeginPull(1, grant, 2.1f), "An old visit crossed into the next offer.");
        Require(upper.Grant(2, lower.For(1), 2.1f) && !lower.BeginPull(1, upper.For(2), 4f),
            "A stale handshake should not move either player.");
        lower.Clear();
        Require(!upper.Matches(2, lower.For(1), 2.2f), "The receiver cannot cancel.");
        upper.Clear();
        upper.Offer(2, 5f);
        Require(lower.Accept(1, upper.For(2), 5.1f) && !upper.Waiting(5f + TetherSession.MaxWait) &&
            !upper.Grant(2, lower.For(1), 7f), "A missed needle caught a player after its deadline.");

        var sample = new VitalsSample();
        bool Receive(ulong sequence, TetherSignal link, int health = 5, ulong check = 1, string scene = "A") =>
            sample.Receive(1, "A", 3, check, scene, sequence, [health, 5, 0, 9, 9], 10,
                aidToken: "aid", tether: link);
        Require(Receive(2, offer) && sample.Tether(3, 10.1f) == offer && sample.AidToken == "aid" &&
            sample.Tether(4, 10.1f) == default && sample.Tether(3, 10.8f) == default,
            "A stale stance survived a room change or loss of heartbeats.");
        Require(!Receive(3, grant, check: 2) && !Receive(4, grant, scene: "B") &&
            Receive(6, default) && !Receive(5, grant) && sample.Tether(3, 10.1f) == default &&
            Receive(7, grant, 0) && sample.Tether(3, 10.1f) == default, "Session, order or downed guard failed.");
        Require(Receive(8, offer) && sample.TakeNeedle(3, 10.1f) && !sample.TakeNeedle(3, 10.2f) &&
            Receive(9, offer) && !sample.TakeNeedle(3, 10.3f),
            "A repeated heartbeat must not pull a player again after escape.");
        Require(Receive(10, upper.For(2)) && sample.TakeNeedle(3, 10.4f), "A new throw was ignored.");
        sample.Invalidate();
        Require(sample.Tether(3, 10.1f) == default && TetherSignal.Decode(1, offer.Offer!, "") == default &&
            TetherSignal.Decode(2, offer.Offer!, "") == default &&
            TetherSignal.Decode((ushort) TetherMode.Offer, offer.Offer!, request.Request!) == default &&
            TetherSignal.Decode(4, offer.Offer!, "bad") == default, "Invalid tether state was accepted.");
        var target = new Target();
        target.Consider(2, 4, 7, true, TetherSession.Reach);
        Require(target.Id == 2, "A reachable high ledge was ignored.");
        target.Consider(3, 4, 7, true, TetherSession.Reach);
        Require(target.Id == null, "Overlapping targets should require a clear choice.");
        target.Consider(4, -1, 1, true, TetherSession.Reach);
        target.Consider(5, 3, 1, true, TetherSession.Reach);
        Require(target.Id == 5, "The nearer player in front should win over one behind the thrower.");
        Console.WriteLine("Tether session passed: directed throws, automatic reply, cancellation, expiry and stale visits.");
    }

    private static void CheckAnchorClock() {
        var top = new TetherSession();
        var pulled = new TetherSession();
        var sample = new VitalsSample();
        top.Offer(2, 9.5f);
        Require(pulled.Accept(1, top.For(2), 9.5f) && top.Grant(2, pulled.For(1), 9.6f) &&
            pulled.BeginPull(1, top.For(2), 9.9f), "Clock test needs a confirmed pull.");

        bool Receive(ulong sequence, TetherSignal signal, int hp = 5) =>
            sample.Receive(1, "A", 3, 1, "A", sequence, [hp, 5, 0, 9, 9], 10f, tether: signal);
        TetherSignal AtStep(float now, long room = 3) => sample.TetherAtStep(room, now, .02f);

        Require(Receive(1, top.For(2)), "Missing anchor heartbeat.");
        foreach (var skew in new[] { .006359f, .000309f, .019f }) {
            var now = 10f - skew;
            var signal = AtStep(now);
            Require(pulled.Matches(1, signal, now), $"Fresh anchor lost at a physics skew of {skew} s.");
            Require(sample.Tether(3, now) == default && AtStep(now, 4) == default &&
                !pulled.Matches(3, signal, now) &&
                !pulled.Matches(1, signal with { Request = Guid.NewGuid().ToString("N") }, now),
                "The physics tolerance crossed a render frame, room, peer or pair.");
        }
        Require(sample.TetherAtStep(3, 9.99f, 0f) == default && sample.TetherAtStep(3, 9.95f, 1f) == default &&
            AtStep(9.97f) == default && AtStep(10.69f) == top.Signal && AtStep(10.71f) == default,
            "The physics allowance must not extend a stale lease.");
        Require(Receive(2, default) && !Receive(1, top.Signal) && AtStep(9.99f) == default &&
            Receive(3, top.Signal with { Mode = TetherMode.Offer, Request = null }) && AtStep(9.99f) == default &&
            Receive(4, top.Signal, 0) && AtStep(9.99f) == default, "An invalid or cancelled anchor survived.");
        Require(Receive(5, top.Signal), "Anchor renewal failed.");
        sample.Invalidate();
        Require(AtStep(9.99f) == default, "An invalidated anchor survived.");
    }

    private static TetherSignal Wire(TetherSignal signal, ushort from, ushort to) {
        var packet = new Packet();
        new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.TeammateVitals, Scene = "A", PlayerId = from, TargetId = to,
            Key = 1, Sequence = 8, Amounts = [4, 5, 0, 8, 9], PartnerKey = "aid", Part = (ushort) signal.Mode,
            ObjectPath = signal.Offer ?? "", FsmName = signal.Request ?? ""
        }.Copy().WriteData(packet);
        var update = new CoopSaveUpdate(new Packet(packet.ToArray()));
        var decoded = TetherSignal.Decode(update.Part, update.ObjectPath, update.FsmName);
        Require(update.IsReliable && update.TargetId == to && update.PlayerId == from &&
            update.PartnerKey == "aid" && decoded == signal, "Wire format changed the intended pair or interfered with aid.");
        return decoded;
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
