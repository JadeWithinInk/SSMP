using System;

namespace SSMP.Networking.Packet.Data;

/// <summary>
/// Packet data for the client info data.
/// </summary>
internal class ClientInfo : IPacketData {
    /// <inheritdoc />
    public bool IsReliable => true;

    /// <inheritdoc />
    public bool DropReliableDataIfNewerExists => false;

    /// <summary>
    /// The username of the client.
    /// </summary>
    public string Username { get; set; } = null!;

    /// <summary>
    /// The authentication key of the client.
    /// </summary>
    public string AuthKey { get; set; } = null!;

    private const ushort LegacyPadding = 0;
    internal string? HandshakeVersion { get; set; }

    public void WriteData(IPacket packet) {
        packet.Write(Username);
        packet.Write(AuthKey);
        packet.Write(LegacyPadding);
        packet.Write(HandshakeVersion ?? throw new InvalidOperationException("Missing client protocol version"));
    }

    public void ReadData(IPacket packet) {
        Username = packet.ReadString();
        AuthKey = packet.ReadString();
        if (packet.ReadByte() != 0 || packet is Packet { RemainingBytes: 1 }) {
            HandshakeVersion = null;
            Handshake.SkipIncompatibleBody(packet);
            return;
        }
        if (packet.ReadByte() != 0) throw new FormatException("Invalid handshake header");
        HandshakeVersion = Handshake.ReadVersion(packet);
    }
}
