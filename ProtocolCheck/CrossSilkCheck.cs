extern alias production;

using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class CrossSilkCheck {
    internal static void Run() {
        var a = new CrossSilk();
        var b = new CrossSilk();
        var spent = 0;
        bool Pay() {
            spent++;
            return true;
        }
        a.Offer(2, 0);
        a.Offer(3, .01f);
        Require(a.Peer == 2 && !a.Advance(3, default, .1f, .1f, Pay) &&
            a.Advance(2, default, .2f, .2f, Pay) && spent == 0, "An offer moved to another target or cost silk.");
        b.Offer(1, .4f);
        var open = Wire(a.Signal);
        Require(b.Advance(1, open, .4f, .4f, Pay) && !b.Joined && spent == 0, "A one-sided offer linked.");
        Require(a.Advance(2, Wire(b.Signal), .5f, .5f, Pay) && spent == 1 && !a.Joined,
            "The first payment must wait for a matching echo.");
        Require(b.Advance(1, Wire(a.Signal), .55f, .55f, Pay) && a.Advance(2, Wire(b.Signal), .6f, .6f, Pay) &&
            spent == 2 && a.Joined && b.Joined && a.Signal.Leader != b.Signal.Leader &&
            a.Signal.Pair == b.Signal.Pair, "A funded link must have a single damage owner.");
        var observed = SeenSilk.Decode([SilkSignal.Live, 2, a.Signal.Pair]);
        Require(observed.Matches(1, SeenSilk.Decode([SilkSignal.Live, 1, b.Signal.Pair])) &&
            !observed.Matches(1, new(1, b.Signal.Pair + 1)) && !observed.Matches(1, new(3, b.Signal.Pair)) &&
            SeenSilk.Decode([SilkSignal.Offer, 1, 5]) == default, "An observer joined unrelated players.");
        Require(!a.Advance(2, default, .65f, .65f, Pay) &&
            !a.Advance(2, b.Signal with { Echo = Guid.NewGuid().ToString("N") }, .66f, .66f, Pay),
            "A cancellation or stale pair went unnoticed.");
        Require(a.Advance(2, b.Signal, 1f, 1f, Pay) && spent == 2 &&
            a.Advance(2, b.Signal, 1.52f, 1.52f, Pay) && spent == 3 &&
            !b.Advance(1, a.Signal, 1.52f, 1.52f, Pay), "Duplicate updates charged twice or an expired lease survived.");
        Require(a.Advance(2, b.Signal, 2f, 2f, Pay) && !a.Advance(2, b.Signal, 2.54f, 2.54f, () => false),
            "An empty spool kept the link active.");
        a.Clear();
        Require(a.Peer == null && !a.Joined && a.Signal == default, "Cleanup left a link alive.");
        a.Offer(2, 3f);
        Require(!a.Advance(2, b.Signal, 3.1f, 3.1f, Pay) && !a.Advance(2, default, 5f, 5f, Pay) && spent == 3,
            "A previous link acknowledged a fresh offer.");
        var token = open.Token!;
        Require(SilkSignal.Decode(31, token, token) == default && SilkSignal.Decode(31, token, "") == default &&
            SilkSignal.Decode(30, Guid.Empty.ToString("N"), "") == default &&
            SilkSignal.Decode(1, token, "") == default, "A malformed or unrelated packet enabled a link.");

        var vitals = new VitalsSample();
        Require(vitals.Receive(7, "Hall", 1, 7, "Hall", 44, [4, 5, 0, 6, 9], 1f),
            "A current packet was rejected.");
        vitals.Silk = open;
        Require(vitals.RecentSilk(1, 1.1f) && !vitals.RecentSilk(2, 1.1f) && !vitals.RecentSilk(1, 1.75f) &&
            !vitals.Receive(7, "Hall", 1, 7, "Hall", 43, [4, 5, 0, 6, 9], 1.6f) &&
            vitals.Silk == open && vitals.Receive(7, "Hall", 1, 7, "Hall", 45, [4, 5, 0, 6, 9], 2f) &&
            vitals.Silk == default, "A stale message revived a link or fresh cancellation was ignored.");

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
        Console.WriteLine("Crossed silk passed: mutual confirmation, expiry, payment, observer, single hit and re-entry.");
    }

    private static SilkSignal Wire(SilkSignal silk) {
        var packet = new Packet();
        new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.TeammateVitals, Part = silk.Paid ? SilkSignal.Live : SilkSignal.Offer,
            ObjectPath = silk.Token!, FsmName = silk.Echo!, Amounts = [4, 5, 0, 5, 9]
        }.Copy().WriteData(packet);
        var read = new CoopSaveUpdate(new Packet(packet.ToArray()));
        return SilkSignal.Decode(read.Part, read.ObjectPath, read.FsmName);
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
