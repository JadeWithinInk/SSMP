extern alias production;

using production::SSMP.Game.Client.Save;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;

namespace ProtocolCheck;

internal static class CoopBounceChecks {
    internal static void Run() {
        var link = new DuetLink();
        link.Consider(4, 26f);
        if (link.Nearest != null) throw new InvalidOperationException("Distant players started a duet.");
        link.Consider(0, 25f);
        link.Consider(1, 4f);
        link.Consider(2, 9f);
        if (link.Nearest != 1) throw new InvalidOperationException("A performer should link only to the nearest earlier voice.");

        CheckInput();
        CheckBounceWindow();
        CheckContact();
        CheckBraceAnimation();
        CheckBraceMessages();
        Console.WriteLine("Co-op bounce and duet passed: air hold, repeated downstrikes, contact, poses and peer updates.");
    }

    private static void CheckInput() {
        var input = new BraceInput();
        Require(input.Read(1f, true, false, true, false, false) == BraceStance.None &&
            input.Read(1.1f, false, false, true, false, false) == BraceStance.None, "A tap caught silk and braced.");
        Require(input.Read(2f, true, false, true, false, false) == BraceStance.None &&
            input.Read(2.15f, true, false, true, false, false) == BraceStance.Air &&
            input.Read(2.18f, true, false, true, true, false) == BraceStance.None,
            "Air hold needed Down or persisted after touching ground.");
        Require(input.Read(3f, true, false, true, true, true) == BraceStance.Ground &&
            input.Read(3.01f, true, false, true, false, false) == BraceStance.Air &&
            input.Read(3.02f, true, false, true, true, true) == BraceStance.Ground,
            "A jump reset an existing brace.");
        Require(input.Read(4f, true, true, true, false, false) == BraceStance.None &&
            input.Read(4.5f, true, false, true, false, false) == BraceStance.None,
            "A key used to escape, cancel or heal also braced.");
        input.Read(5f, false, false, false, false, false);
        Require(input.Read(5.1f, true, false, true, true, true) == BraceStance.Ground &&
            input.Read(5.2f, true, false, false, false, true) == BraceStance.None,
            "A busy support retained the pose.");
    }

    private static void CheckBounceWindow() {
        var window = new CoopBounceWindow();
        Require(!window.TryUse(1f, true) && !window.TryUse(1.2f, false), "A normal hit also bounced.");
        window.EndStrike();
        Require(window.TryUse(1.25f, false) && !window.TryUse(1.65f, false), "One long downstrike bounced twice.");
        window.EndStrike();
        var chain = new CoopBounceWindow();
        Require(chain.TryUse(0f, false), "Missed the first bounce.");
        chain.EndStrike();
        Require(!chain.Ready(.29f) && !chain.TryUse(.29f, false), "A second support bypassed the cooldown.");
        chain.EndStrike();
        Require(chain.TryUse(.30f, false), "A fresh downstrike in mid-air needed a landing.");
        chain.EndStrike();
        Require(chain.TryUse(.61f, false), "A third bounce was limited by the jump count.");
    }

    private static void CheckContact() {
        foreach (var first in new[] { true, false }) {
            var target = new BraceTarget();
            if (first) target.Consider(7, .94f, -.7f, true);
            target.Consider(5, -.12f, -1f, true);
            if (!first) target.Consider(7, .94f, -.7f, true);
            Require(target.Id == 5, "Facing overrode a better aligned contact.");
            target.Consider(3, .12f, -1f, true);
            Require(target.Id == 3, "Facing failed to break an exact tie.");
            target.Consider(2, .12f, -1f, true);
            Require(!target.Consider(9, .12f, -1f, true) && !target.Consider(1, 9f, 0f, true) &&
                !target.Consider(0, float.NaN, 0f, true) && target.Id == 2, "Unstable or invalid partner.");
        }
        var a = new BraceTrack(12, Guid.NewGuid().ToString("N"), .5f, -2f, 1f);
        var b = a with { X = -.25f, Y = -1.5f, Time = 1.03f };
        Require(a.SweepTo(b, out var x, out var y) && x == .75f && y == -.5f, "Relative motion was inverted.");
        foreach (var invalid in new[] { b with { Strike = 17 }, b with { Token = "" }, b with { Time = 2f },
            b with { Time = .9f }, b with { X = 5f }, b with { Y = float.NaN }, a }) {
            Require(!a.SweepTo(invalid, out _, out _), "A stale swing, warp or changed brace bridged a gap.");
        }
    }

