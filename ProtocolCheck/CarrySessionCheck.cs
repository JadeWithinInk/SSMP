extern alias production;

using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class CarrySessionCheck {
    internal static void Run() {
        var a = new CarrySession();
        var b = new CarrySession();
        var c = new CarrySession();
        Require(a.Grab(2, 1f) && !a.Grab(3, 1f) && a.For(3) == default, "A grab must have exactly one target.");
        var grab = Wire(a.For(2), 1, 2);
        Require(a.Advance(2, default, 1.01f) && b.Ride(1, grab, 1.02f) && b.Linked &&
            b.Advance(1, grab, 1.03f) && !b.Ride(3, grab, 1.03f) && !b.Grab(3, 1.04f),
            "A valid grab should pick up the rider immediately and exclusively.");
        var linked = Wire(b.For(1), 2, 1);
        Require(c.Ride(1, grab, 1.05f) && !a.Advance(3, c.Signal, 1.06f) &&
            a.Advance(2, linked, 1.07f) && a.Mode == CarryMode.Carrying &&
            !c.Advance(1, a.Signal, 1.08f) && b.Advance(1, Wire(a.For(2), 1, 2), 1.08f) &&
            !b.Advance(1, grab, 1.09f) && b.PairId == a.PairId &&
            a.Advance(2, b.Signal, 9f) && b.Advance(1, a.Signal, 9f),
            "Only complementary roles with the same pair of tokens may renew a ride.");
        var carrier = View(a, 2);
        var rider = View(b, 1);
        Require(carrier.With(1, rider) && !carrier.With(1, carrier) && !carrier.With(3, rider) &&
            !carrier.With(1, rider with { PairId = rider.PairId + 1 }) && !carrier.With(2, rider) &&
            ObservedCarry.Decode([4, 2, a.PairId]) == default && ObservedCarry.Decode([21, -1, 2]) == default &&
            ObservedCarry.Decode([22, 1]) == default, "Observers must match both players and their current roles.");
        b.Throw(false, 9.1f);
        Require(b.Mode == CarryMode.Riding && b.TakeThrow(1, a.Signal, 9.1f) == 0,
            "Riders cannot launch themselves or turn a heartbeat into a throw.");
        a.Throw(true, 9.2f);
        var right = Wire(a.For(2), 1, 2);
        a.Throw(false, 9.3f);
        Require(a.Signal == right && a.For(3) == default && a.Advance(2, linked, 9.3f) &&
            !View(a, 2).With(1, rider) && !a.Advance(2, linked, 10.1f) &&
            b.TakeThrow(3, right, 9.3f) == 0 && b.TakeThrow(1, right with { Reply = c.Signal.Reply }, 9.3f) == 0 &&
            b.TakeThrow(1, right, 9.4f) == 1 && !b.Linked && b.TakeThrow(1, right, 9.5f) == 0,
            "Only the carrier can throw, exactly once in the chosen direction.");
        a.Clear();
        Require(a.Grab(2, 11f) && a.Signal != grab && !a.Advance(2, linked, 11.1f) &&
            !a.Advance(2, default, 12f), "Old replies or late pickups were accepted.");
        a.Clear();
        Require(a.Grab(2, 13f) && b.Ride(1, a.Signal, 13.05f), "Could not pick up after a previous throw.");
        a.Throw(false, 13.1f);
        Require(!a.Throwing && a.Advance(2, b.Signal, 13.2f) && a.Throwing &&
            b.TakeThrow(1, right, 13.2f) == 0 && b.TakeThrow(1, Wire(a.Signal, 1, 2), 13.3f) == -1,
            "A quick second tap must queue a left throw until the rider is known.");
        a.Clear();
        Require(a.Grab(2, 14f) && b.Ride(1, a.Signal, 14.1f) && a.Advance(2, b.Signal, 14.2f),
            "Escape setup failed.");
        b.Clear();
        a.Throw(true, 14.3f);
        Require(!a.Advance(2, default, 14.4f) && b.TakeThrow(1, a.Signal, 14.4f) == 0,
            "A rider who already escaped was thrown.");
        a.Clear();
        Require(a.Grab(2, 15f) && b.Grab(1, 15f) && !a.Advance(2, b.Signal, 15.1f) &&
            !b.Advance(1, a.Signal, 15.1f), "Crossed grabs must not create a circular carry.");
        Require(CarrySession.Ready > 2 && CarrySignal.Decode(6, grab.Offer!, "") == default &&
            CarrySignal.Decode(10, grab.Offer!, "") == default && CarrySignal.Decode(14, right.Offer!, right.Reply!) == default &&
            CarrySignal.Decode(20, "bad", "") == default && CarrySignal.Decode(20, right.Offer!, right.Reply!) == default &&
            CarrySignal.Decode(21, linked.Offer!, "") == default && CarrySignal.Decode(22, linked.Offer!, linked.Offer!) == default &&
            CarrySignal.Decode(23, linked.Offer!, Guid.Empty.ToString("N")) == default &&
            CarrySignal.Decode(25, linked.Offer!, linked.Reply!) == default, "Old or malformed signals were accepted.");
        var sample = new VitalsSample();
        bool Update(ulong sequence, CarrySignal signal, bool ready = false, int hp = 4) =>
            sample.Receive(1, "room", 7, 1, "room", sequence, [hp, 5, 0, 4, 9], 10f, carry: signal, grabbable: ready);
        Require(Update(1, default, true) && sample.CanBeGrabbed(7, 10.2f) && !sample.CanBeGrabbed(8, 10.2f) &&
            Update(2, linked) && !sample.CanBeGrabbed(7, 10.2f) && sample.Carry(7, 10.2f) == linked &&
            sample.Carry(7, 11f) == default && sample.Carry(8, 10.2f) == default &&
            Update(4, default) && !Update(3, linked) && sample.Carry(7, 10.3f) == default &&
            Update(5, linked, hp: 0) && sample.Carry(7, 10.2f) == default,
            "A stale, released, downed or cross-room partner remained linked.");
        Require(Update(6, default), "Observer sample was rejected.");
        sample.CarryView = rider;
        Require(sample.ViewOfCarry(7, 10.3f) == rider && sample.ViewOfCarry(8, 10.3f) == default &&
            sample.ViewOfCarry(7, 11f) == default && Update(7, default) && sample.ViewOfCarry(7, 10.3f) == default,
            "A released or stale ride stayed visible.");
        Require(sample.ReleasedCarry(7, 10.3f) && !sample.ReleasedCarry(8, 10.3f) &&
            !sample.ReleasedCarry(7, 11f) && Update(8, linked) && !sample.ReleasedCarry(7, 10.25f) &&
            Update(9, default, hp: 0) && !sample.ReleasedCarry(7, 10.3f),
            "Only a live, unpaired player in the same room can start the dismount.");
        Require(sample.NewGrab(grab) && !sample.NewGrab(grab) && !sample.NewGrab(default) &&
            !sample.NewGrab(grab) && sample.NewGrab(a.Signal), "A repeated grab captured the same player twice.");
        CheckDart(false, false);
        CheckDart(true, true);
        CheckTetherCatch();
        Console.WriteLine("Carrying passed: grab, tether catch, escape, directed throws, Sharpdart, silk payment, expiry and replay.");
    }

    private static void CheckTetherCatch() {
        var anchor = new TetherSession();
        var pulled = new TetherSession();
        var carrier = new CarrySession();
        var rider = new CarrySession();
        anchor.Offer(2, 1f);
        Require(pulled.Accept(1, anchor.For(2), 1.1f) && anchor.Grant(2, pulled.For(1), 1.2f),
            "Could not attach the needle.");
        var grant = anchor.For(2);
        Require(!rider.RideFromPull(pulled, 1, grant, 1.25f, true) && pulled.BeginPull(1, grant, 1.3f) &&
            !rider.RideFromPull(pulled, 3, grant, 1.4f, true) &&
            !rider.RideFromPull(pulled, 1, default, 1.4f, true) &&
            rider.RideFromPull(pulled, 1, grant, 1.5f, true), "Only a live pull may become a ride.");
        pulled.Clear();
        var arrived = Wire(rider.For(1), 2, 1);
        Require(rider.AwaitingCatch(1, grant, 1.6f) && !rider.AwaitingCatch(1, grant, 2.4f) &&
            !rider.AwaitingCatch(3, grant, 1.6f) && rider.For(3) == default &&
            !carrier.CatchFromPull(anchor, 3, arrived, 1.6f) &&
            !carrier.CatchFromPull(anchor, 2, arrived with { Reply = Guid.NewGuid().ToString("N") }, 1.6f) &&
            !carrier.CatchFromPull(anchor, 2, default, 1.6f) &&
            carrier.CatchFromPull(anchor, 2, arrived, 1.6f), "A missing or unrelated landing triggered a grab.");
        anchor.Clear();
        Require(carrier.Mode == CarryMode.Carrying && rider.Mode == CarryMode.Riding &&
            carrier.Advance(2, arrived, 1.7f) && rider.Advance(1, Wire(carrier.For(2), 1, 2), 1.7f) &&
            !rider.AwaitingCatch(1, grant, 1.8f) && View(carrier, 2).With(1, View(rider, 1)),
            "The handoff did not settle into an ordinary carry.");
        carrier.Throw(true, 1.9f);
        carrier.PowerThrow(2, arrived, () => 4);
        var dart = Wire(carrier.For(2), 1, 2);
        Require(dart.SharpDart && rider.TakeThrow(1, dart, 2f) == 1 && rider.TakeThrow(1, dart, 2.1f) == 0,
            "The next press should throw the caught teammate once with Sharpdart.");
        carrier.Clear();
        Require(!carrier.CatchFromPull(anchor, 2, arrived, 2.2f) &&
            !rider.RideFromPull(pulled, 1, grant, 2.2f, true), "A cleared tether caught a teammate again.");
    }

    private static void CheckDart(bool right, bool queued) {
        var carrier = new CarrySession();
        var rider = new CarrySession();
        var payments = 0;
        int Spend() {
            payments++;
            return 4;
        }

        Require(carrier.Grab(2, 0f) && rider.Ride(1, carrier.For(2), .01f, true), "Dart setup failed.");
        var ready = Wire(rider.For(1), 2, 1);
        if (queued) carrier.Throw(right, .02f);
        carrier.PowerThrow(2, ready, Spend);
        Require(payments == 0 && carrier.Advance(2, ready, .03f) && !carrier.Signal.SharpDart,
            "Silk was spent before a throw or the rider's capability leaked.");
        if (!queued) carrier.Throw(right, .04f);
        carrier.PowerThrow(3, ready, Spend);
        carrier.PowerThrow(2, ready with { Reply = Guid.NewGuid().ToString("N") }, Spend);
        Require(payments == 0, "An unrelated rider authorized a charge.");
        carrier.PowerThrow(2, ready, Spend);
        carrier.PowerThrow(2, ready, Spend);
        var dart = Wire(carrier.For(2), 1, 2);
        Require(payments == 1 && dart.SharpDart && carrier.For(3) == default &&
            rider.TakeThrow(3, dart, .05f) == 0 && rider.TakeThrow(1, dart, .06f) == (right ? 1 : -1) &&
            rider.TakeThrow(1, dart, .07f) == 0, "A paid throw must cast once in the chosen direction.");
        Require(carrier.DeclineDart(3, dart.Reply!) == 0 && carrier.DeclineDart(2, dart.Offer!) == 0 &&
            carrier.DeclineDart(2, dart.Reply!) == 4 && carrier.DeclineDart(2, dart.Reply!) == 0,
            "Only the matching throw can refund its actual cost once.");
        carrier.Clear();
        Require(carrier.Grab(2, 1f) && rider.Ride(1, carrier.Signal, 1.1f, queued) &&
            carrier.Advance(2, rider.Signal, 1.2f), "Ordinary throw setup failed.");
        carrier.Throw(right, 1.3f);
        carrier.PowerThrow(2, rider.Signal, () => {
            Require(queued, "A rider without Sharpdart support caused a charge.");
            return 0;
        });
        var normal = Wire(carrier.For(2), 1, 2);
        Require(!normal.SharpDart && rider.TakeThrow(1, normal, 1.4f) == (right ? 1 : -1) &&
            carrier.DeclineDart(2, dart.Reply!) == 0, "An unpaid or unsupported throw must stay ordinary.");
    }

    private static ObservedCarry View(CarrySession session, ushort partner) {
        var packet = new Packet();
        new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.TeammateVitals, FlagValues = [(int) session.Mode, partner, session.PairId]
        }.Copy().WriteData(packet);
        var update = new CoopSaveUpdate(new Packet(packet.ToArray()));
        Require(ObservedTether.Decode(update.FlagValues) == default && update.ObjectPath == "" && update.FsmName == "",
            "A spectator received private invitation tokens or a tether.");
        return ObservedCarry.Decode(update.FlagValues);
    }

    private static CarrySignal Wire(CarrySignal signal, ushort from, ushort to) {
        var packet = new Packet();
        new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.TeammateVitals, Key = 13, Scene = "A", PlayerId = from, TargetId = to,
            Sequence = 5, Amounts = [4, 5, 0, 8, 9], Part = (ushort) signal.Mode, PartnerKey = "aid",
            ObjectPath = signal.Offer ?? "", FsmName = signal.Reply ?? "",
            PartCount = signal.SharpDart ? CarrySignal.Dart : (ushort) 0
        }.Copy().WriteData(packet);
        var update = new CoopSaveUpdate(new Packet(packet.ToArray()));
        var decoded = CarrySignal.Decode(update.Part, update.ObjectPath, update.FsmName, update.PartCount);
        Require(update.IsReliable && update.PlayerId == from && update.TargetId == to &&
            update.PartnerKey == "aid" && decoded == signal &&
            TetherSignal.Decode(update.Part, update.ObjectPath, update.FsmName) == default,
            "Carrying changed vitals, recipients or the tether channel.");
        return decoded;
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
