using SSMP.Networking.Packet.Data;

namespace SSMP.Networking.Packet.Connection;

/// <summary>
/// Packet that contains connection information for server to client communication.
/// </summary>
internal class ClientConnectionPacket : BasePacket<ClientConnectionPacketId> {
    internal void SetServerInfo(ServerInfo info) {
        SetSendingPacketData(ClientConnectionPacketId.ServerInfo, info);
        if (info.ConnectionResult == ServerConnectionResult.Accepted) {
            if (info.WaitingForBoss) {
                SetSendingPacketData(ClientConnectionPacketId.WaitingForBoss, new EmptyData());
            }
            SetSendingPacketData(ClientConnectionPacketId.RoomTargets, new EmptyData());
            SetSendingPacketData(ClientConnectionPacketId.AuthoritativeHostSaves, new EmptyData());
        }
    }

    public override bool ReadPacket(Packet packet) {
        if (!base.ReadPacket(packet)) return false;
        var data = NormalPacketData;
        if (packet.RemainingBytes != 0 || !data.TryGetValue(ClientConnectionPacketId.ServerInfo, out var raw)) {
            DiscardPayload();
            return false;
        }
        ((ServerInfo) raw).WaitingForBoss = data.Remove(ClientConnectionPacketId.WaitingForBoss);
        ((ServerInfo) raw).SupportsRoomTargets = data.Remove(ClientConnectionPacketId.RoomTargets);
        ((ServerInfo) raw).AuthoritativeHostSaves = data.Remove(ClientConnectionPacketId.AuthoritativeHostSaves);
        return true;
    }

    /// <inheritdoc />
    protected override IPacketData InstantiatePacketDataFromId(ClientConnectionPacketId packetId) {
        return packetId switch {
            ClientConnectionPacketId.ServerInfo => new ServerInfo(),
            ClientConnectionPacketId.Reserved1 => throw new System.FormatException("Reserved handshake bit"),
            _ => new EmptyData()
        };
    }
}
