extern alias production;

using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using SSMP.Game.Client.Save;
using Motion = production::SSMP.Game.Client.Save.TetherMotion;

namespace ProtocolCheck;

internal static class TetherMotionCheck {
    internal static void Run() {
        Require(Motion.CastFrame(0f, false) == 0f && Motion.CastFrame(8f, false) < Motion.Hit &&
            Motion.CastFrame(.1f, false) == Motion.CastFrame(.1f, true) &&
            Motion.CastFrame(8f, true) >= Motion.Hit && Motion.CastFrame(8f, true) < Motion.Launch &&
            Motion.PullFrame(0f) == Motion.Launch && Motion.Windup == .35f,
            "Latency restarted the throw, showed a false hit or moved a teammate too soon.");
        Require(Motion.Flight(Motion.Throw) == 0f && Motion.Flight(8f) is > 0f and < 1f &&
            Motion.Flight(Motion.Hit) == 1f && Motion.Flight(Motion.PullFrame(0f)) == 1f,
            "The needle failed to reach its target before the pull.");

        Require(Motion.Hit == 13f && Motion.Launch - Motion.Hit == 8f &&
            Motion.Flight((Motion.Hit + Motion.Throw) * .5f) is > .5f and < 1f,
            "The cast lost the needle flight or the time to tighten the silk.");
        var cruise = Motion.PullSpeed(.2f, 5f);
        Require(Motion.PullSpeed(0f, 5f) < Motion.PullSpeed(.1f, 5f) &&
            Motion.PullSpeed(.1f, 5f) < cruise && cruise < 23f &&
            Motion.PullSpeed(.4f, .2f) is > 0f and < 9f && Motion.PullSpeed(.4f, 1f) < cruise,
            "The pull must accelerate, then ease without stalling at the destination.");
        Require(Motion.Arrival(0f, false) == 1f && Motion.Arrival(5f, true) == 0f &&
            Motion.Arrival(2.5f, true) > Motion.Arrival(2.5f, false) &&
            Motion.Upper(41f, -1f, .6f)?.Clip == "Harpoon Catch" &&
            Motion.Lower(41f, -1f, .6f)?.Clip == "Fall" && Motion.Lower(44f, 0f, 1f) == null,
            "The catch must start before landing and release the lower pose immediately.");

        static void Frame(float frame, string upper, string? lower, float release = -1) {
            Require(Motion.Upper(frame, release)?.Clip == upper && Motion.Lower(frame, release)?.Clip == lower,
                $"Unexpected tether clips at {frame} (release {release}).");
        }
        Frame(0, "Harpoon Antic", null);
        Frame(Motion.Throw, "Harpoon Throw", null);
        Frame(Motion.Hit, "Harpoon Throw", null);
        Frame(Motion.PullFrame(0f), "Harpoon Throw", "Harpoon Dash");
        Frame(Motion.PullFrame(.4f), "Harpoon Throw", null, 0);
        Frame(Motion.PullFrame(.5f), "Harpoon Catch", null, Motion.Retract);
        Require(Motion.Upper(60, Motion.Recovery) == null && Motion.Lower(60, Motion.Recovery) == null,
            "The landing kept an overlay on a player.");

        var top = new TetherSession();
        var below = new TetherSession();
        top.Offer(2, 1f);
        Require(below.Accept(1, top.For(2), 1f) && top.Grant(2, below.For(1), 1.1f) &&
            top.PairId == below.PairId, "The two observers disagree on the pair.");
        var a = Observe(top, 1);
        var b = Observe(below, 2);
        Require(a.With(1, b) && !a.With(3, b) && !a.With(1, b with { PairId = b.PairId ^ 1 }) &&
            !b.With(2, a) && !a.With(1, default), "Mixed, reversed or missing grants were displayed.");
        Require(below.BeginPull(1, top.For(2), 1f + Motion.Windup) && a.With(1, Observe(below, 2)),
            "The pull broke a valid spectator pair.");
        var sample = new VitalsSample();
        Require(sample.Receive(1, "A", 7, 1, "A", 1, [3, 5, 0, 4, 9], 4f), "Missing peer vitals.");
        sample.Observed = a;
        Require(sample.Tether(7, 4f) == default && sample.ViewOfPair(7, 4f) == a &&
            sample.ViewOfPair(8, 4f) == default && sample.ViewOfPair(7, 5f) == default,
            "A visual became a control signal or outlived its room.");
        sample.Invalidate();
        Require(sample.ViewOfPair(7, 4f) == default && ObservedTether.Decode([4, -1, 1]) == default &&
            ObservedTether.Decode([4, ushort.MaxValue, 1]) == default && ObservedTether.Decode([2, 3, 1]) == default &&
            ObservedTether.Decode([(int) TetherMode.Offer, 3, 1]) == default && ObservedTether.Decode([3, 4]) == default,
            "Invalid spectator metadata was accepted.");
        Console.WriteLine("Tether motion passed: targeted needle, impact, pull, release and spectator isolation.");
    }

    private static ObservedTether Observe(TetherSession session, ushort from) {
        Require(session.For(3) == default, "Observers received a private control signal.");
        var packet = new Packet();
        new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.TeammateVitals, PlayerId = from, TargetId = 3, Scene = "A",
            Amounts = [4, 5, 0, 9, 9], FlagValues = [(int) session.Mode, session.Peer!.Value, session.PairId]
        }.Copy().WriteData(packet);
        var update = new CoopSaveUpdate(new Packet(packet.ToArray()));
        Require(update.Part == 0 && update.ObjectPath == "" && update.FsmName == "",
            "Spectator data must not convey a usable invitation.");
        return ObservedTether.Decode(update.FlagValues);
    }

    private static void Require(bool ok, string reason) {
        if (!ok) throw new InvalidOperationException(reason);
    }
}
