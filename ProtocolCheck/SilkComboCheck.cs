extern alias production;

using System.Numerics;
using production::SSMP.Game.Client.Save;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;

namespace ProtocolCheck;

internal static class SilkComboCheck {
    private static ComboInput Cast(ComboAction action, float x, float time = 10, ulong serial = 1) =>
        new(action, 81, serial, time, new(x, 2), x > 0);

    private static void Require(bool ok, string message) {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run() {
        StormEcho();
        EchoTwins();
        Wire();
        DoubleStitchChecks();
        Pairing();
        LinkedWeb();
        StormOverlap();
        BindOverlap();
        StormTiming();
        Darts();
        Stormpiercer();
        CarriedStorm();
        PierceFeedback();
        LanceDrill();
        GuardPairing();
        GuardSettlement();
        RunePairing();
        RuneFlight();
        Finish();
        CoopEventOrderCheck.CheckSilkComboDelivery();
        Console.WriteLine("Silk combos passed: authority, event order, timing, geometry, cooldowns and settlement.");
    }

    private static void DoubleStitchChecks() {
        var flight = new NailApproach(41, 110, Vector2.UnitX);
        Require(flight.Resolve(41, 110, default) == Vector2.UnitX &&
            flight.Resolve(41, 110, -Vector2.UnitX) == -Vector2.UnitX &&
            flight.Resolve(42, 110, default) == default &&
            flight.Resolve(41, 111, default) == default &&
            default(NailApproach).Resolve(41, 110, default) == default,
            "A buffered nail forgot its approach or borrowed one from another frame or target.");
        var cast = Cast(ComboAction.Silk, -3);
        var packet = cast.Packet(42, "Hall", 3);
        packet.StateName = "Pale Nails";
        Require(ComboInput.Read(packet, 42, "Hall", 3, out var nails) &&
            nails.Packet(42, "Hall", 3).StateName == packet.StateName,
            "Pale Nails became an ordinary silk cast before the first hit.");
        Require(nails.Nails && !nails.Stitch && nails.CanWeave, "Pale Nails lost its cast type.");
        packet.WishValues = [1];
        Require(!ComboInput.Read(packet, 42, "Hall", 3, out _), "Nails carried a spear path.");
        var hit = new NailContact(81, 1, 18, 2, new(-.25f, 2), Vector2.UnitX);
        var wire = hit.Packet(42, "Hall", 3, 11.8f);
        var bytes = new Packet();
        wire.Copy().WriteData(bytes);
        Require(NailContact.Read(new(new Packet(bytes.ToArray())), out var decoded) && decoded == hit,
            "A hit lost the nail or original strike number.");
        wire.Values[2] = 0;
        Require(!NailContact.Read(wire, out _), "A stationary nail supplied a direction.");
        var centre = new Vector2(0, 2);
        var eye = new Vector2(2, 2);
        Require(DoubleStitch.Flanks(hit, centre, eye) &&
            DoubleStitch.Flanks(hit, centre, new(.5f, 2 + MathF.Sqrt(.75f))) &&
            !DoubleStitch.Flanks(hit, centre, new(.49f, 2.87f)) &&
            !DoubleStitch.Flanks(hit, centre, centre) &&
            !DoubleStitch.Flanks(hit, centre, new(-1, 2)) &&
            !DoubleStitch.Flanks(hit, centre, new(2.26f, 2)) &&
            DoubleStitch.Flanks(hit with { Direction = -Vector2.UnitX }, centre, new(-2, 2)),
            "The two sides, inclusive 120 degree angle or 2.5 radius changed.");
        var inbox = new NailInbox<string>();
        inbox.Report(1, hit, 11.8f);
        inbox.Confirm(2, 18, "other player", 11.8f);
        inbox.Confirm(1, 19, "other enemy", 11.8f);
        var matched = 0;
        bool Match(ushort peer, NailContact contact, float at, string target) {
            Require(peer == 1 && (contact.Strike == 18 ? target == "boss" : target == "other enemy"),
                "An unrelated hit was used for a stitch.");
            matched++;
            return true;
        }
        inbox.Tick(11.8f, Match);
        Require(matched == 0, "A report did damage without a matching wound.");
        inbox.Confirm(1, 18, "boss", 11.84f);
        inbox.Report(1, hit with { Strike = 19, Index = 3 }, 11.8f);
        inbox.Tick(11.85f, Match);
        inbox.Report(1, hit, 11.8f);
        inbox.Confirm(1, 18, "boss", 11.9f);
        inbox.Tick(11.9f, Match);
        Require(matched == 2, "Out-of-order or duplicate hits changed the stitch count.");

        var book = new SilkCombo();
        var storm = Cast(ComboAction.Storm, 2, 10.1f);
        static ComboLink Free(ushort a, ushort b) => ComboLink.Free;
        ComboPair? Try(NailContact contact, float at = 11.8f) =>
            book.PairNail(1, contact, at, centre, Free, _ => eye, out _);
        Require(book.Accept(1, nails, 10, 10) && book.Accept(2, storm, 10.1f, 10.1f) &&
            book.Match(10.1f, true, Free) is { Form: ComboForm.Web } &&
            book.Match(10.2f, true, Free) == null && book.CanEnterStorm(2),
            "A provisional web consumed the storm before a nail hit.");
        book.Match(11.8f, true, Free);
        Require(book.PairNail(1, hit with { Index = 1, Direction = -Vector2.UnitX }, 11.8f, centre, Free,
                _ => eye, out var retry) == null && !retry && book.CanEnterStorm(2) &&
            Try(hit) is { Form: ComboForm.DoubleStitch, A.Peer: 1, B.Peer: 2 } && !book.CanEnterStorm(2) &&
            Try(hit) == null && book.Accept(2, storm with { Action = ComboAction.Extend, Time = 11.9f }, 11.9f, 11.9f) &&
            Try(hit, 11.9f) == null && Try(hit with { Index = 3 }, 11.9f) != null,
            "An early miss, late join, duplicate or refresh broke the three-nail limit.");
        var show = new ComboShow(Guid.NewGuid(), ComboForm.DoubleStitch, ComboPhase.Live, 0, 1, 2, 1, 1,
            eye, hit.Point, hit.Direction, centre, .35f, .05f) { StitchIndex = 2, StitchTarget = -37 };
        Require(ComboShow.Read(show.Packet(42, "Hall", 3, 81, 1, 11.8f), 42, "Hall", 3, out var copy) &&
            copy == show && !ComboShow.Read((show with { StitchIndex = 4 }).Packet(42, "Hall", 3, 81, 2, 11.8f),
                42, "Hall", 3, out _) && DoubleStitch.Damage(1) == 4 && DoubleStitch.Damage(2) == 4 &&
            DoubleStitch.Damage(3) == 6 && DoubleStitch.Damage(4) == 0,
            "Invalid stitch payload or damage schedule.");
        book.Clear(0);
        var link = new SeenSilk(2, 55);
        Require(book.Accept(1, nails with { LinkPair = 55 }, 10, 10, link) &&
            book.TakeLinkedWeb(_ => link) is { } web && show.SupersedesWeb(web) &&
            book.Accept(2, storm, 11, 11) && Try(hit, 10.99f) == null && Try(hit) != null &&
            book.Accept(2, storm with { Action = ComboAction.StormEnd, Time = 11f }, 11.9f, 11.9f) &&
            book.Accept(3, storm, 11.9f, 11.9f) && Try(hit with { Index = 3 }, 12) == null,
            "Nails paired before a storm, lost a linked web slot or switched partners after a storm ended.");
        book.Clear(0);
        Require(book.Accept(1, nails, 10, 10) &&
            book.PairNail(1, hit, 10.2f, centre, Free, _ => eye, out retry) == null && retry &&
            book.Accept(2, storm, 10.1f, 10.23f) &&
            book.PairNail(1, hit, 10.2f, centre, (_, _) => ComboLink.Blocked, _ => eye, out retry) == null &&
            !retry && Try(hit with { Serial = 2 }) == null && Try(hit with { Run = 12 }) == null,
            "A late cast, obstructed player or mismatched nail set was handled incorrectly.");
        var pair = Try(hit, 10.2f)!.Value;
        Require(!DoubleStitch.CanHit(pair, .049f, 0) && DoubleStitch.CanHit(pair, .05f, .35f * .35f) &&
            !DoubleStitch.CanHit(pair, .06f, .351f * .351f) &&
            book.Accept(2, storm with { Action = ComboAction.StormEnd, Time = 10.24f }, 10.24f, 10.24f) &&
            !DoubleStitch.CanHit(pair, .05f, 0), "A stitch hit too soon, out of reach or after the storm.");
        book.Forget(1, 10.3f);
        Require(!book.Accept(1, nails, 10, 10.4f) && Try(hit with { Index = 3 }) == null,
            "A departed nail caster left a live cast.");
        inbox.Report(1, hit with { Strike = 20 }, 12);
        inbox.Forget(1);
        inbox.Confirm(1, 20, "stale", 12.1f);
        inbox.Tick(12.1f, Match);
        inbox.Clear();
        Require(matched == 2 && !inbox.HasEntries, "Room cleanup retained a nail hit.");
        book.Clear(0);
        var rage = Cast(ComboAction.Silk, 1, 10.8f) with { Rage = true };
        Require(!book.Accept(1, nails with { Rage = true }, 10, 10) &&
            book.Accept(1, nails, 10, 10) && book.Accept(2, storm, 10.1f, 10.1f) &&
            book.Match(10.1f, true, Free) is { Form: ComboForm.Web } &&
            book.Accept(3, rage, 10.8f, 10.8f) && book.Match(10.8f, true, Free) is { Form: ComboForm.RuneSurge } &&
            Try(hit) == null, "An unlaunched nail blocked Rune Vortex or reused its storm.");
    }

    private static void Wire() {
        static CoopSaveUpdate Copy(CoopSaveUpdate data) {
            var packet = new Packet();
            data.Copy().WriteData(packet);
            return new(new Packet(packet.ToArray()));
        }
        var cast = Cast(ComboAction.Dart, 1);
        var linked = cast with { LinkPair = -57 };
        Require(ComboInput.Read(Copy(linked.Packet(42, "Hall", 3)), 42, "Hall", 3, out var signalled) &&
            signalled == linked, "A cast lost its link identity.");
        var winding = linked with { EchoStart = 9.625f };
        var windup = Copy(winding.Packet(42, "Hall", 3));
        Require(windup.Bytes.Length == 4 && BitConverter.ToSingle(windup.Bytes, 0) == .375f &&
            ComboInput.Read(windup, 42, "Hall", 3, out var timed) && timed == winding,
            "A dart lost the relative windup or sent a local clock value.");
        foreach (var invalid in new[] { float.NaN, float.NegativeInfinity, -.001f, .451f }) {
            windup.Bytes = BitConverter.GetBytes(invalid);
            Require(!ComboInput.Read(windup, 42, "Hall", 3, out _), "Invalid windup accepted.");
        }
        windup.Bytes = [0, 0, 0];
        Require(!ComboInput.Read(windup, 42, "Hall", 3, out _), "An incomplete windup was accepted.");
        windup.Bytes = BitConverter.GetBytes(.45f);
        Require(ComboInput.Read(windup, 42, "Hall", 3, out _), "The windup limit was exclusive.");
        var storm = winding with { Action = ComboAction.Storm };
        var legacy = storm with { EchoStart = null };
        Require(ComboInput.Read(Copy(storm.Packet(42, "Hall", 3)), 42, "Hall", 3, out var fresh) &&
            fresh == storm && ComboInput.Read(Copy(legacy.Packet(42, "Hall", 3)), 42, "Hall", 3, out var old) &&
            old == legacy, "A storm lost its windup or required it from an older client.");
        windup.PartCount = (ushort) ComboAction.Silk;
        Require(!ComboInput.Read(windup, 42, "Hall", 3, out _) &&
            (winding with { Action = ComboAction.Silk }).Packet(42, "Hall", 3).Bytes.Length == 0,
            "An ordinary silk cast sent or accepted a windup.");
        var book = new SilkCombo();
        Require(!book.Accept(1, winding with { EchoStart = float.NaN }, 10, 10) &&
            !book.Accept(1, winding with { EchoStart = 9.54f }, 10, 10) &&
            !book.Accept(1, winding with { EchoStart = 10.01f }, 10, 10) &&
            !book.Accept(1, winding with { Action = ComboAction.Extend }, 10, 10) &&
            book.Accept(1, winding with { Action = ComboAction.Silk }, 10, 10) &&
            book.Casts is [{ Start.EchoStart: null }], "A local cast bypassed the windup rules.");
        var web = ComboShow.Empower(new(5, linked, 10), new(7, -57));
        var strike = web.WithWebHit(new(-1, 3), .4f);
        Require(ComboShow.Read(Copy(strike.Packet(42, "Hall", 3, 21, 11, 10)), 42, "Hall", 3, out var synced) &&
            synced == strike && synced.WebImpact && synced.Localize(7, 9).MatchesLink(new(ComboWire.Self, -57)) &&
            !ComboShow.Read(Copy(web.WithWebHit(default, 3f).Packet(42, "Hall", 3, 21, 12, 10)), 42, "Hall", 3, out _),
            "A web impact lost its contact, age or partner, or outlived the web.");
        var input = Copy(cast.Packet(42, "Hall", 3));
        Require(ComboWire.Route(input.Part, false, true) && !ComboWire.Route(input.Part, true, false) &&
            ComboInput.Read(input, 42, "Hall", 3, out var read) && read == cast, "Invalid cast route or payload.");
        Require(!ComboInput.Read(input, 42, "Hall", 4, out _) && !ComboInput.Read(input, 43, "Hall", 3, out _) &&
            !ComboInput.Read(input, 42, "Other", 3, out _), "A cast crossed a visit, session or scene.");
        input.Values[0] = float.NaN;
        Require(!ComboInput.Read(input, 42, "Hall", 3, out _), "Non-finite trajectory accepted.");
        var show = new ComboShow(Guid.NewGuid(), ComboForm.Cocoon, ComboPhase.Burst, 2, 5, 9,
            ulong.MaxValue, 12, new(1, 2), new(3, 4), default, default, 1.4f, .45f);
        var result = Copy(show.Packet(42, "Hall", 3, 21, 15, 10));
        Require(ComboWire.Route(result.Part, true, false) && !ComboWire.Route(result.Part, false, true) &&
            !ComboWire.Route(result.Part, false, false) && !ComboWire.Route(9, true, false) &&
            ComboShow.Read(result, 42, "Hall", 3, out var other) && show == other, "Invalid host result.");
        var mapped = show.Localize(5, 7);
        Require(mapped.First == ComboWire.Self && mapped.Second == 9 &&
            (show with { First = ComboWire.Self }).Localize(9, 7).First == 7, "Wrong player got the reward.");
        result.Values[0] = float.PositiveInfinity;
        Require(!ComboShow.Read(result, 42, "Hall", 3, out _), "Malformed effect accepted.");
        var both = show with { Phase = ComboPhase.Live, Mask = 3 };
        Require(!ComboShow.Read(Copy(both.Packet(42, "Hall", 3, 21, 16, 10)), 42, "Hall", 3, out _),
            "A single cocoon gave two shields.");
        var trail = show with { Form = ComboForm.Pierce, Phase = ComboPhase.Live, Mask = 0 };
        var wave = trail with { Form = ComboForm.Storm, Phase = ComboPhase.Burst, Radius = 9.4f, Duration = .42f };
        Require(ComboShow.Read(Copy(wave.Packet(42, "Hall", 3, 21, 19, 10)), 42, "Hall", 3, out var final) &&
            final == wave, "The fully extended vortex lost its final sweep in transit.");
        var late = Copy(trail.Packet(42, "Hall", 3, 21, 20, 10));
        late.Bytes = [2];
        var guest = new SilkCombo();
        Require(ComboShow.Read(late, 42, "Hall", 3, out var priorEcho), "An echo follow-up could not be decoded.");
        guest.ObserveStormUse(priorEcho, id => id == trail.Second);
        Require(guest.CanEnterStorm(trail.Second, false), "An old echo marked the next active storm as spent.");
        var beat = trail with { EchoBeat = true, FromEcho = true };
        Require(ComboShow.Read(Copy(beat.Packet(42, "Hall", 3, 21, 21, 10)), 42, "Hall", 3, out var combined) &&
            combined == beat, "An echo lost its shared slow-motion flag.");
        foreach (var form in new[] { ComboForm.Storm, ComboForm.Corridor }) {
            foreach (var echo in new[] { false, true }) {
                var twin = beat with { Form = form, FromEcho = echo };
                Require(ComboShow.Read(Copy(twin.Packet(42, "Hall", 3, 21, 22, 10)), 42, "Hall", 3, out var readTwin) &&
                    readTwin == twin, "A twin storm lost its resonance or slow-motion flag.");
            }
            var relay = beat with { Form = form };
            guest.ObserveStormUse(relay, _ => true);
            Require(guest.CanEnterStorm(relay.Second, false) && !guest.CanEnterStorm(relay.First, false) &&
                !relay.SupersedesWeb(web with { First = relay.Second, Second = relay.First, FirstCast = 13 }) &&
                relay.SupersedesWeb(web with { First = relay.Second, Second = relay.First, FirstCast = 12 }),
                "A relayed storm consumed another cast or missed its own.");
            guest.ReleaseStorms(_ => false);
        }
        Require(!ComboShow.Read(Copy((web with { FromEcho = true }).Packet(42, "Hall", 3, 21, 23, 10)),
            42, "Hall", 3, out _), "A web claimed a storm echo.");
        var nextWind = new StormEchoNotice(ComboWire.Self, 12, default) { Opening = true };
        var opening = nextWind.Packet(42, "Hall", 3, 21, 24, 10);
        opening.PlayerId = 8;
        opening.TargetId = 3;
        Require(StormEchoNotice.Read(Copy(opening), 42, "Hall", 3, out var next) &&
            next is { Owner: 8, Opening: true, Serial: 12 } &&
            guest.NoteStorm(next.Owner, next.Serial) && guest.Superseded(next.Owner, 11) &&
            !guest.NoteStorm(next.Owner, 11) && !guest.Superseded(next.Owner, 12),
            "A delayed echo replaced a newer storm or the start was treated as an eye.");
        guest.Forget(8, 11);
        Require(!guest.Superseded(8, 1), "The last storm serial survived a departure.");
        var contact = new StormContact(beat.Token, new(12, 3));
        var hitNotice = contact.Packet(42, "Hall", 3, 21, 25, 11);
        hitNotice.PlayerId = 8;
        hitNotice.TargetId = 3;
        var pulse = new StormMotion(10, 1.65f);
        Require(StormContact.Read(Copy(hitNotice), out var hit) && hit == contact &&
            !ComboShow.Read(hitNotice, 42, "Hall", 3, out _) && pulse.AcceptContact(25, .01f) &&
            !pulse.AcceptContact(25, 0f) && !pulse.AcceptContact(24, .02f) && !pulse.AcceptContact(26, .1f),
            "A duplicate or late contact replayed a hit or replaced the storm.");
        hitNotice.Part = ComboWire.Input;
        pulse.Refresh(10.45f, 1.65f, true);
        Require(!StormContact.Read(hitNotice, out _) && !pulse.AcceptContact(27, 0f),
            "A client hit marker or a contact after folding was displayed.");
        late.Bytes = [4];
        Require(!ComboShow.Read(late, 42, "Hall", 3, out _), "Unknown echo flags accepted.");
        var cross = trail with { Form = ComboForm.Cross, C = new(1, 4), D = new(3, 2) };
        Require(!ComboShow.Read(Copy(cross.Packet(42, "Hall", 3, 21, 17, 10)), 42, "Hall", 3, out _),
            "A disabled Crosscut was accepted from the host.");
        var impact = trail with { Phase = ComboPhase.Burst, D = new(6, 2) };
        Require(ComboShow.Read(Copy(impact.Packet(42, "Hall", 3, 21, 17, 10)), 42, "Hall", 3, out var burst) &&
            burst.D == impact.D && burst.ReplacesPierceTrail(trail) &&
            burst.Localize(5, 7).ReplacesPierceTrail(trail.Localize(5, 7)) &&
            !burst.ReplacesPierceTrail(trail with { FirstCast = 8 }) &&
            !burst.ReplacesPierceTrail(trail with { Second = 7 }) &&
            !burst.ReplacesPierceTrail(burst) && !burst.ReplacesPierceTrail(both),
            "A rift impact failed to replace only its own trail.");
        LancePairing();
    }

    private static void LancePairing() {
        var book = new SilkCombo();
        var first = SpearFlight.Sample(0, 7000);
        var next = SpearFlight.Sample(40, 9000);
        var spear = Cast(ComboAction.Silk, 0) with { Right = true, Spear = [first] };
        var flight = spear with { Spear = [first, next, 0] };
        var storm = Cast(ComboAction.Storm, 10);
        var packet = new Packet();
        flight.Packet(42, "Hall", 3).Copy().WriteData(packet);
        var input = new CoopSaveUpdate(new Packet(packet.ToArray()));
        Require(ComboInput.Read(input, 42, "Hall", 3, out var sampled) && sampled.Spear is { } points &&
            points.SequenceEqual(flight.Spear!) && sampled with { Spear = null } == flight with { Spear = null },
            "The measured spear flight did not round-trip.");
        input.WishValues = [next, first];
        Require(!ComboInput.Read(input, 42, "Hall", 3, out _) &&
            !SpearFlight.Valid([0]) && !SpearFlight.Valid([first, 0, next]) &&
            !SpearFlight.Valid([first, SpearFlight.Sample(50, 30000)]), "Invalid spear flight accepted.");

        bool Send(ushort id, ComboInput cast, SeenSilk? link = null) =>
            book.Accept(id, cast, cast.Time, MathF.Min(10.1f, cast.Time + .1f), link);
        ComboPair? Match(bool web = true, bool open = true) =>
            book.Match(10.1f, web, (_, _) => ComboLink.Free, lanceOpen: (_, _, _) => open);
        Require(Send(2, storm with { Time = 8f }) && Send(1, spear) && Match() == null &&
            !Send(1, flight with { Right = false }) && Send(1, flight) &&
            Match(false) is { Form: ComboForm.Lance, Entry.X: 7.5f } &&
            !Send(1, spear) && !book.CanEnterStorm(2) && Match() == null,
            "An extended storm missed a real entry, reused a cast or trusted a changed bearing.");
        book.Clear(0);
        Require(Send(1, spear) && Send(2, storm) && Match() == null && Send(1, flight) &&
            Match() is { Form: ComboForm.Lance }, "A pending spear triggered a web before entering the storm.");
        book.Clear(0);
        Require(Send(1, flight) && !Send(1, spear) && Send(2, storm) &&
            Match(open: false) is { Form: ComboForm.Web }, "A spear through a wall suppressed the web fallback.");
        foreach (var miss in new[] {
            storm with { Position = new(10, 4.5f) }, storm with { Position = new(-10, 2) },
            storm with { Position = new(1, 2) }, storm with { Position = new(14, 2) },
            storm with { Time = 10.02f }
        }) {
            book.Clear(0);
            Require(Send(1, flight) && Send(2, miss) && Match() is { Form: ComboForm.Web },
                "A graze, backward throw, inside start, short flight or late storm launched a lance.");
        }
        book.Clear(0);
        Require(Send(2, storm with { Action = ComboAction.StormEnd, Time = 10.005f }) && Send(2, storm) &&
            Send(1, flight) && Match(false) is { Form: ComboForm.Lance },
            "The spear entered just after a natural storm end but missed the echo.");
        book.Clear(0);
        var link = new SeenSilk(2, 87);
        Require(Send(1, spear with { LinkPair = 87 }, link), "A linked throw was rejected.");
        var web = book.TakeLinkedWeb(_ => link);
        Require(web.HasValue && Send(1, flight with { LinkPair = 87 }, link) && Send(2, storm) &&
            Send(2, storm with { Action = ComboAction.StormEnd, Time = 10.02f }) &&
            Match() is { Form: ComboForm.Lance } && (web.Value with { Form = ComboForm.Lance }).SupersedesWeb(web.Value),
            "A linked web stole the spear or a late report lost its in-storm crossing.");
    }

    private static void Pairing() {
        var book = new SilkCombo();
        bool Send(ushort id, ComboInput input, float now = 10.6f) => book.Accept(id, input, input.Time, now);
        ComboPair? Match(bool web = true) => book.Match(10.6f, web, (_, _) => ComboLink.Free);
        var first = Cast(ComboAction.Storm, -1);
        var second = Cast(ComboAction.Storm, 1, 10.5f);
        Require(!Send(1, first, 12) && !Send(1, first, 9) && Send(1, first) && !Send(1, first) &&
            Send(1, second with { Serial = 2 }) && Match() == null, "Duplicate, stale or solo cast matched.");
        Require(Send(2, second) && Match() is { Form: ComboForm.Storm } && Match() == null &&
            !Send(2, second), "Inclusive half-second window or single use failed.");
        book.Clear(9);
        Require(Send(3, Cast(ComboAction.Silk, 1, 10.501f)) && Send(1, first) && Match() == null,
            "A different silk skill bypassed the half-second window.");
        book.Clear(9);
        Require(Send(2, second with { Position = new(9, 2) }) && Send(1, first) &&
            Match() is { Form: ComboForm.Corridor }, "Distant storms failed.");
        book.Clear(9);
        var silk = Cast(ComboAction.Silk, 0);
        Send(1, silk);
        Send(2, Cast(ComboAction.Silk, 3));
        Send(3, Cast(ComboAction.Silk, 7));
        Require(Match(false) == null && book.Match(10.6f, true, (a, b) =>
            a == 1 && b == 3 ? ComboLink.Linked : ComboLink.Free) is { A.Peer: 1, B.Peer: 3, Form: ComboForm.Web } &&
            Match() == null, "A link lost priority or a third player reused a skill.");
        book.Clear(9);
        Send(1, silk);
        Send(2, Cast(ComboAction.Silk, 5));
        Send(3, Cast(ComboAction.Silk, 1));
        Require(Match() is { A.Peer: 1, B.Peer: 3 }, "Nearest available pair lost.");
        book.Clear(9);
        Send(1, first);
        book.Forget(1, 10.55f);
        Require(!Send(1, first) && Send(2, second) && Match() == null, "Departure left a stale cast.");
        book.Clear(10.55f);
        Require(!Send(2, second), "An earlier scene's cast survived reset.");
    }

    private static void LinkedWeb() {
        var book = new SilkCombo();
        SeenSilk? Partner(ushort id) => new((ushort) (3 - id), -57);
        bool Send(ushort id, ComboAction action, float at = 10, ulong serial = 1) =>
            book.Accept(id, Cast(action, id == 1 ? -4 : 0, at, serial) with { LinkPair = -57 }, at, at, Partner(id));
        ComboPair? Match(float now) => book.Match(now, true, (_, _) => ComboLink.Linked);

        foreach (var id in new ushort[] { 1, 2 }) {
            book.Clear(9);
            Require(Send(id, ComboAction.Silk) && Match(10) == null &&
                book.TakeLinkedWeb(Partner) is { LinkedWeb: true, Duration: 3f } web &&
                web.First == id && web.Second == 3 - id && web.MatchesLink(Partner(id)) &&
                !web.MatchesLink(null) && !web.MatchesLink(new(web.Second, 12)) &&
                !Send(id, ComboAction.Silk) && book.TakeLinkedWeb(Partner) == null,
                "A linked cast must empower only its own link once, from either end.");
        }
        book.Clear(9);
        Require(book.Accept(1, Cast(ComboAction.Silk, 1), 10, 10, Partner(1)) && book.TakeLinkedWeb(Partner) == null,
            "A newly joined link reused an earlier cast.");
        Require(book.Accept(1, Cast(ComboAction.Silk, 1, 10, 9) with { LinkPair = -56 }, 10, 10, Partner(1)) &&
            book.TakeLinkedWeb(Partner) == null, "A late cast empowered a replacement link.");
        Require(Send(1, ComboAction.Dash, 10, 2) && Send(2, ComboAction.Bind) && book.TakeLinkedWeb(Partner) == null,
            "A dash or bind empowered the line.");
        Require(Send(1, ComboAction.Silk, 11, 3) && book.TakeLinkedWeb(_ => null) == null &&
            book.TakeLinkedWeb(Partner) == null, "A suspended link queued an old cast.");
        book.Clear(9);
        Require(Send(1, ComboAction.Storm) && book.TakeLinkedWeb(Partner) is { } first &&
            Send(1, ComboAction.Extend, 10.7f) && book.TakeLinkedWeb(Partner) == null &&
            book.CanEnterStorm(1) && Send(2, ComboAction.Storm, 11) && Match(11) is { Form: ComboForm.Storm } &&
            book.TakeLinkedWeb(Partner) == null && first.Form == ComboForm.Web,
            "The link consumed a storm or replayed the web on extension or fusion.");
        book.Clear(9);
        Send(2, ComboAction.Storm);
        var live = book.TakeLinkedWeb(Partner)!.Value;
        book.ObserveStormUse(live, _ => true);
        Require(book.CanEnterStorm(2, false) && Send(1, ComboAction.Dart, 10.6f) &&
            book.TakeLinkedWeb(Partner) is { } next && next.MatchesLink(Partner(1)) &&
            book.Accept(1, Cast(ComboAction.DartEnd, 4, 10.8f), 10.8f, 10.8f) &&
            Match(10.8f) is { Form: ComboForm.Pierce } && book.TakeLinkedWeb(Partner) == null,
            "A linked web blocked a later dart crossing.");
        book.Clear(9);
        Send(1, ComboAction.Storm);
        Send(2, ComboAction.Silk);
        Require(Match(10) == null && book.TakeLinkedWeb(Partner) is { LinkedWeb: true } &&
            book.CanEnterStorm(1), "Same-frame linked casts stole a storm for an ordinary web.");
        var hit = (live with { Mask = 0 }).WithWebHit(default, .8f);
        book.ObserveStormUse(hit, _ => true);
        Require(book.CanEnterStorm(2, false), "A web hit consumed a later storm.");
        var takeover = live with { Form = ComboForm.Pierce, First = 1, Second = 2, Mask = 0 };
        Require(takeover.SupersedesWeb(live) && !takeover.SupersedesWeb(hit) &&
            !(takeover with { First = 3, Second = 4 }).SupersedesWeb(live),
            "A dedicated combo replaced the wrong web.");
    }

    private static void EchoTwins() {
        var book = new SilkCombo();
        void Send(ushort peer, ComboInput input) =>
            Require(book.Accept(peer, input, input.Time, input.Time), $"Lost {input.Action} at {input.Time}.");
        void Close() {
            book.Clear(0);
            Send(1, Cast(ComboAction.Storm, 16, 9));
            Send(1, Cast(ComboAction.StormEnd, 0, 10));
        }
        ComboPair? Match(float now) => book.Match(now, true, (_, _) => ComboLink.Free);
        Close();
        var wind = Cast(ComboAction.Storm, 6, 10.7f);
        Send(2, wind);
        Require(Match(10.7f) is { Form: ComboForm.Storm, EchoTwin: true, A.Peer: 2, B.End.X: 0f } &&
            book.EchoStorm(1, 10.7f) == null && !book.CanEnterStorm(2) && Match(10.7f) == null,
            "A fresh storm could not join a frozen storm eye exactly once at distance six.");
        Close();
        var remote = Cast(ComboAction.Storm, 10, 101) with { EchoStart = 100.625f };
        Require(ComboInput.Read(remote.Packet(42, "Hall", 3), 42, "Hall", 3, out var decoded) &&
            book.Accept(2, decoded, 11.1f, 11.35f) && Match(11.35f) is { Form: ComboForm.Corridor, EchoTwin: true },
            "A late storm report lost the windup grace period or used the old casting position.");
        Close();
        Send(2, wind);
        Require(book.Match(10.7f, true, (_, _) => ComboLink.Free,
            echoLink: (_, _) => ComboLink.Blocked) == null, "A wall between the new cast and the echo was ignored.");
        var held = book.Match(10.7f, true, (_, _) => ComboLink.Blocked,
            echoLink: (a, b) => a.Peer == 2 && b.End.X == 0 ? ComboLink.Free : ComboLink.Blocked);
        Require(held is { } echo && !echo.FoldEcho(.45f) && echo.FoldEcho(.46f) && !echo.Grow &&
            echo.A.Apply(wind with { Action = ComboAction.StormEnd, Time = 10.76f }) &&
            echo.FoldEcho(.06f) && !echo.FinalWave, "An echo grew, stopped too late or duplicated the final wave.");
        foreach (var update in new[] { ComboAction.Extend, ComboAction.StormEnd }) {
            Close();
            Send(1, Cast(update, 8, 10.4f, 2));
            Send(2, wind);
            Require(book.Superseded(1, 1) && book.EchoStorm(1, 10.7f) == null && Match(10.7f) == null &&
                book.Accept(1, Cast(ComboAction.Storm, 8, 10.3f, 2), 10.3f, 10.71f),
                "An early update left an older eye active or prevented the matching start.");
        }
        Close();
        Send(2, wind with { EchoStart = 9.9f, Time = 10.2f });
        Require(Match(10.2f) is { EchoTwin: true }, "A windup spanning the end of a storm missed its echo.");
        foreach (var (start, at) in new[] { (9.8f, 9.99f), (10.8f, 10.8f), (10.55f, 11f) }) {
            Close();
            Send(2, wind with { EchoStart = start, Time = at });
            Require(Match(at) == null, "A storm joined outside the echo or windup window.");
        }
        foreach (var end in new[] { ComboAction.StormEnd, ComboAction.Cancel }) {
            Close();
            Send(2, Cast(end, 6, 10.75f));
            Send(2, wind);
            Require(Match(10.75f) == null, "A late storm start revived an ended or cancelled cast.");
        }
        Close();
        Send(2, wind);
        Send(3, Cast(ComboAction.Storm, 20, 10.72f));
        Require(book.Match(10.72f, true, (a, b) => a == 1 || b == 1 ? ComboLink.Linked : ComboLink.Free) is { Form: ComboForm.Corridor, EchoTwin: false, A.Peer: 2, B.Peer: 3 } && book.EchoStorm(1, 10.72f) != null,
            "A linked echo took priority over two live storms.");
        Close();
        Send(2, wind);
        Send(3, Cast(ComboAction.Storm, 24, 10.72f));
        Send(4, Cast(ComboAction.Storm, 28, 10.72f));
        Send(5, Cast(ComboAction.Silk, 6, 10.74f) with { Rage = true });
        static ComboLink Groups(ushort a, ushort b) => (a, b) switch {
            (1, 2) or (2, 1) => ComboLink.Linked,
            (3, 4) or (4, 3) or (2, 5) or (5, 2) => ComboLink.Free,
            _ => ComboLink.Blocked
        };
        Require(book.Match(10.75f, true, Groups) is { EchoTwin: true, A.Peer: 2, B.Peer: 1 } &&
            book.Match(10.75f, true, Groups) is { EchoTwin: false, A.Peer: 3, B.Peer: 4 },
            "Unrelated living storms displaced a linked echo in a separate group.");
        Close();
        Send(1, Cast(ComboAction.Storm, 12, 10.1f, 2));
        Send(1, Cast(ComboAction.Cancel, 12, 10.2f, 2));
        Send(2, wind);
        Require(book.EchoStorm(1, 10.7f) == null && Match(10.7f) == null,
            "Cancelling a newer storm revived a previous echo.");
        book.Clear(0);
        Send(2, Cast(ComboAction.Storm, 10, 10.1f));
        Require(book.Accept(1, Cast(ComboAction.StormEnd, 0, 10), 10, 10.2f) &&
            book.Accept(1, Cast(ComboAction.Storm, 16, 9.6f), 9.6f, 10.2f) &&
            Match(10.2f) is { Form: ComboForm.Corridor, EchoTwin: true, A.Peer: 2, B.End.X: 0 },
            "Reversed delivery changed which storm supplied the frozen eye.");
    }

    private static void StormOverlap() {
        var book = new SilkCombo();
        void Signal(ushort id, ComboAction action, float at, float x = 1f, ulong serial = 1) =>
            book.Accept(id, Cast(action, x, at, serial), at, at);
        ComboPair? Match(float now) => book.Match(now, true, (_, _) => ComboLink.Free);
        Signal(1, ComboAction.Storm, 0f);
        Signal(1, ComboAction.Extend, .4f);
        Signal(2, ComboAction.Storm, .6f, 5);
        Require(Match(.6f) is { Form: ComboForm.Storm, A.At: 0, A.Changed: .4f, B.At: .6f },
            "A teammate could not join an active storm after 600 ms without resetting its clock.");
        Signal(3, ComboAction.Storm, .61f);
        Require(Match(.61f) == null, "A third storm reused a matched cast.");
        book.Clear(1);
        Signal(1, ComboAction.Storm, 1);
        Signal(1, ComboAction.Cancel, 1.3f);
        Signal(2, ComboAction.Storm, 1.31f);
        Require(Match(1.31f) == null, "An interrupted storm was revived.");
        book.Clear(2);
        Signal(1, ComboAction.Storm, 2);
        Signal(2, ComboAction.Storm, 4, 12);
        Require(Match(4) is { Form: ComboForm.Corridor }, "An active storm expired while still casting.");
        book.Clear(5);
        Signal(1, ComboAction.Storm, 5);
        Signal(1, ComboAction.Storm, 5.2f, 12, 2);
        Signal(1, ComboAction.StormEnd, 5.3f, 12, 2);
        Signal(2, ComboAction.Storm, 5.4f);
        Require(Match(5.4f) is { Form: ComboForm.Corridor, A.Peer: 2, B.Peer: 1, B.Start.Serial: 2, EchoTwin: true },
            "The echo came from a superseded storm.");
        book.Clear(6);
        Signal(1, ComboAction.Storm, 6);
        Signal(2, ComboAction.Storm, 8, 12);
        Require(book.Match(8, true, (_, _) => ComboLink.Free, id => id != 1) == null,
            "A missing end signal left a stale storm in the room.");
    }

    private static void StormTiming() {
        var motion = new StormMotion(0, StormMotion.VortexRadius);
        Require(motion.Opacity(0) == 1f && motion.Opacity(.15f) < .1f, "Native storms did not fade.");
        var previous = motion.Radius(0);
        Require(previous == 6f, "The combined vortex did not open at full reach.");
        for (var i = 0; i < 3; ++i) {
            var start = .2f * (i + 1);
            var next = StormMotion.ExtendVortex(previous);
            Require(next == previous + .75f, "A paired extension missed its vortex step.");
            motion.Refresh(start, next, false);
            for (var frame = 0; frame < 8; frame++) {
                var at = start + frame / 60f;
                var radius = motion.Radius(at);
                Require(radius >= previous && radius <= next && motion.Age(at) == at,
                    "An extension reset the rotation or shrank the storm.");
                previous = radius;
            }
            Require(previous == next, "Extension did not reach the new boundary.");
        }
        motion.Refresh(.8f, StormMotion.ExtendVortex(previous), false);
        Require(previous == 8.25f && motion.Radius(.9f) == previous && motion.GrowthAge(.9f) > .29f,
            "A capped vortex grew again or replayed its expansion.");
        motion.Refresh(1, previous, true);
        motion.Refresh(1.06f, previous + .75f, false);
        Require(motion.Fold(1) == 0f && motion.Fold(1.06f) is > 0f and < 1f && motion.Fold(1.13f) == 1f &&
            motion.Radius(1.2f) == previous && motion.Opacity(1.2f) == 1f,
            "A late extension kept the combined visual alive or hid the remaining storm.");
    }

    private static void Darts() {
        var book = new SilkCombo();
        var a = Cast(ComboAction.Dart, -4);
        var b = Cast(ComboAction.Dart, 4);
        book.Accept(1, a, 10, 10);
        book.Accept(2, b, 10, 10);
        Require(book.Match(10, true, (_, _) => ComboLink.Free) == null, "A predicted path counted as a hit.");
        var end = Cast(ComboAction.DartEnd, 3, 10.2f);
        book.Accept(1, end, 10.2f, 10.2f);
        book.Accept(2, end with { Position = new(-3, 2) }, 10.2f, 10.2f);
        Require(book.Match(10.2f, false, (_, _) => ComboLink.Free) == null,
            "Opposing darts still triggered a combo with both Crosscut and webs disabled.");
        Require(book.Match(10.2f, true, (_, _) => ComboLink.Free) is { Form: ComboForm.Web } &&
            book.Match(10.2f, true, (_, _) => ComboLink.Free) == null,
            "Opposing darts should fall back to a single web.");
        book.Clear(9);
        book.Accept(1, a with { Position = new(-1, -1) }, 10, 10);
        book.Accept(2, b with { Position = new(1, -1) }, 10, 10);
        book.Accept(1, end with { Position = new(1, 1) }, 10.2f, 10.2f);
        book.Accept(2, end with { Position = new(-1, 1) }, 10.2f, 10.2f);
        Require(book.Match(10.2f, true, (_, _) => ComboLink.Free) is { Form: ComboForm.Web },
            "Intersecting darts bypassed the web fallback.");
        Require(SilkCombo.Intersection(new(-4, 2), new(3, 2), new(4, 2), new(-3, 2), out var l, out var r)
            && l.X == -3 && r.X == 3, "The horizontal overlap was lost.");
        Require(SilkCombo.Intersection(new(-1, -1), new(1, 1), new(1, -1), new(-1, 1), out l, out r) &&
            l == Vector2.Zero && r == l && !SilkCombo.Intersection(new(0, 1), new(1, 1), new(0, 3), new(1, 3),
                out _, out _), "Crossing or parallel tracks misidentified.");
        book.Clear(9);
        book.Accept(1, end, 10.2f, 10.25f);
        book.Accept(1, a, 10, 10.3f);
        book.Accept(2, Cast(ComboAction.Storm, 0), 10, 10.3f);
        Require(book.Match(10.3f, true, (_, _) => ComboLink.Free) is { Form: ComboForm.Pierce, Entry.X: -2.5f },
            "An out-of-order dart end was lost.");
        book.Clear(9);
        book.Accept(1, a, 10, 10);
        book.Accept(1, end, 10.2f, 10.2f);
        book.Accept(2, Cast(ComboAction.Storm, -4, 10.18f), 10.18f, 10.3f);
        Require(book.Match(10.3f, true, (_, _) => ComboLink.Free) is { Form: ComboForm.Web },
            "A storm appeared behind the dart and retroactively upgraded it.");
        book.Clear(9);
        for (var i = 0; i < 3; ++i) {
            var at = new[] { 10f, 11f, 14f }[i];
            book.Accept(1, Cast(ComboAction.Dash, -2, at, (ulong) i + 1), at, at);
            book.Accept(2, Cast(ComboAction.Dash, 2, at, (ulong) i + 1), at, at);
            Require(book.Match(at, true, (_, _) => ComboLink.Free) == null &&
                (book.Match(at, true, (_, _) => ComboLink.Linked)?.Form == ComboForm.Sever) == (i != 1),
                "Sever required a link and a four-second cooldown.");
            book.Forget(ComboWire.Self, at);
        }
        book.Clear(9);
        book.Accept(1, a, 10, 10);
        book.Accept(1, end, 10.2f, 10.2f);
        book.Accept(2, Cast(ComboAction.Storm, 0), 10, 10.3f);
        book.Forget(ComboWire.Self, 10.3f);
        Require(book.Match(10.3f, true, (_, _) => ComboLink.Free) is { Form: ComboForm.Pierce },
            "Two guests lost their pending combo when the scene host stopped playing.");
    }

    private static void PierceFeedback() {
        foreach (var age in new[] { 0f, .01f, .05f, .085f, .1f, .179f, .18f, .2f }) {
            var flash = new PierceFlash();
            var first = flash.Age(age);
            var expected = age < .18f ? MathF.Min(age, .025f) : age;
            Require(MathF.Abs(first - expected) < .00001f && flash.Age(age) == first,
                "Pierce lost or replayed the first confirmed slash.");
            Require(MathF.Abs(flash.Age(age + .03f) - first - .03f) < .00001f &&
                flash.Age(age + .09f) >= PierceFlash.Duration,
                "A repeated Pierce confirmation prolonged the slash.");
        }
        var late = new PierceFlash();
        Require(late.Age(.1f) < PierceFlash.Duration && late.Age(.159f) < PierceFlash.Duration &&
            late.Age(.161f) >= PierceFlash.Duration && new PierceFlash().Age(.18f) >= PierceFlash.Duration,
            "A late Pierce slash must have 60 ms left unless the confirmation window has closed.");
    }

    private static void CarriedStorm() {
        Require(PierceSpin.Boost(44f) == 80f && PierceSpin.Boost(-44f) == -80f &&
            PierceSpin.Boost(0f) == 0f && PierceSpin.PathRadius == 1.65f,
            "A crossing lost its directional boost or widened path.");
        var spin = new PierceSpin();
        Require(spin.TakePass(0f) == 8 && spin.TakePass(.04f) == 0 &&
            spin.TakePass(.1f) == 3 && spin.TakePass(.1f) == 0 &&
            spin.TakePass(.2f) == 3 && spin.TakePass(.29f) == 0 && spin.TakePass(.4f) == 0,
            "The crossing did not strike exactly three times across Live and Burst.");
        var late = new PierceSpin();
        Require(late.TakePass(0f) == 8 && late.TakePass(.23f) == 3 && late.TakePass(.24f) == 0 &&
            new PierceSpin().TakePass(.31f) == 0, "A skipped pass was replayed.");
        int Hit(int target, float time) {
            var amount = spin.Damage(target, time);
            if (amount > 0) spin.Confirm(target, time);
            return amount;
        }
        Require(Hit(1, -.01f) == 0 && Hit(1, 0) == 2 && Hit(1, 0) == 0 && Hit(1, .1f) == 0,
            "The first carried strike repeated on another collider or before cooldown.");
        Require(Hit(2, .11f) == 2 && Hit(1, .15f) == 2 && Hit(1, .31f) == 3 && Hit(1, .49f) == 0,
            "The spin did not cap each target independently at 2 + 2 + 3.");
        Require(Hit(2, .49f) == 2 && Hit(2, .54f) == 0 && Hit(3, .54f) == 0,
            "A late contact caught up for missed hits or dealt damage after the window.");
        Require(new PierceSpin().Damage(1, 0f) == 2 && MathF.Abs(PierceSpin.Angle(.54f) - 4f * MathF.PI) < .001f,
            "The next crossing inherited hit state or the silk failed to complete two rotations.");
    }

    private static void Stormpiercer() {
        var book = new SilkCombo();
        void Signal(ushort id, ComboAction action, float x, float time, float y = 2f) {
            var signal = Cast(action, x, time) with { Position = new(x, y) };
            Require(book.Accept(id, signal, time, time), $"Lost {action} at {time}.");
        }
        ComboPair? Match() => book.Match(11, true, (_, _) => ComboLink.Free);
        foreach (var sign in new[] { 1, -1 }) {
            book.Clear(9);
            Signal(1, ComboAction.Storm, 0, 10);
            Signal(1, ComboAction.Extend, 0, 10.4f);
            Signal(2, ComboAction.Dart, -4 * sign, 10.65f);
            Require(Match() == null, "The host committed a predicted trajectory.");
            Signal(2, ComboAction.DartEnd, 4 * sign, 10.82f);
            Require(Match() is { Form: ComboForm.Pierce } hit && hit.Entry.X == -2.5f * sign,
                "A live storm rejected a delayed crossing or reversed its entry point.");
            Require(!book.Accept(2, Cast(ComboAction.DartEnd, 4 * sign, 10.82f), 10.82f, 11) && Match() == null,
                "Replaying a dash created a second combo.");
        }
        foreach (var y in new[] { 4.5f, 4.51f }) {
            book.Clear(9);
            Signal(1, ComboAction.Storm, 0, 10);
            Signal(2, ComboAction.Dart, -4, 10.65f, y);
            Signal(2, ComboAction.DartEnd, 4, 10.82f, y);
            Require(Match() == null, "A late miss was rewarded with a spiral or a web.");
        }
        Require(!SilkCombo.ThroughStorm(new(-4, 2.5f), new(4, 2.5f), default, out _) &&
            !SilkCombo.ThroughStorm(new(-4, 0), new(-2.5f, 0), default, out _) &&
            !SilkCombo.ThroughStorm(new(2.5f, 0), new(4, 0), default, out _) &&
            SilkCombo.ThroughStorm(new(0, 0), new(-4, 0), default, out var inside) && inside == Vector2.Zero &&
            SilkCombo.ThroughStorm(new(-4, 2.49f), new(4, 2.49f), default, out _),
            "Contact without entering the circle triggered a spiral, or a real crossing was lost.");
        book.Clear(9);
        Signal(1, ComboAction.Storm, 0, 10);
        Signal(2, ComboAction.Dart, -4, 10.6f);
        Signal(1, ComboAction.StormEnd, 0, 10.61f);
        Signal(2, ComboAction.DartEnd, 4, 10.8f);
        Require(Match() is { Form: ComboForm.Pierce },
            "The dart entered just after a natural storm end but missed the echo.");
        book.Clear(9);
        Signal(1, ComboAction.Storm, 0, 10);
        Signal(2, ComboAction.Dart, -4, 10.6f);
        Signal(1, ComboAction.StormEnd, 0, 10.7f);
        Signal(2, ComboAction.DartEnd, 4, 10.8f);
        Require(Match() is { Form: ComboForm.Pierce }, "A storm ending after entry erased the crossing.");
        book.Clear(9);
        Signal(1, ComboAction.Storm, 0, 10.5f);
        Signal(2, ComboAction.Dart, -4, 10.6f);
        Signal(2, ComboAction.DartEnd, 4, 10.8f);
        Signal(3, ComboAction.Silk, -3, 10.8f);
        Require(Match() is { Form: ComboForm.Pierce } && Match() == null,
            "A closer fallback web stole a confirmed crossing.");
        book.Clear(9);
        Signal(1, ComboAction.Storm, 0, 10);
        Require(book.Accept(2, Cast(ComboAction.Dart, -4, 10.6f) with { Right = true }, 10.6f, 10.6f) &&
            book.Accept(3, Cast(ComboAction.Dart, 4, 10.61f) with { Right = false }, 10.61f, 10.61f),
            "An approaching teammate's dash was lost.");
        Signal(2, ComboAction.DartEnd, 3, 10.77f);
        Require(book.Match(10.77f, true, (_, _) => ComboLink.Free) is { Form: ComboForm.Pierce } &&
            !book.CanEnterStorm(1), "Stormpiercer waited for a disabled Crosscut.");
        Signal(3, ComboAction.DartEnd, -3, 10.78f);
        Require(book.Match(10.78f, true, (_, _) => ComboLink.Free) == null,
            "The second dart reused a completed Stormpiercer.");
        book.Clear(9);
        Signal(1, ComboAction.Storm, 0, 10);
        Signal(2, ComboAction.Dart, -4, 10.6f);
        book.Accept(3, Cast(ComboAction.Dart, 4, 10.61f) with { Right = false }, 10.61f, 10.61f);
        Signal(2, ComboAction.DartEnd, 3, 10.77f);
        Require(book.Match(10.83f, true, (_, _) => ComboLink.Free) is { Form: ComboForm.Pierce } &&
            !book.CanEnterStorm(1), "A missing dash end held a valid crossing open indefinitely.");

        var guest = new SilkCombo();
        var show = default(ComboShow) with { Form = ComboForm.Pierce, First = 1, Second = 2 };
        guest.ObserveStormUse(show, id => id == 1);
        Require(!guest.CanEnterStorm(1, false) && guest.CanEnterStorm(2, false),
            "A guest reused the same storm or blocked the dash player.");
        guest.ReleaseStorms(_ => false);
        Require(guest.CanEnterStorm(1, false), "A guest could not enter the next storm.");
    }

    private static void EchoDelivery() {
        const ulong serial = 0xfedcba9876543210;
        foreach (var (caster, expected) in new (ushort, ushort)[] { (ComboWire.Self, 3), (4, ComboWire.Self), (5, 5) }) {
            var echo = new StormEchoNotice(caster, serial, new(9f, 2f));
            var message = echo.Packet(42, "Hall", 7, 81, 1, 12.75f);
            message.PlayerId = 3;
            message.TargetId = 4;
            var packet = new Packet();
            message.Copy().WriteData(packet);
            var data = new CoopSaveUpdate(new Packet(packet.ToArray()));
            Require(StormEchoNotice.Read(data, 42, "Hall", 7, out var value) &&
                value == (echo with { Owner = expected }) && data.PlayTime == 12.75f &&
                !ComboShow.Read(data, 42, "Hall", 7, out _) && !ComboInput.Read(data, 42, "Hall", 7, out _),
                "An echo changed its caster, position or role during relay.");
            Require(!StormEchoNotice.Read(data, 42, "Hall", 8, out _) &&
                !StormEchoNotice.Read(data, 42, "Other", 7, out _), "An echo survived a different visit.");
            data.Part = ComboWire.Input;
            Require(!StormEchoNotice.Read(data, 42, "Hall", 7, out _), "A client supplied an authoritative echo.");
            data.Part = ComboWire.Result;
            data.Values[1] = float.NaN;
            Require(!StormEchoNotice.Read(data, 42, "Hall", 7, out _), "A non-finite eye was accepted.");
        }

        var use = new StormEchoUse();
        use.Preview(5f);
        Require(!use.Spent && use.FoldedAt(5.10f) == 5f && use.FoldedAt(5.17f) == null,
            "A predicted trail consumed the host's echo.");
        use.CancelPreview();
        Require(use.FoldedAt(5.1f) == null && !use.Spent, "An interrupted charge could not retry.");
        use.Preview(5.2f);
        use.Consume(5.26f);
        use.CancelPreview();
        use.Consume(5.4f);
        Require(use.Spent && use.FoldedAt(5.5f) == 5.2f, "Confirmation restarted the fold or released a spent eye.");

        var clock = new StormEchoClock();
        var close = default(ComboShow) with { Form = ComboForm.Storm, Token = Guid.NewGuid() };
        var corridor = close with { Form = ComboForm.Corridor, Token = Guid.NewGuid(), FromEcho = true };
        var shared = new StormEchoClock();
        Require(shared.Grant(close, 1f) && !shared.Grant(corridor, 4.99f) && shared.Grant(corridor, 5f) &&
            !shared.Grant(close with { Form = ComboForm.Lance, Token = Guid.NewGuid() }, 5.1f) &&
            StormEchoClock.Remaining(corridor, .08f) is > .039f and < .041f,
            "Twin storm forms did not share the other echo skills' slow-motion cooldown.");
        var pierce = default(ComboShow) with { Form = ComboForm.Pierce, Token = Guid.NewGuid() };
        var lance = pierce with { Form = ComboForm.Lance, Token = Guid.NewGuid() };
        Require(!clock.Grant(pierce with { Form = ComboForm.Web }, 2f) && clock.Grant(pierce, 2f) &&
            !clock.Grant(lance, 5.99f) && !clock.Grant(pierce, 6f) && clock.Grant(lance, 6f) &&
            !clock.Grant(lance, 10f), "The two finishers must share a cooldown without replaying the same cast.");
        Require(StormEchoClock.Remaining(lance, .08f) is > .039f and < .041f &&
            StormEchoClock.Remaining(lance, .12f) == 0f &&
            StormEchoClock.Remaining(pierce with { Phase = ComboPhase.Burst }, 0f) == 0f,
            "A late packet or a damage update restarted slow motion.");
    }

    private static void StormEcho() {
        EchoDelivery();
        var book = new SilkCombo();
        void Send(ushort peer, ComboInput signal) {
            var now = signal.Time + (signal.Spear == null ? 0f : .08f);
            Require(book.Accept(peer, signal, signal.Time, now), $"Lost {signal.Action} at {signal.Time}.");
        }
        void Close(ComboAction end = ComboAction.StormEnd) {
            book.Clear(0f);
            Send(1, Cast(ComboAction.Storm, 16, 9));
            Send(1, Cast(end, 0, 10));
        }
        ComboPair? Match(float now) => book.Match(now, false, (_, _) => ComboLink.Free);
        Close();
        Require(!book.CanEnterStorm(1) && book.EchoStorm(1, 10.79f)?.Eye == new Vector2(0, 2) &&
            book.EchoStorm(1, 10.8f) == null && book.EchoStorm(1, 10.81f, 10.8f) == null &&
            book.EchoStorm(1, 11.23f, 10.79f) != null && book.EchoStorm(1, 11.25f, 10.79f) == null,
            "A storm echo moved, prolonged the live storm or gave an expired cast a new window.");
        Send(2, Cast(ComboAction.Dart, -4, 10.6f));
        Send(2, Cast(ComboAction.DartEnd, 4, 10.82f));
        Require(Match(10.82f) is { Form: ComboForm.Pierce, Entry.X: -2.5f } && Match(10.82f) == null,
            "A dash entering the frozen storm eye during the echo did not match exactly once.");
        Close();
        var dart = Cast(ComboAction.Dart, -4, 11.08f) with { EchoStart = 10.79f };
        var remote = dart with { Time = 100, EchoStart = 99.71f };
        Require(ComboInput.Read(remote.Packet(42, "Hall", 3), 42, "Hall", 3, out var decoded) &&
            book.Accept(2, decoded, dart.Time, 11.35f) &&
            book.Accept(2, Cast(ComboAction.DartEnd, 4, 100.32f), 11.4f, 11.8f) &&
            Match(11.8f) is { Form: ComboForm.Pierce, Entry.X: -2.5f, Eye.X: 0 } &&
            book.EchoStorm(1, 11.15f, 10.79f) == null && Match(11.8f) == null,
            "A valid crossing was lost at recovery or left a second use of the echo.");
        Close();
        Send(2, dart with { Time = 11.21f });
        Send(2, Cast(ComboAction.DartEnd, 4, 11.45f));
        Require(Match(11.45f) == null, "A dash entered after the grace period counted from windup.");

        Close();
        Send(2, Cast(ComboAction.Dart, 12, 9.8f));
        Send(2, Cast(ComboAction.DartEnd, 20, 10.2f));
        Require(Match(10.2f) is { Form: ComboForm.Pierce, Entry.X: 13.5f, Eye.X: 16 },
            "Moving the eye at recovery erased an earlier dash entry.");
        Close();
        Send(2, Cast(ComboAction.Dart, -4, 9.8f));
        Send(2, Cast(ComboAction.DartEnd, 12, 10.2f));
        Require(Match(10.2f) == null, "The frozen eye was applied before the storm ended.");
        Close();
        Send(2, dart with { Position = new(-4, 4.5f) });
        Send(2, Cast(ComboAction.DartEnd, 4, 11.4f) with { Position = new(4, 4.5f) });
        Require(Match(11.4f) == null, "A tangent path triggered the echo.");

        var spear = Cast(ComboAction.Silk, -10, 11.15f) with {
            Right = true,
            EchoStart = 10.79f,
            Spear = [SpearFlight.Sample(80, 10000), 0]
        };
        Close();
        var first = spear with { Spear = [SpearFlight.Sample(40, 5000)] };
        var flight = spear with { Spear = [SpearFlight.Sample(40, 5000), SpearFlight.Sample(80, 10000), 0] };
        Require(ComboInput.Read(first.Packet(42, "Hall", 3), 42, "Hall", 3, out var sample) &&
            sample.EchoStart == first.EchoStart, "A spear sample lost the windup on the wire.");
        Send(2, sample);
        Require(Match(11.23f) == null && !book.Accept(2, flight with { EchoStart = 10.78f }, 11.15f, 11.23f) &&
            !book.Accept(2, flight with { EchoStart = null }, 11.15f, 11.23f),
            "A spear changed its windup or entered before its tip reached the eye.");
        Send(2, flight);
        Require(book.Match(11.23f, false, (_, _) => ComboLink.Free,
                lanceOpen: (s, w, entry) => SpearFlight.EntryEye(s, w, entry).X == 0) is { Form: ComboForm.Lance, Entry.X: -2.5f, Eye.X: 0 } && Match(11.23f) == null,
            "A spear failed to use the frozen eye once during the windup grace period.");
        Close();
        Send(2, spear with { Time = 11.2f });
        Require(Match(11.28f) == null, "Spear flight was measured from windup instead of the actual throw.");
        Close();
        Send(2, spear with { Time = 10.81f, EchoStart = null });
        Require(Match(10.89f) == null, "Starting after the echo expired still granted grace.");
        Close();
        Send(2, spear with { Time = 9.93f, EchoStart = null, Position = new(6, 2) });
        Require(book.Match(10.1f, false, (_, _) => ComboLink.Free,
                lanceOpen: (s, w, entry) => SpearFlight.EntryEye(s, w, entry).X == 16) is { Form: ComboForm.Lance, Entry.X: 13.5f, Eye.X: 16 },
            "A late spear report tested the wall or launched from the wrong eye.");
        Close();
        Send(2, spear with { Time = 9.93f, EchoStart = null });
        Require(Match(10.1f) == null, "A spear crossed the frozen eye before it existed.");
        Close(ComboAction.Cancel);
        Send(2, spear with { Time = 10.1f, EchoStart = null });
        Require(book.EchoStorm(1, 10.18f) == null && Match(10.18f) == null,
            "Cancelling a storm left an echo.");
    }

    private static void BindOverlap() {
        var book = new SilkCombo();
        bool Send(ushort id, ComboAction action, float time, float x = 0, float? arrived = null) =>
            book.Accept(id, Cast(action, x, time), time, arrived ?? time);
        ComboPair? Match(float time) => book.Match(time, true, (_, _) => ComboLink.Free);
        Send(1, ComboAction.Bind, 10);
        Send(2, ComboAction.Bind, 10.8f, 6);
        Require(Match(10.8f) is { Form: ComboForm.Cocoon, A.At: 10f, B.At: 10.8f },
            "A live bind lost its partner after half a second.");
        book.Clear(9);
        Send(1, ComboAction.Bind, 10);
        Send(1, ComboAction.Heal, 10.3f);
        Send(2, ComboAction.Bind, 10.3f);
        Require(Match(10.3f) is { Form: ComboForm.Cocoon }, "A simultaneous heal and start failed to pair.");
        book.Clear(9);
        Send(1, ComboAction.Bind, 10);
        Send(1, ComboAction.HealFull, 11);
        Send(2, ComboAction.Bind, 12.5f, 6, 13);
        var joined = Match(13);
        Require(joined is { Form: ComboForm.Cocoon, BlueMask: 2 },
            "A timely bind delivered late lost the last instant of residual silk or its overflow.");
        var shell = new ComboShow(Guid.NewGuid(), ComboForm.Cocoon, ComboPhase.Live, 0, 1, 2, 1, 1,
            default, default, default, default, 1.45f, 3f);
        var hit = Cast(ComboAction.Block, 0, 12) with { CocoonToken = shell.Token };
        Require(joined!.Value.TryBlock(shell, 1, hit) == null &&
            joined.Value.TryBlock(shell, 1, hit with { Time = 12.9f }) == null &&
            joined.Value.TryBlock(shell, 1, hit with { Time = 13.1f }) is { Mask: 1 },
            "A follow-up shield ignored the time the cocoon formed.");
        Send(3, ComboAction.Bind, 12.5f, 1, 13);
        Require(Match(13) == null, "The same residual silk was paired twice.");
        Require(Send(2, ComboAction.Heal, 13.7f) && joined is { Healed: true, Cancelled: false, BlueMask: 2 },
            "The second heal had to finish before the residual silk expired.");
        book.Clear(9);
        Send(1, ComboAction.Bind, 10);
        Send(1, ComboAction.Heal, 11);
        Send(2, ComboAction.Bind, 12.501f);
        Require(Match(12.501f) == null, "Network tolerance extended residual silk.");
        book.Clear(9);
        Send(1, ComboAction.Bind, 10, 15);
        Send(1, ComboAction.Heal, 11, 15);
        Send(2, ComboAction.Bind, 12);
        Require(book.Match(12, true, (_, _) => ComboLink.Free, bindDistanceSquared: (_, _) => 36f)
            is { Form: ComboForm.Cocoon }, "A moving binder was judged at the original position.");
        book.Clear(9);
        Send(1, ComboAction.Bind, 10);
        Send(1, ComboAction.Heal, 11);
        Send(2, ComboAction.Bind, 12);
        Require(book.Match(12, true, (_, _) => ComboLink.Free, bindDistanceSquared: (_, _) => 37f) == null &&
            Match(12.6f) == null, "Approaching later revived a missed follow-up.");
        book.Clear(9);
        Send(1, ComboAction.Bind, 10);
        Send(1, ComboAction.Heal, 11);
        book.Accept(1, Cast(ComboAction.Bind, 0, 11.2f, 2), 11.2f, 11.2f);
        Send(2, ComboAction.Bind, 12);
        Require(Match(12) is { A.Start.Serial: 2 }, "A previous heal stole a new bind.");
        book.Clear(9);
        Send(1, ComboAction.Bind, 10);
        Send(1, ComboAction.HealFull, 10.9f);
        Send(2, ComboAction.Bind, 10.7f, 2, 11);
        Require(Match(11) is { Form: ComboForm.Cocoon, A.Healed: true },
            "A late start packet lost a real overlap.");
        book.Clear(9);
        Send(1, ComboAction.Bind, 10);
        Send(2, ComboAction.Bind, 10.7f);
        var late = Match(10.7f);
        Send(1, ComboAction.Heal, 10.6f, arrived: 10.8f);
        Require(late is { Cancelled: false }, "A late heal cancelled a valid follow-up.");
        book.Clear(9);
        Send(1, ComboAction.Bind, 10);
        Send(2, ComboAction.Bind, 10.7f, 6.01f);
        Require(Match(10.7f) == null, "A distant bind created a cocoon.");
        book.Clear(9);
        Send(1, ComboAction.Bind, 10);
        Send(1, ComboAction.Cancel, 10.6f);
        Send(2, ComboAction.Bind, 10.7f);
        Require(Match(10.7f) == null, "A cancelled bind granted protection.");
        book.Clear(9);
        Send(1, ComboAction.Bind, 10);
        Send(2, ComboAction.Bind, 12);
        Require(book.Match(12, true, (_, _) => ComboLink.Free, stillBinding: _ => true)
            is { Form: ComboForm.Cocoon }, "A slow bind expired while still active.");
        book.Clear(9);
        Send(1, ComboAction.Bind, 10);
        Send(2, ComboAction.Bind, 12);
        Require(book.Match(12, true, (_, _) => ComboLink.Free, stillBinding: _ => false) == null,
            "A missing end signal left a stale bind.");
    }

    private static void Finish() {
        var book = new SilkCombo();
        ComboPair Match(ComboAction action) {
            book.Clear(9);
            book.Accept(1, Cast(action, 1), 10, 10);
            book.Accept(2, Cast(action, 2), 10, 10);
            Require(book.Match(10, true, (_, _) => ComboLink.Blocked) == null, "A wall was ignored.");
            return book.Match(10, true, (_, _) => ComboLink.Free)!.Value;
        }
        var pair = Match(ComboAction.Bind);
        Require(pair.Form == ComboForm.Cocoon && !pair.Healed, "Unauthorised cocoon bonus.");
        var live = new ComboShow(Guid.NewGuid(), ComboForm.Cocoon, ComboPhase.Live, 0, 1, 2, 1, 1,
            pair.A.Start.Position, pair.B.Start.Position, default, default, 1.45f, 3f);
        var request = Cast(ComboAction.Block, 1, 10.5f) with { CocoonToken = live.Token };
        var packet = request.Packet(42, "Hall", 3);
        Require(ComboInput.Read(packet, 42, "Hall", 3, out var read) && read == request, "Lost shield token.");
        packet.PartnerKey = "";
        Require(!ComboInput.Read(packet, 42, "Hall", 3, out _) &&
            !book.Accept(1, request, 10.5f, 10.5f) &&
            pair.TryBlock(live, 1, request with { CocoonToken = Guid.NewGuid() }) == null &&
            pair.TryBlock(live, 1, request with { Serial = 7 }) == null &&
            pair.TryBlock(live, 3, request) == null, "A stale or foreign block spent the shield.");
        foreach (var first in new ushort[] { 1, 2 }) {
            var other = (ushort) (3 - first);
            Require(pair.TryBlock(live, first, request) is { } spent && spent.Mask == first &&
                pair.TryBlock(spent, first, request) == null && pair.TryBlock(spent, other, request) == null,
                "A single cocoon blocked twice.");
        }
        book.Accept(1, Cast(ComboAction.HealFull, 1, 11), 11, 11);
        Require(pair.TryBlock(live, 1, request with { Time = 11.01f }) is { Mask: 1 },
            "The cocoon lost its shield while the other binder was finishing.");
        Require(!pair.Healed && book.Accept(2, Cast(ComboAction.Heal, 2, 11), 11, 11) && pair.Healed &&
            pair.BlueMask == 2 && pair.TryBlock(live, 1, request with { Time = 11.01f }) == null,
            "Joint success lost the overflow or kept an active shield.");
        pair = Match(ComboAction.Bind);
        book.Accept(1, Cast(ComboAction.Cancel, 1, 10.2f), 10.2f, 10.2f);
        Require(pair.Cancelled && !book.Accept(1, Cast(ComboAction.Heal, 1, 11), 11, 11), "Cancelled bind revived.");
        pair = Match(ComboAction.Storm);
        book.Accept(1, Cast(ComboAction.Extend, 1, 10.3f), 10.3f, 10.3f);
        Require(!pair.Grow, "One extension grew a double storm.");
        book.Accept(2, Cast(ComboAction.Extend, 2, 10.4f), 10.4f, 10.4f);
        Require(pair.Grow, "Paired extensions were lost.");
        book.Accept(1, Cast(ComboAction.StormEnd, 1, 11), 11, 11);
        Require(pair.EndedStorm == 1 && !pair.FinalWave &&
            book.Accept(2, Cast(ComboAction.StormEnd, 2, 11.2f), 11.2f, 11.2f) &&
            pair.FinalWave, "A paired finish did not emit exactly one wave.");

        foreach (var first in new ushort[] { 1, 2 }) {
            var other = (ushort) (3 - first);
            foreach (var lag in new[] { .05f, .10f, .20f }) {
                pair = Match(ComboAction.Storm);
                book.Accept(first, Cast(ComboAction.StormEnd, first, 11), 11, 11);
                const float at = 11 + 17 / 60f;
                var end = Cast(ComboAction.StormEnd, other, at);
                for (var frame = 1; 11 + frame / 60f < at + lag; ++frame)
                    Require(!pair.StormWaitExpired(11 + frame / 60f),
                        $"The host discarded a synchronized finish before delivery at {lag}s one-way latency.");
                Require(book.Accept(other, end, at, at + lag) && pair.FinalWave &&
                    !book.Accept(other, end, at, at + lag + .03f), "Delayed finish lost or repeated.");
            }
            pair = Match(ComboAction.Storm);
            book.Accept(first, Cast(ComboAction.StormEnd, first, 11), 11, 11);
            Require(!pair.StormWaitExpired(11.54f) && pair.StormWaitExpired(11.56f),
                "A missing partner did not time out after the delivery allowance.");
            book.Forget(other, 11.56f);
            Require(!book.Accept(other, Cast(ComboAction.StormEnd, other, 11.28f), 11.28f, 11.57f) &&
                !pair.FinalWave, "A departed partner revived a storm.");
            pair = Match(ComboAction.Storm);
            book.Accept(first, Cast(ComboAction.StormEnd, first, 11), 11, 11);
            book.Accept(other, Cast(ComboAction.StormEnd, other, 11.31f), 11.31f, 11.51f);
            Require(!pair.FinalWave, "Network grace extended the players' timing window.");
            pair = Match(ComboAction.Storm);
            book.Accept(first, Cast(ComboAction.StormEnd, first, 11), 11, 11);
            book.Accept(other, Cast(ComboAction.Cancel, other, 11.28f), 11.28f, 11.48f);
            Require(pair.Cancelled && !pair.FinalWave, "Interrupted storm emitted a delayed finisher.");
        }
    }

    private static void LanceDrill() {
        static bool Transfer(ComboShow source, out ComboShow result) {
            var bytes = new Packet();
            source.Packet(42, "Hall", 3, 21, 16, 10).Copy().WriteData(bytes);
            return ComboShow.Read(new(new Packet(bytes.ToArray())), 42, "Hall", 3, out result);
        }
        var state = new LanceState(19.74f, true, false);
        var cast = new ComboShow(Guid.NewGuid(), ComboForm.Lance, ComboPhase.Live, 0,
            1, 2, 15, 18, new(0, 2), new(10, 2), new(7.5f, 2), new(30, 2),
            SpiralLance.Radius, SpiralLance.Lifetime) { Lance = state };
        Require(Transfer(cast, out var launch) && launch == cast &&
            launch.Localize(1, 3).First == ComboWire.Self, "The lance lost its initial trajectory.");
        var pass = cast with { Lance = state with { Age = .17f, Pass = new(17, 2) } };
        Require(Transfer(pass, out var pierced) && pierced == pass && !pierced.Lance.Drilling,
            "An ordinary pierce stopped the lance.");
        var first = state.Strike(.20f, 11.5f);
        var second = first.Strike(.25f, 12f);
        var third = second.Strike(.30f, 12f);
        var fourth = third.Strike(.35f, 12f);
        Require(state.PlaybackStartAge(0f) == 0f && state.PlaybackStartAge(.005f) == -.005f &&
            first.PlaybackStartAge(.1f) == first.Age + .1f, "Lance playback shifted the host or a drill in progress.");
        foreach (var lag in new[] { .05f, .1f, .2f, .3f }) {
            var initial = state.PlaybackStartAge(lag);
            var contact = state.Strike(.2075f, 11.9224f);
            var before = SpiralLance.Sample(initial + .20583f, 19.82f, state);
            Require(before.Tip <= contact.Pin, $"A {lag}s late launch crossed its drill target before confirmation.");
            foreach (var stage in new[] { first, second, third, fourth }) {
                var displayed = MathF.Max(stage.Age, initial + stage.Pulse + .015f);
                Require(displayed - stage.Pulse < .048f, "A drill blade expired before the first confirmed frame.");
            }
            Require((state with { Locked = false }).PlaybackStartAge(lag) == lag &&
                fourth.PlaybackStartAge(lag) == fourth.Age + lag,
                "An empty throw or an in-flight snapshot replayed the entire launch.");
        }
        Require(first.Steps == 1 && !first.Due(.249f) && first.Due(.25f) && first.Strike(.21f, 11) == first &&
            fourth.Steps == 4 && !fourth.Drilling && fourth.Strike(.5f, 11) == fourth &&
            !third.Follows(fourth) && fourth.Follows(first) && !first.Follows(second),
            "A duplicate, skipped or reordered drill stage replayed a hit.");
        var pinned = SpiralLance.Sample(.32f, 20f, third);
        var through = SpiralLance.Sample(.36f, 20f, fourth);
        Require(pinned.Tip == first.Pin && MathF.Abs(pinned.Pause - .12f) < .0001f &&
            MathF.Abs(through.Pause - .15f) < .0001f && MathF.Abs(through.Tip - 13f) < .001f &&
            SpiralLance.Sample(.6f, 20f, fourth).Tip == 20f, "The lance drifted or lost its remaining reach.");
        var early = second.Release(.25f);
        Require(!early.Due(.30f) && early.Strike(.35f, 11) == early && !fourth.Follows(early) &&
            SpiralLance.Sample(.26f, 20f, early).Tip > early.Pin && early.Steps == 2,
            "An escaped or defeated target held the tip or took a finishing blow.");
        var amounts = Enumerable.Range(0, 4).Select(step => SpiralLance.Damage(33, step));
        Require(amounts.SequenceEqual(new[] { 8, 5, 5, 15 }) && SpiralLance.Damage(33, 4) == 0 &&
            Enumerable.Range(5, 100).All(power =>
                Enumerable.Range(0, 4).Sum(step => SpiralLance.Damage(power, step)) == power),
            "The four lance stages changed the total damage.");
        foreach (var sample in new[] { first, second, early, third, fourth }) {
            var update = cast with { Lance = sample };
            Require(Transfer(update, out var copy) && copy == update, "A drill update lost its timing or location.");
        }
        Require(!Transfer(cast with { D = new(30.5f, 2) }, out _) &&
            !Transfer(cast with { D = new(11, 8) }, out _) &&
            !Transfer(cast with { Lance = first with { Pin = float.NaN } }, out _) &&
            !Transfer(cast with { Lance = second with { Pin = 20.5f } }, out _) &&
            !Transfer(cast with { Lance = fourth with { Released = 0f } }, out _) &&
            !Transfer(cast with { Lance = third with { Pulse = .21f } }, out _) &&
            !Transfer(cast with { Lance = fourth with { Steps = 5 } }, out _),
            "An invalid trajectory or fabricated drill stage reached the renderer.");
    }

    private static void GuardPairing() {
        var book = new SilkCombo();
        var wind = Cast(ComboAction.Storm, 1, 8);
        var stance = Cast(ComboAction.Silk, 7) with { Stitch = true };
        var packet = new Packet();
        stance.Packet(42, "Hall", 3).Copy().WriteData(packet);
        var message = new CoopSaveUpdate(new Packet(packet.ToArray()));
        Require(ComboInput.Read(message, 42, "Hall", 3, out var read) && read == stance,
            "Stance input lost its identity.");
        message.PartCount = (ushort) ComboAction.Dart;
        Require(!ComboInput.Read(message, 42, "Hall", 3, out _), "Another skill entered the parry window.");
        bool Send(ushort id, ComboInput input, SeenSilk? link = null) =>
            book.Accept(id, input, input.Time, input.Time, link);
        ComboPair? Match(float now = 10f, ComboLink link = ComboLink.Free) =>
            book.Match(now, true, (_, _) => link);
        Require(Send(1, wind) && Send(2, stance) && Match() is { Form: ComboForm.StormGuard } &&
            !book.CanEnterStorm(1) && Match() == null, "A late stitch could not protect a sustained storm exactly once.");
        book.Clear(0);
        var together = wind with { Time = 10f };
        var distant = stance with { Position = new(7.01f, 2) };
        Require(Send(2, distant) && Send(1, together) && Match() is { Form: ComboForm.Web },
            "A distant, unlinked stance failed to fall back to the web.");
        book.Clear(0);
        var link = new SeenSilk(1, 58);
        Require(Send(2, distant with { LinkPair = 58 }, link) && book.TakeLinkedWeb(_ => link) != null &&
            Send(1, together) && Match(link: ComboLink.Linked) is { Form: ComboForm.StormGuard },
            "A linked web consumed a valid guard stance.");
        book.Clear(0);
        Require(Send(1, wind) && Send(2, stance) && Match(10.81f) == null, "An expired stance was paired.");
        book.Clear(0);
        Require(Send(1, wind) && Send(2, stance) && Match(link: ComboLink.Blocked) == null &&
            book.Match(10, true, (_, _) => ComboLink.Free, guardOpen: (_, _) => false) == null,
            "A blocked path or unavailable guard opened a counter.");
        book.Clear(0);
        Require(Send(1, wind) && Send(2, stance) && Send(1, wind with { Action = ComboAction.StormEnd, Time = 10f }) &&
            Match() == null, "A storm that ended already offered protection.");
        book.Clear(0);
        Require(Send(2, stance) && Send(1, wind with { Time = 10.1f }) && Match(10.11f) is { Form: ComboForm.Web },
            "A later storm retroactively granted a counter.");
    }

    private static void RunePairing() {
        var wind = Cast(ComboAction.Storm, 1, 8);
        var rage = Cast(ComboAction.Silk, 7, 10, 12) with { Rage = true };
        var bytes = new Packet();
        rage.Packet(42, "Hall", 3).Copy().WriteData(bytes);
        var packet = new CoopSaveUpdate(new Packet(bytes.ToArray()));
        Require(ComboInput.Read(packet, 42, "Hall", 3, out var read) && read == rage,
            "Rune Rage did not survive the cast packet.");
        packet.PartCount = (ushort) ComboAction.Storm;
        Require(!ComboInput.Read(packet, 42, "Hall", 3, out _), "A storm sent a forged Rune Rage marker.");
        var book = new SilkCombo();
        bool Send(ushort id, ComboInput input, SeenSilk? linked = null) => book.Accept(id, input, input.Time, input.Time, linked);
        ComboPair? Match(ComboLink link = ComboLink.Free) => book.Match(10.2f, true, (_, _) => link);
        Require(Send(1, wind) && Send(2, rage) && Match() is { Form: ComboForm.RuneSurge } &&
            !book.CanEnterStorm(1) && !Send(2, rage) && Match() == null,
            "A late Rune Rage missed a sustained storm or used either spell twice.");
        var closed = wind with { Time = 10.1f, Action = ComboAction.StormEnd, Position = new(3, 2) };
        book.Clear(0);
        Require(Send(1, wind) && Send(1, closed) && book.Accept(2, rage, rage.Time, 10.2f) &&
            Match() is { Form: ComboForm.RuneSurge } after && !after.Cancelled && after.A.End == closed.Position,
            "An out-of-order natural end lost an in-storm cast or the final eye.");
        book.Clear(0);
        Require(Send(1, wind) && Send(1, closed with { Time = 9.99f }) && Send(2, rage) && Match() == null,
            "A cast after the storm ended used its eye.");
        book.Clear(0);
        Require(Send(1, wind) && Send(2, rage) && Match() is { } stale &&
            book.Accept(1, closed with { Time = 9.99f }, 9.99f, 10.3f) && stale.Cancelled,
            "A late storm-end packet showed that the cast had no active wind, but the surge survived.");
        book.Clear(0);
        Require(Send(1, wind) && Send(2, rage) && Match() is { } active &&
            Send(1, closed with { Action = ComboAction.Cancel }) && active.Cancelled, "An interruption counted as a natural end.");
        var distant = rage with { Position = new(9, 2) };
        book.Clear(0);
        Require(Send(1, wind with { Time = 9.9f }) && Send(2, distant) && Match() is { Form: ComboForm.Web },
            "An unlinked distant pair bypassed the web fallback.");
        book.Clear(0);
        var link = new SeenSilk(1, 34);
        Require(Send(2, distant with { LinkPair = link.Pair }, link) && book.TakeLinkedWeb(_ => link) is { } web &&
            Send(1, wind with { Time = 10f }) && Match(ComboLink.Blocked) == null &&
            book.Match(10.2f, true, (_, _) => ComboLink.Linked, runeOpen: (_, _) => false) == null &&
            Match(ComboLink.Linked) is { Form: ComboForm.RuneSurge } &&
            (web with { Form = ComboForm.RuneSurge }).SupersedesWeb(web),
            "A wall or replaced link granted a surge, or a current link swallowed the pair.");
    }

    private static void RuneFlight() {
        static bool Transfer(ComboShow show, out ComboShow value) {
            var bytes = new Packet();
            show.Packet(42, "Hall", 3, 81, 7, 10).Copy().WriteData(bytes);
            return ComboShow.Read(new(new Packet(bytes.ToArray())), 42, "Hall", 3, out value);
        }
        var opening = new ComboShow(Guid.NewGuid(), ComboForm.RuneSurge, ComboPhase.Live, 0, 1, 2, 7, 12,
            Vector2.Zero, new(5, 0), default, default, RuneSurge.Range, RuneSurge.Wait);
        RunePoint[] marks = [
            new(new(1, 0), 2), new(new(1.1f, 0), 2), new(new(-5, 3), 2.1f),
            new(new(8, 1), 2.2f), new(new(5, 7), 2.3f), new(new(17, 0), 2.4f),
            new(new(4, -8), 2.44f), new(new(3, -1), 2.5f), new(new(17.01f, 0), 2.64f)
        ];
        var report = new RuneReport(opening.Token, 12, marks);
        var bytes = new Packet();
        report.Packet(42, "Hall", 3, 81, 10).Copy().WriteData(bytes);
        var packet = new CoopSaveUpdate(new Packet(bytes.ToArray()));
        Require(RuneReport.Read(packet, out var restored) && restored.Points.SequenceEqual(marks) &&
            restored.Matches(opening, 2, 2.7f) && !restored.Matches(opening, 1, 2.7f) &&
            !restored.Matches(opening, 2, .2f) && !restored.Matches(opening, 2, 6f) &&
            !restored.Matches(opening with { Token = Guid.NewGuid() }, 2, 2.7f),
            "Early, late, unrelated or malformed rune reports were accepted.");
        packet.Values[1] = float.NaN;
        Require(!RuneReport.Read(packet, out _) && !RuneReport.Read((report with { Points = [.. marks, marks[0]] })
            .Packet(42, "Hall", 3, 81, 10), out _), "Bad positions or excess marks were accepted.");
        var live = opening with { Runes = marks, C = new(2.65f, 0) };
        var fixedEye = live with { Mask = 1 };
        var observer = new SilkCombo();
        observer.ObserveStormUse(opening, _ => true);
        Require(!observer.CanEnterStorm(1, false) && observer.CanEnterStorm(2, false), "The wrong storm was consumed.");
        observer.ReleaseStorms(_ => false);
        observer.ObserveStormUse(live, _ => true);
        observer.ObserveStormUse(fixedEye, _ => true);
        Require(observer.CanEnterStorm(1, false), "A prior cast's rune update consumed a new storm.");
        Require(Transfer(live, out var joined) && joined.Runes!.SequenceEqual(marks) &&
            RuneSurge.Follows(opening, live) && RuneSurge.Follows(live, fixedEye) &&
            !RuneSurge.Follows(fixedEye, live) && !restored.Matches(live, 2, 2.7f) &&
            !RuneSurge.Extends(marks[..2], [marks[1], marks[0], marks[2]]), "A late report rewound the gathering.");
        var chosen = RuneSurge.Select(marks, opening.A);
        Require(chosen.Length == 6 && chosen.Contains(marks[0]) && chosen.Contains(marks[5]) &&
            !chosen.Contains(marks[1]) && !chosen.Contains(marks[^1]) &&
            RuneSurge.Select([marks[0], marks[0]], opening.A).Length == 1 &&
            !RuneSurge.CanRecall([], 4) && !RuneSurge.CanRecall(marks, 2.71f) && RuneSurge.CanRecall(marks, 2.75f),
            "Selection did not respect the radius, spacing, count or native blast delay.");
        var burst = fixedEye with {
            Phase = ComboPhase.Burst,
            C = new(2.75f, 0),
            Runes = chosen,
            Duration = RuneSurge.Duration
        };
        var moving = burst with { Mask = 0 };
        var correction = burst with { A = new(1, 0), C = new(2.75f, .17f) };
        Require(RuneSurge.Follows(moving, correction) && !RuneSurge.Follows(correction, moving) &&
            !RuneSurge.Follows(correction, correction), "A late natural end could not settle the eye exactly once.");
        Require(RuneSurge.CancelWatch(false, null) && !RuneSurge.CancelWatch(true, ComboPhase.Burst),
            "An aborted cast was not withdrawn before its pairing arrived.");
        Require(Transfer(burst, out var synced) && synced.Runes!.SequenceEqual(chosen) &&
            RuneSurge.Follows(fixedEye, synced) && !RuneSurge.Follows(synced, burst) &&
            !RuneSurge.Follows(synced, live) && !Transfer(burst with { Runes = [] }, out _) &&
            !Transfer(burst with { Runes = marks }, out _) && !Transfer(burst with { Runes = [marks[^1]] }, out _),
            "The host replayed or lost the single rune release.");
        var wheel = RuneSurge.Motion(29);
        var turn = RuneSurge.Motion(69);
        var wave = new RuneWave();
        Require(wheel.Radius == RuneSurge.Rim && MathF.Abs(turn.Angle - wheel.Angle - MathF.PI * 2f) < .0001f &&
            RuneSurge.Motion(86) == RuneSurge.Motion(91) && !wave.Advance(91, .16f) &&
            wave.Advance(95, RuneSurge.Motion(95).Radius) && wave.Enter(5) && !wave.Enter(5) &&
            wave.Advance(110, RuneSurge.Motion(110).Radius) && !wave.Enter(5) && wave.Enter(6) &&
            !wave.Advance(113, RuneSurge.Range) && RuneSurge.Damage(0) == 0 &&
            RuneSurge.Damage(1) == 14 && RuneSurge.Damage(9) == 24, "Incorrect timing or repeated shockwave damage.");
    }

    private static void GuardSettlement() {
        var guard = new ComboShow(Guid.NewGuid(), ComboForm.StormGuard, ComboPhase.Live, 0,
            1, 2, 7, 11, new(4, 2), new(8, 2), new(.04f, 0), default, SilkCombo.StormRadius, StormGuard.Window);
        var foe = new ParryEnemy("Main/Scrollkeeper", 42, ulong.MaxValue);
        var request = new StormReport(guard.Token, 7, GuardSignal.Contact, foe, new(5, 2));
        var other = request with { Serial = 11, Point = new(8, 2) };
        var point = new Vector2(10, 2);
        var packet = new Packet();
        request.Packet(42, "Hall", 3, 81, 10).Copy().WriteData(packet);
        var data = new CoopSaveUpdate(new Packet(packet.ToArray()));
        Require(ComboWire.Valid(data, 42, "Hall", 3) && StormReport.Read(data, out var read) && request == read &&
            !ComboInput.Read(data, 42, "Hall", 3, out _), "Guard report changed or entered the normal cast queue.");
        data.ObjectPath = "";
        Require(!StormReport.Read(data, out _), "An anonymous attack granted a counter.");
        var denied = request with { Signal = GuardSignal.Denied, Enemy = default };
        var rejection = denied.Packet(42, "Hall", 3, 81, 10);
        Require(rejection.Part == ComboWire.Result && StormReport.Read(rejection, out var reply) && reply == denied,
            "A rejected contact did not reach the affected player.");
        rejection.Part = ComboWire.Input;
        Require(!StormReport.Read(rejection, out _), "A client impersonated the host's guard rejection.");
        Require(StormGuard.Valid(guard) &&
            StormGuard.Counter(guard, request, 1, .8f, point) == null &&
            StormGuard.Counter(guard, request, 1, -.01f, point) == null &&
            StormGuard.Counter(guard, request, 2, .1f, point) == null &&
            StormGuard.Counter(guard, request, 3, .1f, point) == null &&
            StormGuard.Counter(guard, request with { Token = Guid.NewGuid() }, 1, .2f, point) == null &&
            StormGuard.NextDamage(guard.GuardBeat, 2) == 0,
            "An expired or unrelated attack consumed the stance, or an idle window hit an enemy.");
        var first = StormGuard.Counter(guard, request, 1, .79f, point)!.Value;
        var second = StormGuard.Counter(guard, other, 2, .38f, point)!.Value;
        Require(StormGuard.ShieldResult(first) == null && StormGuard.ShieldResult(second) == false,
            "The storm took no damage before the defender actually entered the counter.");
        Require(first.Mask == 1 && second.Mask == 2 && StormGuard.Follows(guard, first) &&
            StormGuard.Counter(first, other, 2, .79f, point) == null &&
            StormGuard.Counter(second, request, 1, .38f, point) == null &&
            !StormGuard.Follows(first, second) && !StormGuard.Follows(first, guard),
            "The two participants spent one window twice.");
        var slash = other with { Signal = GuardSignal.Slash, Enemy = default };
        var confirmation = slash with { Signal = GuardSignal.Confirm };
        var verified = StormGuard.Advance(first, confirmation, 2)!.Value;
        Require(StormGuard.ShieldResult(verified) == true &&
            StormGuard.Advance(verified, confirmation, 2) == null &&
            StormGuard.Advance(first, confirmation, 1) == null &&
            StormGuard.ShieldResult(guard with { Phase = ComboPhase.Stop }) == false,
            "A late, forged or cancelled parry blocked damage.");
        var end = slash with { Signal = GuardSignal.Catch, Point = new(13, 2) };
        var dash = StormGuard.Advance(first, slash, 2)!.Value;
        var landed = StormGuard.Advance(dash, end, 2)!.Value;
        Require(StormGuard.Advance(first, end, 2) == landed && StormGuard.Advance(landed, slash, 2) == null &&
            StormGuard.Advance(first, slash, 1) == null && StormGuard.Advance(first, slash with { Serial = 3 }, 2) == null &&
            StormGuard.Advance(first, end with { Point = new(32, 2) }, 2) == null,
            "A missing dash packet blocked a catch or a stale event moved another defender.");
        Require(StormGuard.CutStartAge(0f) == 0f && StormGuard.CutStartAge(.01f) == .01f &&
            StormGuard.CutStartAge(.225f) == .225f && StormGuard.CutStartAge(.3f) == .3f,
            "A prompt or expired guard cut moved in time.");
        foreach (var delay in new[] { .05f, .1005f, .2f }) {
            var start = StormGuard.CutStartAge(delay);
            Require(start is >= 0f and <= .017f, "The confirmed guard cut lost its first visible frame.");
        }
        var opening = landed with { GuardBeat = StormGuard.Catch + 1 };
        var finisher = landed with { GuardBeat = StormGuard.Final };
        Require(StormGuard.Follows(opening, finisher) && !StormGuard.Follows(opening, opening) &&
            !StormGuard.Follows(finisher, opening), "A missing middle cut blocked the finisher or replayed an old cut.");
        var prior = landed;
        var total = 0;
        foreach (var age in new[] { .15f, .20f, .25f }) {
            Require(StormGuard.NextDamage(prior.GuardBeat, age - .005f) == 0, "A cut fired early.");
            total += StormGuard.NextDamage(prior.GuardBeat, age);
            var cut = prior with { GuardBeat = prior.GuardBeat + 1 };
            packet = new Packet();
            cut.Packet(42, "Hall", 3, 81, 8, 10).Copy().WriteData(packet);
            Require(ComboShow.Read(new(new Packet(packet.ToArray())), 42, "Hall", 3, out var synced) &&
                synced == cut && StormGuard.Follows(prior, synced) && !StormGuard.Follows(synced, prior),
                "Counter sequence was lost or a prior step could replay.");
            prior = cut;
        }
        var stop = guard with { Phase = ComboPhase.Stop };
        Require(total == 18 && StormGuard.NextDamage(prior.GuardBeat, .5f) == 0 &&
            !StormGuard.Follows(prior, prior) && !StormGuard.Follows(stop, first) &&
            !StormGuard.Valid(first with { GuardBeat = 8 }) && !StormGuard.Valid(guard with { Mask = 2 }),
            "The counter replayed, leaked damage or revived a cancelled window.");
    }
}