    private static void CheckBraceAnimation() {
        Require(BraceTiming.Frame(0f, 5, 15f) == 0 && BraceTiming.Frame(2f, 5, 15f) == 4,
            "The support should raise the needle and hold the last pose.");
        Require(!BraceTiming.Rising(-1f, 7, 24f) && BraceTiming.Rising(0f, 7, 24f) &&
            BraceTiming.Rising(.29f, 7, 24f) && !BraceTiming.Rising(.292f, 7, 24f) &&
            !BraceTiming.Rising(.3f, 12, 10f), "Upswing should yield to the next brace without freezing.");
    }

    private static void CheckBraceMessages() {
        var token = Guid.NewGuid().ToString("N");
        var hit = new BraceImpact(token, 31.25f);
        var outgoing = new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.TeammateVitals, Scene = "Room", Key = 42, Sequence = 13,
            PlayerId = 2, TargetId = 7, Amounts = [4, 5, 0, 8, 9], PartnerKey = "aid", PlayTime = 5.5f
        };
        Require(BraceImpact.Read(outgoing) == null, "Old vitals packets must not imply an upswing.");
        hit.WriteTo(outgoing);
        var packet = new Packet();
        outgoing.Copy().WriteData(packet);
        var incoming = new CoopSaveUpdate(new Packet(packet.ToArray()));
        Require(BraceImpact.Read(incoming) == hit && incoming.PartnerKey == "aid" && incoming.PlayTime == 5.5f &&
            incoming.Part == 0 && incoming.Amounts.Count == 5 && incoming.IsReliable && !incoming.DropReliableDataIfNewerExists,
            "The cosmetic hit did not survive transport or changed another action.");
        var sample = new VitalsSample();
        bool Accept(ulong serial) => sample.Receive(42, "Room", 1, incoming.Key, incoming.Scene,
            serial, incoming.Amounts, 21f);
        Require(Accept(incoming.Sequence) && !Accept(incoming.Sequence) && !Accept(12),
            "Only the first copy of the bounce should play.");
        Require(hit.Matches(token, 31.4f) && !hit.Matches(token, 32f) && !hit.Matches(token, 30f) &&
            !hit.Matches("", 31.4f) && !hit.Matches(Guid.NewGuid().ToString("N"), 31.4f),
            "A late notification reached a released, different or restarted stance.");
        var support = new VitalsSample();
        Require(support.Receive(42, "Room", 2, 42, "Room", 1, incoming.Amounts, 19f, true, issued: 31.25f),
            "Failed to register the brace.");
        BraceTiming.WriteStance(incoming, BraceStance.Ground, token);
        BraceTiming.ReadStance(incoming, support);
        Require(!support.AirBrace && incoming.Part == 1 && incoming.PartCount == 0, "Changed standing brace.");
        var airPacket = new Packet();
        BraceTiming.WriteStance(incoming, BraceStance.Air, token);
        incoming.Copy().WriteData(airPacket);
        var air = new CoopSaveUpdate(new Packet(airPacket.ToArray()));
        BraceTiming.ReadStance(air, support);
        Require(support.AirBrace && support.BraceToken == token && BraceImpact.Read(air) == hit &&
            !support.Bracing(2, 18.99f) && !support.Bracing(2, 19.3f), "Air pose lost its token or stayed stale.");
        Require(support.Bracing(2, 19.2f) && !support.Bracing(3, 19.2f) &&
            hit.Matches(support.BraceToken, support.EstimatedTime(19.2f)), "A spectator compared unrelated clocks.");
        support.Invalidate();
        Require(!support.Bracing(2, 19.2f) && support.BraceToken.Length == 0, "A downed player retained the brace.");
        incoming.Values[0] = float.NaN;
        Require(BraceImpact.Read(incoming) == null, "Invalid timestamps must be ignored.");
        incoming.Values[0] = 31.25f;
        incoming.Amounts[0] = 0;
        Require(BraceImpact.Read(incoming) == null, "A downed jumper produced an impact.");
    }

    private static void Require(bool ok, string message) {
        if (!ok) throw new InvalidOperationException(message);
    }
}
