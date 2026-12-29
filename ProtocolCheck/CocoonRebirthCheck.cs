extern alias production;

using production::SSMP.Game.Client.Save;
using production::SSMP.Game.Settings;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;

namespace ProtocolCheck;

internal static class CocoonRebirthCheck {
    public static void Run() {
        CheckRescueProgress();
        CheckRescueRule();
        Require(CocoonRebirth.Opened(false, false, false, 5, 5) &&
            CocoonRebirth.Opened(false, false, false, 6, 5), "Fifth or simultaneous last hit was ignored.");
        Require(!CocoonRebirth.Opened(true, false, false, 5, 5) &&
            !CocoonRebirth.Opened(false, true, false, 5, 5) &&
            !CocoonRebirth.Opened(false, false, true, 5, 5) &&
            !CocoonRebirth.Opened(false, false, false, 4, 5), "A non-rescue played a cocoon release.");

        var seen = new CocoonRebirth();
        foreach (ushort credit in new ushort[] { 0, 1 }) {
            var packet = new Packet();
            new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.RescueStoodUp, Key = 31, Part = credit, Scene = "Hall"
            }.Copy().WriteData(packet);
            var up = new CoopSaveUpdate(new Packet(packet.ToArray()));
            Require(up.Kind == CoopSaveUpdateKind.RescueStoodUp && up.Part == credit, "Changed rescue credit.");
            seen.Observe(2, 31);
            seen.Observe(3, 32);
            seen.Close(2, 4.25f, 6f, 8f);
            seen.Close(2, 5f, 6f, 8.1f);
            Require(!seen.Confirm(2, 30, up.Scene, "Hall", 8.2f, out _) &&
                !seen.Confirm(3, up.Key, up.Scene, "Hall", 8.2f, out _), "Stale or cross-player confirmation.");
            Require(seen.Confirm(2, up.Key, up.Scene, "Hall", 8.3f, out var centre) && centre == (4.25f, 6f) &&
                !seen.Confirm(2, up.Key, up.Scene, "Hall", 8.4f, out _), "Lost, misplaced or repeated release.");
            seen.Close(3, 2f, 7f, 8f);
            Require(seen.Confirm(3, 32, "Hall", "Hall", 8.4f, out _), "A second rescue was suppressed.");
        }

        foreach (var mode in new[] { "not shown", "old peer", "late", "left", "reset", "room", "replaced", "invalid" }) {
            if (mode != "not shown") seen.Observe(4, 9);
            seen.Close(4, mode == "invalid" ? float.NaN : 1f, 2f, 1f);
            if (mode == "left") seen.Forget(4);
            if (mode == "reset") seen.Clear();
            if (mode == "replaced") seen.Observe(4, 10);
            Require(!seen.Confirm(4, 9, mode == "old peer" ? "" : "Hall", mode == "room" ? "Gate" : "Hall",
                mode == "late" ? 4f : 2f, out _), $"Unexpected release for {mode}.");
        }

