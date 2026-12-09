extern alias production;

using Ambush = production::SSMP.Game.Client.Save.ShellwoodAmbush;

namespace ProtocolCheck;

internal static class ShellwoodAmbushCheck {
    public static void Run() {
        Check(Ambush.Matches("Shellwood_14", "Ambush Scene", "Control"), "Original controller");
        Check(!Ambush.Matches("Shellwood_12", "Ambush Scene", "Control") &&
              !Ambush.Matches("Shellwood_14", "Boulder", "Control") &&
              !Ambush.Matches("Shellwood_14", "Ambush Scene/Enemies Up", "Control") &&
              !Ambush.Matches("Shellwood_14", "Ambush Scene", "Other"), "Exact room, root and FSM");

        foreach (var state in new[] { Ambush.Start, Ambush.Return }) {
            foreach (var loading in new string?[] { null, "", "Pause", "Init" }) {
                Check(Ambush.Decide(loading, state) == Ambush.Replay.Wait &&
                      Ambush.Snapshot(loading) == null, "Wait for the native initial branch");
            }
            Check(Ambush.Decide("Idle", state) == Ambush.Replay.Apply, "Ready controller can run");
            foreach (var progressed in new[] { Ambush.Start, "Ambush Antic", "Enemies Enter", Ambush.Return }) {
                Check(Ambush.Decide(progressed, state) == Ambush.Replay.Ignore, "Duplicate cannot wake enemies again");
            }
        }
        foreach (var other in new[] { "FLEA RESCUED", "HEART PIECE COLLECTED", "Enemies Enter", "Idle" }) {
            Check(Ambush.Decide("Idle", other) == Ambush.Replay.Ignore, "Only the two local encounter states replay");
        }

        Check(Ambush.Snapshot(Ambush.Start) == Ambush.Start && Ambush.Snapshot("Ambush Antic") == Ambush.Start,
            "A player arriving during the wind-up sees its introduction");
        Check(Ambush.Snapshot("Enemies Enter") == Ambush.Return && Ambush.Snapshot(Ambush.Return) == Ambush.Return,
            "An established encounter uses the silent native re-entry");
        Check(Ambush.Snapshot("Idle") == null && Ambush.Snapshot("Idle", askIfIdle: true) == "Idle",
            "Finishing the save check requests missing progress, and a waiting peer never echoes the request");

        foreach (var late in new[] { "Idle", Ambush.Start, "Ambush Antic", "Enemies Enter", Ambush.Return }) {
            var members = new[] { "Idle", late, "Idle", "Idle" };
            var offer = Ambush.Snapshot(members[1], askIfIdle: true)!;
            for (var i = 0; i < members.Length; i++) {
                if (Ambush.Decide(members[i], offer) == Ambush.Replay.Apply) {
                    members[i] = offer;
                }
                Check(Ambush.Decide(members[i], offer) == Ambush.Replay.Ignore,
                    "Resending one member's state changes no other member twice");
            }
            Check(members[0] == (late == "Idle" ? "Idle" : Ambush.Snapshot(late)),
                "The scene host accepts a guest's encounter after save verification");
        }
        Console.WriteLine("Shellwood ambush passed: native start and re-entry, four players, startup and duplicate delivery.");
    }

    private static void Check(bool value, string message) {
        if (!value) {
            throw new InvalidOperationException(message);
        }
    }
}
