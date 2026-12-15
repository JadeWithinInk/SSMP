extern alias production;

using production::SSMP.Game.Client.Save;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;

namespace ProtocolCheck;

internal static class CocoonRebirthCheck {
    public static void Run() {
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

    private static void Require(bool ok, string why) {
        if (!ok) throw new InvalidOperationException(why);
    }
}
