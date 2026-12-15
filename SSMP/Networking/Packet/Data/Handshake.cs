using System;

namespace SSMP.Networking.Packet.Data;

internal static class Handshake {
    internal static string ReadVersion(IPacket packet) {
        var value = packet.ReadString();
        if (value.Length is < 1 or > 32) throw new FormatException("Invalid protocol version length");
        foreach (var c in value) {
            if (c is not (>= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '.' or '-')) {
                throw new FormatException("Invalid protocol version");
            }
        }
        return value;
    }

    internal static void SkipIncompatibleBody(IPacket packet) {
        if (packet is not Packet { RemainingBytes: > 0 } frame) throw new FormatException("Incomplete handshake");
        frame.ReadBytes(frame.RemainingBytes - 1);
    }
}