        Require(CocoonRebirth.CanPose("Idle", .01f, .001f) &&
            !CocoonRebirth.CanPose("Run", .01f, 0f) && !CocoonRebirth.CanPose("Attack", .01f, 0f) &&
            !CocoonRebirth.CanPose("Idle", 5f, 0f) && !CocoonRebirth.CanPose("Idle", 1f, .03f) &&
            !CocoonRebirth.CanPose(null, 0f, 0f), "A busy or displaced body held a rescue pose.");
        var land = CocoonRebirth.Landing;
        Require(CocoonRebirth.Pose(0f) is { Height: 0f, Clip: "Airborne" } &&
            CocoonRebirth.Pose(land / 2f) is { Height: > 1f, Clip: "Fall" } &&
            CocoonRebirth.Pose(land) is { Height: 0f, Clip: "Land" } &&
            CocoonRebirth.Pose(land + .13f) == null, "Rise or return to normal animation failed.");
        using var stream = typeof(CocoonRebirth).Assembly.GetManifestResourceStream("SSMP.Resource.cocoon-release.pcm");
        Require(stream != null && stream.Length == 2 * 24000 * CocoonRebirth.Duration, "Missing or mistimed release.");
        using var reader = new BinaryReader(stream!);
        var peak = 0;
        while (stream!.Position < stream.Length) peak = Math.Max(peak, Math.Abs((int) reader.ReadInt16()));
        Require(peak is > 4096 and < 16384, "Silent cue or insufficient headroom for two overlapping sounds.");
        Console.WriteLine("PVE cocoon rebirth, remote confirmation, pose and audio passed.");
    }

    private static void CheckRescueProgress() {
        var rules = new ServerSettings();
        var victim = new RescueProgress();
        var teammate = new RescueProgress();
        foreach (var expected in new[] { 5, 7, 9, 11, 13, 13 }) {
            var needed = victim.Begin(rules, false, false);
            Require(needed == expected, $"Expected {expected} rescue hits, got {needed}.");
            var packet = new Packet();
            new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.RescueOffer, PartCount = needed, Key = 99, Scene = "Hall",
                Values = [1f, 2f, 0f, 0f, 0f, 0f]
            }.Copy().WriteData(packet);
            var offer = new CoopSaveUpdate(new Packet(packet.ToArray()));
            var local = new RescueTally(needed);
            var remote = new RescueTally(RescueProgress.Target(offer.PartCount, false, false)) { OwnHits = 2 };
            local.Receive(1, 2);
            foreach (var tally in new[] { local, remote }) {
                var before = (ushort) (needed - 3);
                tally.Receive(2, before);
                tally.Receive(2, before);
                tally.Receive(2, 1);
                Require(tally.Needed == expected && tally.Hits == expected - 1 && !tally.Complete,
                    "A duplicate or delayed hit opened a cocoon early.");
                tally.Receive(2, (ushort) (before + 1));
                Require(tally.Complete && CocoonRebirth.Opened(false, false, false, tally.Hits, tally.Needed),
                    "Joint rescue failed at target.");
            }

            victim.Rescued(local.Needed);
            victim.Rescued(local.Needed);
            Require(teammate.Needed == 5, "Rescuing a teammate increased the rescuer's target.");
        }

        Require(RescueProgress.Target(13, true, false) == 5 && RescueProgress.Target(13, false, true) == 5,
            "Sparring or lava chase used the normal cocoon target.");
        foreach (ushort offered in new ushort[] { 0, 3, 6, 15, ushort.MaxValue }) {
            Require(RescueProgress.Target(offered, false, false) == 5, "Invalid or missing rescue target.");
        }

        teammate.Rescued(5);
        var bench = new object();
        victim.BenchState(bench, "Start Rest");
        victim.BenchState(bench, "Fake?");
        victim.BenchState(new object(), "Resting");
        Require(victim.Needed == 13, "A cancelled sit or a different bench reset the target.");
        victim.BenchState(bench, "Init Resting 2");
        victim.BenchState(bench, "Resting");
        Require(victim.Needed == 13, "Waking up at a bench counted as sitting down.");
        victim.BenchState(bench, "Start Rest");
        victim.ForgetBench();
        Require(victim.Needed == 13 && victim.SittingAt == null, "Changing rooms reset the target or kept a bench.");
        victim.BenchState(bench, "Start Rest NoTween");
        victim.BenchState(bench, "Resting");
        Require(victim.Needed == 5 && teammate.Needed == 7, "Resting reset the wrong player.");
        victim.Rescued(5);
        victim.BenchState(bench, "Start Rest");
        victim.BenchState(bench, "Resting");
        Require(victim.Needed == 5, "A regular sit did not reset the target.");
        victim.Rescued(5);
        victim.EveryoneDown(spar: true);
        Require(victim.Needed == 7, "Losing a spar reset the target.");
        victim.EveryoneDown(spar: false);
        teammate.EveryoneDown(spar: false);
        Require(victim.Needed == 5 && teammate.Needed == 5, "Team wipe left a higher rescue target.");
    }

    private static void CheckRescueRule() {
        var rules = new ServerSettings { CoopActions = false };
        var victim = new RescueProgress();
        RescueTally Start() => new(victim.Begin(rules, false, false));

        for (var i = 0; i < 4; i++) victim.Rescued(Start().Needed);
        var active = Start();
        active.Receive(1, 12);
        rules.IncreaseRescueHits = false;
        Require(active.Needed == 13 && !active.Complete, "Disabling progression opened a pending cocoon.");
        active.Receive(2, 1);
        Require(active.Complete, "The original rescue target could not be reached.");
        victim.Rescued(active.Needed);

        for (var i = 0; i < 4; i++) {
            var fixedHits = Start();
            fixedHits.Receive(1, 2);
            fixedHits.Receive(2, 2);
            Require(fixedHits.Needed == 5 && !fixedHits.Complete, "Disabled progression must require five hits.");
            fixedHits.Receive(2, 3);
            Require(fixedHits.Complete, "A fixed cocoon ignored the fifth shared hit.");
            victim.Rescued(fixedHits.Needed);
            Require(victim.Needed == 5, "A fixed rescue counted towards the next cocoon.");
        }

        var lastFixed = Start();
        lastFixed.Receive(1, 4);
        rules.IncreaseRescueHits = true;
        Require(lastFixed.Needed == 5 && !lastFixed.Complete, "Re-enabling progression changed a pending cocoon.");
        lastFixed.Receive(2, 1);
        Require(lastFixed.Complete, "A pending fixed rescue lost its progress.");
        victim.Rescued(lastFixed.Needed);
        Require(Start().Needed == 5, "Re-enabling progression counted a fixed rescue.");
        victim.Rescued(5);
        rules.IncreaseRescueHits = true;
        Require(Start().Needed == 7, "An unchanged room rule cleared the rescue count.");
        rules.IncreaseRescueHits = false;
        rules.IncreaseRescueHits = true;
        Require(Start().Needed == 5, "Re-enabling progression restored an old target.");
    }

    private static void Require(bool ok, string why) {
        if (!ok) throw new InvalidOperationException(why);
    }
}
