extern alias production;

using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class TeammateVitalsCheck {
    public static void Run() {
        var sample = new VitalsSample();
        var full = new TeammateVitals(5, 5, 0, 9, 9);
        var low = new TeammateVitals(2, 6, 0, 1, 12);
        var healed = low with { Health = 4, Silk = 0 };
        var packet = new Packet();
        new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.TeammateVitals, Key = 123, Sequence = 1, Scene = "Bone_01",
            PlayerId = 2, TargetId = 3, Amounts = full.Pack()
        }.Copy().WriteData(packet);
        var update = new CoopSaveUpdate(new Packet(packet.ToArray()));
        Require(update.Kind == CoopSaveUpdateKind.TeammateVitals && update.PlayerId == 2 && update.TargetId == 3 &&
                sample.Receive(123, "Bone_01", 1, update.Key, update.Scene, update.Sequence, update.Amounts, 0) &&
                sample.Read(1, 0) == full, "Directed vitals did not survive the wire format");

        bool Read(ulong serial, TeammateVitals stats, float time = 1, ulong key = 123, string room = "Bone_01") =>
            sample.Receive(123, "Bone_01", 1, key, room, serial, stats.Pack(), time);
        Require(!Read(2, low, key: 124) && !Read(2, low, room: "Ant_20") && !Read(2, low, room: "") &&
                !Read(2, full with { Health = 8 }) && !Read(2, full with { Silk = -1 }) &&
                !Read(2, full with { Blue = -1 }) && !Read(2, full with { MaxSilk = int.MaxValue }) &&
                !sample.Receive(123, "Bone_01", 1, 123, "Bone_01", 2, [1, 2, 3], 1),
            "Wrong room, session or malformed vitals were accepted");
        Require(Read(3, low) && sample.AlertUntil > 1 && sample.Read(1, 1) == low, "No low-health transition");
        var alert = sample.AlertUntil;
        Require(!Read(2, full) && !Read(3, full) && Read(4, low, 2) && sample.AlertUntil == alert &&
                sample.Read(1, 2) == low, "Delayed, duplicate or periodic updates caused an alert or rollback");
        Require(sample.Read(2, 2) == null && sample.Read(1, 5) == null, "Room change or timeout retained old vitals");
        Require(Read(5, low, 6), "Fresh sample lost");
        sample.Invalidate();
        Require(sample.Read(1, 6) == null && !Read(5, full, 6) && Read(6, healed, 7) && sample.Read(1, 7) == healed,
            "Rescue leaked the previous life or suppressed the post-rescue update");
        Require(!TeammateVitals.Show(VitalsMode.Off, true, true, low) &&
                TeammateVitals.Show(VitalsMode.Always, false, false, null) &&
                TeammateVitals.Show(VitalsMode.Combat, true, false, full) &&
                !TeammateVitals.Show(VitalsMode.Combat, false, false, full) &&
                TeammateVitals.Show(VitalsMode.Low, false, true, null) &&
                TeammateVitals.Show(VitalsMode.Low, false, false, low) &&
                !TeammateVitals.Show(VitalsMode.Low, false, false, low with { Blue = 1 }) &&
                !TeammateVitals.Show(VitalsMode.Low, false, false, null), "Unexpected visibility mode");
        Console.WriteLine("Teammate vitals: packet, session, room, freshness, rescue and display checks passed.");
    }

    private static void Require(bool ok, string message) {
        if (!ok) throw new InvalidOperationException(message);
    }
}
