using SSMP.Networking.Packet.Data;

namespace SSMP.Networking.Packet.Update;

/// <summary>
/// Specialization of the update packet for client to server communication.
/// </summary>
internal class ServerUpdatePacket : UpdatePacket<ServerUpdatePacketId> {
    internal override (ServerUpdatePacketId Player, ServerUpdatePacketId Save, ServerUpdatePacketId Hit) DirectUpdateIds =>
        (ServerUpdatePacketId.PlayerUpdate, ServerUpdatePacketId.CoopSaveUpdate, ServerUpdatePacketId.CoopHitUpdate);

    protected override bool IsConnectionData(ServerUpdatePacketId id) => id is
        ServerUpdatePacketId.Chat or
        ServerUpdatePacketId.Slice or
        ServerUpdatePacketId.SliceAck or
        ServerUpdatePacketId.PlayerDisconnect or
        ServerUpdatePacketId.PlayerSetting or
        ServerUpdatePacketId.RoomPauseRequest;

    /// <inheritdoc />
    protected override IPacketData InstantiatePacketDataFromId(ServerUpdatePacketId packetId) {
        switch (packetId) {
            case ServerUpdatePacketId.Chat:
                return new PacketDataCollection<ChatMessage>();
            case ServerUpdatePacketId.Slice:
                return new SliceData();
            case ServerUpdatePacketId.SliceAck:
                return new SliceAckData();
            case ServerUpdatePacketId.PlayerUpdate:
                return new PlayerUpdate();
            case ServerUpdatePacketId.PlayerMapUpdate:
                return new PlayerMapUpdate();
            case ServerUpdatePacketId.PlayerEnterScene:
                return new ServerPlayerEnterScene();
            case ServerUpdatePacketId.PlayerLeaveScene:
                return new ServerPlayerLeaveScene();
            case ServerUpdatePacketId.SemiPersistentReset:
                return new ReliableEmptyData();
            case ServerUpdatePacketId.Reserved11:
            case ServerUpdatePacketId.Reserved13:
                throw new System.FormatException("Reserved client-to-server update ID");
            case ServerUpdatePacketId.PlayerSetting:
                return new ServerPlayerSettingUpdate();
            case ServerUpdatePacketId.BattleSceneUpdate:
                return new PacketDataCollection<BattleSceneUpdate>();
            case ServerUpdatePacketId.BossRoomUpdate:
                return new PacketDataCollection<BossRoomUpdate>();
            case ServerUpdatePacketId.CoopSaveUpdate:
                return new CoopSaveUpdateCollection();
            case ServerUpdatePacketId.CoopHitUpdate:
                return new PacketDataCollection<CoopHitUpdate>();
            case ServerUpdatePacketId.CoopCheckUpdate:
                return new PacketDataCollection<CoopCheckUpdate>();
            case ServerUpdatePacketId.RoomPauseRequest:
                return new RoomPauseRequest();
            default:
                return new EmptyData();
        }
    }
}
