using SSMP.Networking.Packet.Data;

namespace SSMP.Networking.Packet.Connection;

/// <summary>
/// Packet that contains connection information for client to server communication.
/// </summary>
internal class ServerConnectionPacket : BasePacket<ServerConnectionPacketId> {
    public override bool ReadPacket(Packet packet) {
        if (!base.ReadPacket(packet)) return false;
        if (packet.RemainingBytes == 0 && NormalPacketData.ContainsKey(ServerConnectionPacketId.ClientInfo)) return true;
        DiscardPayload();
        return false;
    }

    /// <inheritdoc />
    protected override IPacketData InstantiatePacketDataFromId(ServerConnectionPacketId packetId) {
        return packetId switch {
            ServerConnectionPacketId.ClientInfo => new ClientInfo(),
            ServerConnectionPacketId.Reserved1 => throw new System.FormatException("Reserved handshake bit"),
            _ => new EmptyData()
        };
    }
}
