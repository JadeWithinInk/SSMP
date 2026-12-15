namespace SSMP.Networking.Packet.Data;

/// <summary>
/// Tells the client that the server is shutting down.
/// </summary>
internal class ServerClientDisconnect : IPacketData {
    /// <inheritdoc/>
    public bool IsReliable => true;

    /// <inheritdoc/>
    public bool DropReliableDataIfNewerExists => false;

    /// <summary>
    /// The reason for the disconnect.
    /// </summary>
    public DisconnectReason Reason { get; set; }

    /// <inheritdoc/>
    public void WriteData(IPacket packet) {
        packet.Write((byte) Reason);
    }

    /// <inheritdoc/>
    public void ReadData(IPacket packet) {
        Reason = (DisconnectReason) packet.ReadByte();
        if (Reason != DisconnectReason.Shutdown) {
            throw new System.FormatException("Unknown server disconnect reason");
        }
    }
}

/// <summary>
/// The reason for the disconnect from the server.
/// </summary>
public enum DisconnectReason {
    /// <summary>The server is shutting down.</summary>
    Shutdown = 0
}
