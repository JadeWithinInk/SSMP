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
            PartnerKey = token.ToString("N"), Sequence = 4, PartCount = 7, ObjectPath = "Root/Aspid Collector",
            PlayTime = 11f,
            Amounts = [8, 123], Values = [1, 3, 7, 6, 5, 5, 2, SilkSnareRules.Sweep]
        };
        var raw = new Packet();
        notice.Copy().WriteData(raw);
        var message = new CoopSaveUpdate(new Packet(raw.ToArray()));
        Require(message.PartCount == 7, "The capture lost its sweep identifier.");
        bool Valid() => SilkSnareRules.Read(message, 9, "Bonetown", 8, out var key) && key == token;
        Require(Valid() && !SilkSnareRules.Read(message, 0, "Bonetown", 8, out _) &&
            !SilkSnareRules.Read(message, 8, "Bonetown", 8, out _) &&
            !SilkSnareRules.Read(message, 9, "Bonetown", 7, out _) &&
            !SilkSnareRules.Read(message, 9, "Hall", 8, out _), "A capture crossed rooms, visits or sessions.");
        foreach (var role in new[] { true, false }) {
            Require(SilkSnareRules.Route(SilkSnareRules.Request, role, !role) == !role &&
                SilkSnareRules.Route(SilkSnareRules.Capture, role, !role) == role &&
                SilkSnareRules.Route(SilkSnareRules.Cut, role, !role) == role &&
                SilkSnareRules.Route(SilkSnareRules.Plunge, role, !role) == role &&
                SilkSnareRules.Route(SilkSnareRules.Impact, role, !role) == role &&
                !SilkSnareRules.Route(SilkSnareRules.Request, role, role) &&
                !SilkSnareRules.Route(SilkSnareRules.Capture, role, role) &&
                !SilkSnareRules.Route(ushort.MaxValue, role, !role), "A peer could issue an authoritative capture.");
        }
        message.Values[7] = SilkSnareRules.Sweep + .01f;
        Require(!Valid(), "A capture extended the sweep.");
        message.Values.RemoveAt(7);
        Require(!Valid(), "A capture without a deadline was accepted.");
        message.Part = SilkSnareRules.Request;
        Require(Valid(), "A valid request was rejected.");
        foreach (float y in new[] { float.NaN, float.NegativeInfinity, 5f, 6f, -6f }) {
            message.Values[6] = y;
            Require(!Valid(), "Invalid ground was accepted.");
        }
        message.Values[6] = 2;
        message.Values[4] = 99;
        Require(!Valid(), "A distant target was accepted.");
        message.Values = [0, 0, 120, 0, 60, 0, -2];
        Require(Valid(), "A flyer on a long thread was rejected.");
        message.Values = [0, 0, .25f, 0, .1f, 0, -2];
        Require(Valid(), "A flyer on a short thread was rejected.");
        foreach (var length in new[] { 0f, float.NaN, float.PositiveInfinity, float.MaxValue }) {
            message.Values[2] = length;
            Require(!Valid(), "A degenerate or overflowing thread was accepted.");
        }
        message.Part = SilkSnareRules.Capture;
        message.Values = [0, 0, 120, 90, 60, 45, 43, SilkSnareRules.Sweep];
        Require(Valid(), "A capture on a long diagonal was rejected.");
        message.Part = SilkSnareRules.WebCapture;
        Require(Valid() && SilkSnareRules.Route(message.Part, true, false) &&
            !SilkSnareRules.Route(message.Part, false, true), "Only the scene host may authorize web captures.");
        message.Values[5] = 49;
        Require(!Valid(), "An enemy off the diagonal was captured.");
        message.Part = SilkSnareRules.Plunge;
        message.Values = [.4f];
        Require(Valid(), "A last-frame downstrike was rejected.");
        foreach (var at in new[] { -.1f, .401f, float.NaN, float.PositiveInfinity }) {
            message.Values = [at];
            Require(!Valid(), "An invalid plunge time was accepted.");
        }
        message.Part = SilkSnareRules.Impact;
        message.Values = [4, 5, 10, 1];
        Require(Valid(), "A valid impact was rejected.");
        message.Values[3] = 2;
        Require(!Valid(), "Invalid plunge flag.");
        message.Values = [4, 5, 11, 0];
        Require(!Valid(), "Invalid impact height.");
        message.Values = [float.NaN, 5, 4, 0];
        Require(!Valid(), "Invalid impact position.");
        message.Part = SilkSnareRules.Cut;
        Require(!Valid(), "A cut must not move an enemy.");
        message.Values.Clear();
        Require(Valid(), "Host interruption could not be delivered.");
        message.PartnerKey = Guid.Empty.ToString("N");
        Require(!Valid(), "An empty pair token matched.");
        var history = new SilkSnareHistory();
        Require(history.NewMessage(3, 5) && !history.NewMessage(3, 5) && !history.NewMessage(3, 4) &&
            history.NewMessage(1, 4), "Replayed, reordered or unrelated events were not distinguished.");
        var request = new CoopSaveUpdate { PlayerId = 3, Part = SilkSnareRules.Request, ObjectPath = "a" };
        history.WaitForPair(token, request, 1f, .05f);
        history.WaitForPair(token, request, 1f, .05f);
        history.RetryPairs(1.05f, (_, _) => false);
        Require(history.Waiting, "A first-frame request was dropped before both partners were visible.");
        var processed = 0;
        history.RetryPairs(1.1f, (key, item) => {
            Require(key == token && item.PlayerId == 3 && item.ObjectPath == "a", "The pending sweep changed.");
            processed++;
            return true;
        });
        Require(!history.Waiting && processed == 1, "The first contact was processed more than once.");
        history.WaitForPair(token, request, 2f, .7f);
        history.RetryPairs(2.1f, (_, _) => throw new InvalidOperationException("An expired request was retried."));
        history.WaitForPair(token, request, 3f, .05f);
        history.Forget(3);
        Require(!history.Waiting, "A disconnected leader left a pending capture.");
        var end = 4f + SilkSnareRules.Sweep;
        var first = history.Capture(token, "a", end, 4f) ?? throw new InvalidOperationException("First sweep failed.");
        Require(first.End == end && first.Id != 0 && !history.CanCapture(token, "a", 4.01f) &&
            history.Capture(token, "a", end, 4.01f) == null, "A duplicate took a second slot.");
        Require(history.CanCapture(token, "b", 4.1f) && Math.Abs(history.Remaining(token, 4.1f) - .1f) < .001f &&
            history.Capture(token, "b", 4.3f, 4.1f) == first && history.Capture(token, "c", 4.35f, 4.15f) == first &&
            !history.CanCapture(token, "d", 4.16f) && history.Capture(token, "d", end, 4.16f) == null,
            "One sweep must share a deadline and catch at most three distinct flyers.");
        var other = Guid.NewGuid();
        history.Capture(other, "a", end, 4f);
        var next = end + SilkSnareRules.Sweep;
        Require(history.CanCapture(token, "d", end) && history.Remaining(token, end) == SilkSnareRules.Sweep,
            "The same link was unavailable at the previous sweep's deadline.");
        var second = history.Capture(token, "d", next, end) ??
            throw new InvalidOperationException("Next sweep failed.");
        Require(second.End == next && second.Id != first.Id && history.Capture(token, "e", next, end) == second &&
            history.Capture(token, "f", next, end) == second && !history.CanCapture(token, "g", end),
            "The second sweep did not have its own three-flyer limit.");
        Require(history.Impact(token, "a") && !history.Impact(token, "a") && history.Impact(token, "b") &&
            history.Impact(token, "d") && !history.Impact(token, "g") && history.Impact(other, "a"),
            "Impacts were lost or duplicated across sweeps, pairs or victims.");
        Require(history.Capture(token, "a", 9.7f, 9.5f)?.End == 9.7f && history.Impact(token, "a") &&
            !history.Impact(token, "a"), "A new capture of the same flyer lost its impact.");
        var client = new SilkSnareHistory();
        Require(client.Capture(token, "a", end, 4f, first.Id) == first &&
            client.Capture(token, "d", next, 4f, second.Id) == second &&
            client.Capture(token, "e", 4.6f, 4.5f, second.Id) == second &&
            client.Capture(token, "e", 4.6f, 4.5f, second.Id) == null &&
            client.Impact(token, "a") && client.Impact(token, "d"),
            "Same-frame or delayed messages merged or split the host's sweeps.");
        var web = Guid.NewGuid();
        foreach (var path in new[] { "a", "b", "c", "d", "e" }) {
            var caught = history.Capture(web, path, end, 4f, web: true) ??
                throw new InvalidOperationException("Web captures should allow five separate targets.");
            Require(client.Capture(web, path, end, 4f, caught.Id, true) == caught &&
                !history.CanCapture(web, path, 4f), "A web target was dropped or counted twice.");
        }
        Require(!history.CanCapture(web, "f", 4f) && history.Capture(web, "f", end, 4f, web: true) == null &&
            history.CanCapture(web, "f", end) && history.Capture(web, "f", next, end, web: true) != null,
            "The web's five-flyer cap must only apply within one sweep.");
        var downstrike = new CoopHitUpdate { Tag = token.ToString("N"), Path = "a", Took = 7 };
        var packet = new Packet();
        downstrike.Copy().WriteData(packet);
        var received = new CoopHitUpdate();
        received.ReadData(new Packet(packet.ToArray()));
        Require(received.Tag == downstrike.Tag && received.Path == "a" && received.Took == 7,
            "The plunge lost its snare token or its original damage.");
        history.Forget(3);
        Require(history.NewMessage(3, 1), "Reconnecting retained an earlier player's order.");
        Require(SilkSnareRules.CanBind(15, 10, true, true) && !SilkSnareRules.CanBind(15, 15, true, true) &&
            !SilkSnareRules.CanBind(15, 10, true, false) && !SilkSnareRules.CanBind(5, 0, true, true) &&
            !SilkSnareRules.CanBind(15, 10, false, true), "Blocked or fatal blows could capture a target.");
        foreach (var (depth, damage, radius) in new[] {
            (.24f, 5, 0f), (2.99f, 5, 0f), (3f, 10, 2f), (5.99f, 10, 2f), (6f, 20, 3f), (10f, 20, 3f)
        }) {
            Require(SilkSnareRules.Damage(depth, false) == damage && SilkSnareRules.Damage(depth, true) == damage * 2 &&
                SilkSnareRules.Radius(depth, false) == radius && SilkSnareRules.Radius(depth, true) == 4f,
                "Impact tier or downstrike bonus changed.");
            var normal = new SilkFall(depth);
            Require(!normal.CanStrike(-.01f, false) && normal.CanStrike(0f, false) &&
                normal.CanStrike(.4f, false) && !normal.CanStrike(.41f, false) && normal.CanStrike(.45f, true) &&
                !normal.CanStrike(.51f, true) && !normal.Plunge(.401f) && normal.Drop(.4f) == 0,
                "The downstrike window or lag tolerance drifted.");
            CheckFall(normal, 1.2f);
            var plunge = new SilkFall(depth);
            Require(plunge.Plunge(.3f) && !plunge.Plunge(.31f) && !plunge.CanStrike(.32f, false) &&
                plunge.Drop(.3f) == 0 && plunge.Drop(.34f) > 0 && plunge.Touchdown < normal.Touchdown,
                "A plunge could repeat, jump position or fall slower than a normal drop.");
            CheckFall(plunge, 2f);
        }
        history.Clear();
        Require(!history.Impact(token, "c") && history.CanCapture(token, "c", 4.1f),
            "The previous visit retained captures.");
        Console.WriteLine("Silk snare passed: repeated sweeps, downstrikes, authority, damage, landing and immunity.");
    }

    private static void CheckFall(SilkFall fall, float hold) {
        var at = fall.Touchdown;
        Require(fall.Hold == hold && Math.Abs(fall.ImmuneUntil - at - hold - 3f) < .001f,
            "Three seconds of immunity must start after release.");
        Require(fall.Drop(-.1f) == 0 && Math.Abs(fall.Drop(at) - fall.Depth) < .001f &&
            fall.Drop(at + .1f) < fall.Depth && fall.Drop(at + .3f) == fall.Depth,
            "The windup, gravity, ground contact or rebound drifted.");
        for (var frame = 0; frame <= 180; frame++) {
            var drop = fall.Drop(frame / 60f);
            Require(drop >= 0f && drop <= fall.Depth, "The body passed through the floor.");
        }
        Require(!fall.Land(at - .001f) && fall.Land(at) && !fall.CanStrike(at, false) &&
            !fall.Land(at + .05f) && !fall.Plunge(.2f),
            "Landing damage was early, duplicated, or could be upgraded after impact.");
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
