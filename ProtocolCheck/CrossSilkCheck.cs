extern alias production;

using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Util;
using SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class CrossSilkCheck {
    internal static void Run() {
        Require(ModVersion.HandshakeVersion != $"{ModVersion.Short}-28mr",
            "A client requiring two inputs and silk payments can join.");
        CheckTarget();
        CheckLink();
        CheckSimultaneousOffers();
        CheckContacts();
        Console.WriteLine("Crossed silk passed: nearest peer, automatic reply, long links, stale updates and cuts.");
    }

    private static void CheckTarget() {
        var nearest = new SilkTarget();
        nearest.Consider(1, float.PositiveInfinity);
        nearest.Consider(2, float.NaN);
        nearest.Consider(3, -1f);
        Require(nearest.Peer == null, "Non-finite or negative distances can win.");
        nearest.Consider(9, 200f * 200f);
        Require(nearest.Peer == 9, "A distant teammate was excluded.");
        nearest.Consider(7, 25f);
        nearest.Consider(6, 25.01f);
        Require(nearest.Peer == 7, "A near tie must still select the nearest teammate.");
        nearest.Consider(4, 25f);
        nearest.Consider(8, 25f);
        Require(nearest.Peer == 4, "Equal distances depend on the iteration order.");
        nearest.Consider(10, 0f);
        Require(nearest.Peer == 10, "Overlapping teammates cannot link.");

        var sample = new VitalsSample();
        Require(sample.Receive(7, "Hall", 1, 7, "Hall", 1, [4, 5, 0, 0, 0], 0f) &&
            sample.Read(1, .1f) is { Health: > 0, Silk: 0 } && !sample.BusyWithOther,
            "A teammate needs silk to be available.");
        sample.Seen = SeenSilk.Decode([SilkSignal.Offer]);
        Require(sample.BusyWithOther && !sample.Seen.Matches(2, new(2, 0)),
            "A pending connection looked idle or fully joined to a third player.");
        sample.Seen = new(3, 42);
        Require(sample.BusyWithOther, "A third player could take over an active link.");
    }

    private static void CheckLink() {
        var a = new CrossSilk();
        var b = new CrossSilk();
        a.Offer(2);
        a.Offer(3);
        Require(a.Peer == 2 && !a.Advance(3, default, .1f) && a.Advance(2, default, 3f),
            "An offer timed out or moved to another target.");
        var open = Wire(a.Signal);
        var sample = new VitalsSample();
        bool Receive(ulong sequence, float now) =>
            sample.Receive(7, "Hall", 1, 7, "Hall", sequence, [4, 5, 0, 0, 9], now);
        Require(Receive(43, 1f), "An initial packet was rejected.");
        sample.Silk = open;
        Require(!sample.TakeSilkOffer(2, 1f) && !sample.TakeSilkOffer(1, 2f) && !sample.HandledSilkOffer &&
            Receive(44, 3f), "A stale sample consumed an offer before the next valid heartbeat.");
        sample.Silk = open;
        Require(sample.TakeSilkOffer(1, 3.1f) && !sample.TakeSilkOffer(1, 3.1f) &&
            b.Advance(1, sample.Silk, sample.SilkAge(1, 3.1f)) && !b.Joined && b.Signal.IsLive &&
            b.Advance(1, open, .2f), "The receiver needed input or replied more than once.");
        Require(a.Advance(2, Wire(b.Signal), .1f) && b.Advance(1, Wire(a.Signal), .1f) &&
            a.Joined && b.Joined && a.Signal.Leader != b.Signal.Leader && a.Signal.Pair == b.Signal.Pair,
            "One input must link two players with one damage owner.");
        var observed = SeenSilk.Decode([SilkSignal.Live, 2, a.Signal.Pair]);
        Require(observed.Matches(1, SeenSilk.Decode([SilkSignal.Live, 1, b.Signal.Pair])) &&
            !observed.Matches(1, new(1, b.Signal.Pair + 1)) && !observed.Matches(1, new(3, b.Signal.Pair)) &&
            SeenSilk.Decode([SilkSignal.Offer, 1, 5]) == default, "An observer joined unrelated players.");

        Require(!a.CutPressed(true, true, true) && !a.CutPressed(true, false, false) &&
            !a.CutPressed(false, false, false) && !a.CutPressed(true, true, true) &&
            !a.CutPressed(true, false, false) && a.CutPressed(true, true, true),
            "Input locks or a held start button cut the link, or a manual cut was ignored.");
        var signal = b.Signal;
        Require(Receive(45, 4f), "Live update was refused.");
        sample.Silk = Wire(a.Signal);
        Require(!sample.RecentSilk(2, 4.1f) && !sample.RecentSilk(1, 4.75f) &&
            b.Advance(1, sample.Silk, sample.SilkAge(1, 4.75f)) && b.Suspended &&
            b.Advance(1, sample.Silk, sample.SilkAge(1, 3604f)) && b.Joined && b.Suspended &&
            !Receive(42, 3605f) && sample.Silk == a.Signal && Receive(46, 3606f),
            "A delay ended the link, stale damage was enabled or an old message replaced a live pair.");
        sample.Silk = Wire(a.Signal);
        Require(b.Advance(1, sample.Silk, sample.SilkAge(1, 3606.1f)) && !b.Suspended && b.Signal == signal &&
            !b.Advance(1, sample.Silk, sample.SilkAge(2, 3606.1f)) && !b.Advance(1, sample.Silk, float.NaN),
            "The link failed to resume, or an invalid/foreign sample kept it alive.");
        Require(!a.Advance(2, b.Signal with { Echo = Guid.NewGuid().ToString("N") }, .1f) &&
            !a.Advance(2, b.Signal with { Token = Guid.NewGuid().ToString("N") }, .1f) &&
            !b.Advance(1, open, .1f), "A stale or changed pair replaced an active link.");
        Require(Receive(47, 3607f) && sample.Silk == default && !b.Advance(1, sample.Silk, 0f),
            "The peer did not see a manual cut.");
        b.Clear();
        Require(b.Peer == null && !b.Joined && !b.Suspended && b.Signal == default &&
            !b.Advance(1, a.Signal, .1f) && !b.Advance(1, open, CrossSilk.Lease), "A stale packet revived a link.");
        sample.Silk = open;
        Require(sample.HandledSilkOffer && !sample.TakeSilkOffer(1, 3607.1f),
            "A repeated invitation reopened a cut link.");
        a.Clear();
        a.Offer(2);
        sample.Silk = Wire(a.Signal);
        Require(sample.TakeSilkOffer(1, 3607.1f) && b.Advance(1, sample.Silk, .1f) &&
            !a.Advance(2, signal, .1f), "A new attempt was blocked or an old reply accepted.");
        var token = open.Token!;
        Require(SilkSignal.Decode(31, token, token) == default && SilkSignal.Decode(31, token, "") == default &&
            SilkSignal.Decode(30, Guid.Empty.ToString("N"), "") == default &&
            SilkSignal.Decode(30, token, a.Signal.Token!) == default && SilkSignal.Decode(1, token, "") == default,
            "A malformed or unrelated packet enabled a link.");
    }

    private static void CheckSimultaneousOffers() {
        var a = new CrossSilk();
        var b = new CrossSilk();
        a.Offer(2);
        b.Offer(1);
        var first = Wire(a.Signal);
        var second = Wire(b.Signal);
        Require(a.Advance(2, second, 0f) && b.Advance(1, first, 0f) && !a.Joined && !b.Joined &&
            a.Advance(2, Wire(b.Signal), 0f) && b.Advance(1, Wire(a.Signal), 0f) &&
            a.Joined && b.Joined && a.Signal.Pair == b.Signal.Pair && a.Signal.Leader != b.Signal.Leader,
            "Simultaneous offers failed to converge on one link.");
    }

    private static void CheckContacts() {
        var contacts = new SilkContacts();
        Require(contacts.Enter(5, 0) && !contacts.Enter(5, 0) && contacts.Enter(6, 0), "Duplicate collider hit.");
        contacts.EndFrame();
        Require(!contacts.Enter(5, 2f), "A stationary enemy took continuous damage.");
        contacts.EndFrame();
        Require(contacts.Enter(6, 2.1f), "Crossing again should count.");
        contacts.EndFrame();
        contacts.EndFrame();
        Require(!contacts.Enter(6, 2.2f), "Contact jitter inflicted extra damage.");
        contacts.Clear();
        Require(contacts.Enter(6, 2.3f), "Contacts survived a reset.");

        var web = new WebContacts();
        var other = new WebContacts();
        Require(web.Enter(7, 0f) && !web.Enter(7, 0f) && web.Enter(8, .25f) && other.Enter(7, 0f),
            "Duplicate colliders, other enemies or independent webs shared a cooldown.");
        Require(!web.Enter(7, .399f) && web.Enter(7, .4f) && !web.Enter(7, .401f) &&
            !web.Enter(8, .4f) && web.Enter(8, .65f), "Web damage was not limited per enemy to 0.4 s.");
        contacts.EndFrame();
        Require(!contacts.Enter(7, 3f, true), "A web stacked with the normal thread.");
        contacts.EndFrame();
        Require(!contacts.Enter(7, 6f), "An enemy still on the line was hit again at web expiry.");
        contacts.EndFrame();
        contacts.EndFrame();
        Require(contacts.Enter(7, 7f), "A web disabled the next ordinary crossing.");
    }

    private static SilkSignal Wire(SilkSignal silk) {
        var packet = new Packet();
        new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.TeammateVitals, Part = silk.IsLive ? SilkSignal.Live : SilkSignal.Offer,
            ObjectPath = silk.Token!, FsmName = silk.Echo!, Amounts = [4, 5, 0, 5, 9]
        }.Copy().WriteData(packet);
        var read = new CoopSaveUpdate(new Packet(packet.ToArray()));
        return SilkSignal.Decode(read.Part, read.ObjectPath, read.FsmName);
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
