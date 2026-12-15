extern alias production;

using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using SSMP.Game.Client.Save;
using BounceWindow = production::SSMP.Game.Client.Save.CoopBounceWindow;
using Target = production::SSMP.Game.Client.Save.CoopTarget;

namespace ProtocolCheck;

internal static class TetherSessionCheck {
    internal static void Run() {
        var boost = new BounceWindow();
        Require(boost.TryUse(0f, false) && !boost.TryUse(.1f, false), "A downstrike cannot boost twice.");
        boost.EndStrike();
        Require(!boost.Ready(.2f), "A boost bypassed its cooldown before offering silk.");
        var upper = new TetherSession();
        var lower = new TetherSession();
        var third = new TetherSession();
        upper.Offer();
        var offer = Wire(upper.For(2), 1, 2);
        Require(!lower.BeginPull(1, offer, 1) && lower.Mode == TetherMode.Idle,
            "Receiving an offer must not move a player.");
        Require(lower.Accept(1, offer, 1) && third.Accept(1, offer, 1) &&
            !lower.Accept(1, offer, 1) && lower.For(3) == default, "Accept only one invitation, addressed to its owner.");
        var request = Wire(lower.For(1), 2, 1);
        Require(upper.Grant(2, request, 1.1f) && !upper.Grant(3, third.For(1), 1.1f) && upper.For(3) == default,
            "A second teammate must not take over the tether.");
        var grant = Wire(upper.For(2), 1, 2);
        Require(!third.BeginPull(1, grant, 1.2f) && !lower.BeginPull(3, grant, 1.2f) &&
            lower.BeginPull(1, grant, 1.2f) && !lower.BeginPull(1, grant, 1.25f),
            "Only the consenting player should start moving, exactly once.");
        Require(upper.Matches(2, Wire(lower.For(1), 2, 1), 1.3f) && lower.Matches(1, grant, 1.3f) &&
            !lower.Matches(1, grant, 3f), "Pinned peers or pull deadline failed.");
        upper.Clear();
        Require(!lower.Matches(1, upper.For(2), 1.4f), "Releasing the upper end did not end the pull.");
        lower.Clear();
        Require(!lower.BeginPull(1, grant, 1.45f), "Late grant restarted a cancelled pull.");
        upper.Offer();
        Require(!upper.Grant(2, request, 2f) && lower.Accept(1, upper.For(2), 2f) &&
            !lower.BeginPull(1, grant, 2.1f), "An old visit crossed into the next offer.");
        Require(upper.Grant(2, lower.For(1), 2.1f) && !lower.BeginPull(1, upper.For(2), 4f),
            "A stale handshake should not move either player.");
        lower.Clear();
        Require(!upper.Matches(2, lower.For(1), 2.2f), "The receiver cannot cancel.");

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
        Require(Receive(8, offer), "Fresh offer lost.");
        sample.Invalidate();
        Require(sample.Tether(3, 10.1f) == default && TetherSignal.Decode(1, offer.Offer!, "") == default &&
            TetherSignal.Decode(4, offer.Offer!, "bad") == default, "Invalid tether state was accepted.");
        var target = new Target();
        target.Consider(2, 4, 7, true, TetherSession.Reach);
        Require(target.Id == 2, "A reachable high ledge was ignored.");
        target.Consider(3, 4, 7, true, TetherSession.Reach);
        Require(target.Id == null, "Overlapping offers should require a clear choice.");
        Console.WriteLine("Tether session passed: boost, consent, three players, directed packets, cancellation, expiry and stale visits.");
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
