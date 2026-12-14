extern alias production;

using production::SSMP.Game.Client.Save;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;

namespace ProtocolCheck;

internal static class SilkSnareCheck {
    internal static void Run() {
        var token = Guid.NewGuid();
        var notice = new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.SilkSnare, Key = 9, Scene = "Bonetown", Part = SilkSnareRules.Capture,
            PartnerKey = token.ToString("N"), Sequence = 4, ObjectPath = "Root/Aspid Collector", PlayTime = 11f,
            Amounts = [8, 123], Values = [1, 3, 7, 6, 5, 5, 2]
        };
        var raw = new Packet();
        notice.Copy().WriteData(raw);
        var message = new CoopSaveUpdate(new Packet(raw.ToArray()));
        bool Valid() => SilkSnareRules.Read(message, 9, "Bonetown", 8, out var key) && key == token;
        Require(Valid() && !SilkSnareRules.Read(message, 0, "Bonetown", 8, out _) &&
            !SilkSnareRules.Read(message, 8, "Bonetown", 8, out _) &&
            !SilkSnareRules.Read(message, 9, "Bonetown", 7, out _) &&
            !SilkSnareRules.Read(message, 9, "Hall", 8, out _), "A capture crossed rooms, visits or sessions.");
        foreach (var role in new[] { true, false }) {
            Require(SilkSnareRules.Route(SilkSnareRules.Request, role, !role) == !role &&
                SilkSnareRules.Route(SilkSnareRules.Capture, role, !role) == role &&
                SilkSnareRules.Route(SilkSnareRules.Cut, role, !role) == role &&
                !SilkSnareRules.Route(SilkSnareRules.Request, role, role) &&
                !SilkSnareRules.Route(SilkSnareRules.Capture, role, role) &&
                !SilkSnareRules.Route(4, role, !role), "A peer could issue an authoritative capture.");
        }
        message.Part = SilkSnareRules.Request;
        Require(Valid(), "A valid request was rejected.");
        foreach (float y in new[] { float.NaN, float.NegativeInfinity, 5f, 6f, -6f }) {
            message.Values[6] = y;
            Require(!Valid(), "Invalid ground was accepted.");
        }
        message.Values[6] = 2;
        message.Values[4] = 99;
        Require(!Valid(), "A distant target was accepted.");
        var max = CrossSilk.Reach;
        Require(max == 19.2f && Math.Abs(max / 28.79433f - 2f / 3f) < .0002f,
            "The link no longer spans two thirds of a 16:9 view.");
        var target = new CoopTarget();
        target.Consider(1, max + .01f, 0f, true, max);
        Require(!target.HasCandidate, "A distant teammate could start a link.");
        target.Consider(2, max, 0f, true, max);
        Require(target.Id == 2, "A teammate at maximum reach could not start a link.");
        message.Values = [0, 0, max, 0, 10, 0, -2];
        Require(Valid(), "The horizontal limit must be inclusive.");
        message.Values[2] = max + .01f;
        Require(!Valid(), "An overlong thread was accepted.");
        message.Values = [0, 0, 15, 11, 7.5f, 5.5f, 3];
        Require(Valid(), "A valid diagonal beyond the former limit was rejected.");
        message.Values[3] = 13;
        Require(!Valid(), "Vertical separation was ignored.");
        message.Values = [0, 0, .99f, 0, .5f, 0, -2];
        Require(!Valid(), "The one-unit damage threshold changed.");
        message.Part = SilkSnareRules.Cut;
        Require(!Valid(), "A cut must not move an enemy.");
        message.Values.Clear();
        Require(Valid(), "Host interruption could not be delivered.");
        message.PartnerKey = Guid.Empty.ToString("N");
        Require(!Valid(), "An empty pair token matched.");
        var history = new SilkSnareHistory();
        Require(history.NewMessage(3, 5) && !history.NewMessage(3, 5) && !history.NewMessage(3, 4) &&
            history.NewMessage(1, 4), "Replayed, reordered or unrelated events were not distinguished.");
        history.Spend(token, 4);
        Require(history.Spent(token, 5) && history.IsSpentPair(token.GetHashCode(), 6) &&
            !history.Spent(Guid.NewGuid(), 5) && !history.Spent(token, 15), "The pair was not consumed exactly once.");
        history.Forget(3);
        Require(history.NewMessage(3, 1), "Reconnecting retained an earlier player's order.");
        Require(SilkSnareRules.CanBind(15, 10, true, true) && !SilkSnareRules.CanBind(15, 15, true, true) &&
            !SilkSnareRules.CanBind(15, 10, true, false) && !SilkSnareRules.CanBind(5, 0, true, true) &&
            !SilkSnareRules.CanBind(15, 10, false, true), "Blocked or fatal blows could capture a target.");
        Require(SilkSnareRules.Bound(-.1f) && SilkSnareRules.Bound(1.199f) && !SilkSnareRules.Bound(1.2f) &&
            SilkSnareRules.Immune(1.2f) && SilkSnareRules.Immune(4.199f) && !SilkSnareRules.Immune(4.2f),
            "The landing must grant a 1.2 second hold followed by three seconds of immunity.");
        foreach (var depth in new[] { .24f, 2.55f, 9.9f }) {
            var at = SilkSnareRules.LandingTime(depth);
            Require(SilkSnareRules.Drop(depth, .19f) == 0 && Math.Abs(SilkSnareRules.Drop(depth, at) - depth) < .001f &&
                SilkSnareRules.Drop(depth, at + .1f) < depth && SilkSnareRules.Drop(depth, at + .3f) == depth,
                "The windup, gravity, ground contact or rebound drifted.");
            for (var frame = 0; frame <= 180; frame++) {
                var drop = SilkSnareRules.Drop(depth, frame / 60f);
                Require(drop >= 0f && drop <= depth, "The body passed through the floor.");
            }
        }
        Console.WriteLine("Silk snare passed: room authority, pair, contact, landing, rebound and cancellation.");
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
