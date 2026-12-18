extern alias production;

using production::SSMP.Game.Client.Save;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;

namespace ProtocolCheck;

internal static class FishingCatchCheck {
    private static void Require(bool ok, string message) {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run() {
        foreach (var first in new ushort[] { 1, 2 }) {
            var fish = new FishingCatch();
            Require(fish.Claim(first, 7), "The first pickup was refused.");
            Require(!fish.Claim((ushort) (3 - first), 7) && !fish.Claim(first, 7),
                "Two players or a retransmission won the same fish.");
            Require(!fish.TakeLocally(8) && !fish.Finish(first, 7, true) && fish.Grant(first, 7),
                "The angler bypassed a reservation or a pickup skipped authorization.");
            Require(!fish.Finish(first, 6, false) && !fish.Finish(3, 7, false),
                "A stale or foreign cancellation released the winning pickup.");
            Require(fish.Finish(first, 7, true) && !fish.Finish(first, 7, true) && !fish.Claim(3, 8),
                "A collected fish was awarded twice.");
        }

        var local = new FishingCatch();
        Require(local.TakeLocally(1) && local.Finish(CoopTargets.Everyone, 1, true) && !local.Claim(0, 1),
            "A teammate took an already collected local fish.");

        var retry = new FishingCatch();
        Require(retry.Claim(4, 9) && retry.Finish(4, 9, false) && !retry.Claim(4, 9) && retry.Claim(5, 1),
            "A full inventory consumed the fish or a delayed request stole it.");
        var interrupted = new FishingCatch();
        Require(!interrupted.Finish(4, 1, false) && !interrupted.Claim(4, 1) && interrupted.Claim(4, 2),
            "A delayed claim reserved a fish after its pickup was cancelled.");
        Require(!interrupted.Grant(5, 2) && !interrupted.Grant(4, 1) && !interrupted.Close() &&
            interrupted.Claim(5, 3), "An interrupted pickup swallowed the fish.");
        Require(interrupted.Grant(5, 3) && !interrupted.Grant(5, 3) && interrupted.Close() &&
            !interrupted.Close() && !interrupted.Claim(3, 4), "A lost receipt permitted a second award.");
        var id = Guid.NewGuid();
        var frame = new FishingFrame(id, 8, "Reelbug Kite", 4, -3, true, 1, 2, 3, "Land", "kite_1", 4, -3);
        var wire = frame.Packet(42, "Bay", 3);
        var data = new Packet();
        wire.Copy().WriteData(data);
        var received = new CoopSaveUpdate(new Packet(data.ToArray()));
        Require(FishingFrame.Read(received, 42, "Bay", 3, out var decoded) && decoded == frame,
            "The catch changed in transit.");
        Require(!FishingFrame.Read(received, 41, "Bay", 3, out _) &&
            !FishingFrame.Read(received, 42, "Elsewhere", 3, out _) &&
            !FishingFrame.Read(received, 42, "Bay", 4, out _), "A fish crossed rooms or sessions.");
        received.Values[0] = float.NaN;
        Require(!FishingFrame.Read(received, 42, "Bay", 3, out _), "A non-finite fish position was accepted.");
        received.Part = (ushort) FishingMessage.Grant;
        received.TargetId = CoopTargets.Everyone;
        Require(!FishingFrame.ValidRoute(received), "A pickup grant was broadcast.");
        received.TargetId = 0;
        Require(FishingFrame.ValidRoute(received), "Player zero could not claim a fish.");
        Console.WriteLine("Fishing passed: exclusive pickup, retries, room scope and packet round trip.");
    }
}
