using SSMP.Internals;

namespace SSMP.Networking.Packet.Data;

/// <summary>
/// Packet data for client-bound player setting update.
/// </summary>
internal class ClientPlayerSettingUpdate : GenericClientData {
    /// <summary>
    /// The encoded cloak colour, empty for the game's own look.
    /// </summary>
    public string Skin { get; set; } = "";

    /// <summary>
    /// The type of crest the player is using.
    /// </summary>
    public CrestType CrestType { get; set; }

    /// <summary>
    /// How many changes of the player's settings the server had told of when it sent this. Each update says all of
    /// them, and a game takes in none older than the last one it took in for that player.
    /// </summary>
    public ushort Version { get; set; }

    public ClientPlayerSettingUpdate() {
        IsReliable = true;
        DropReliableDataIfNewerExists = false;
    }

    /// <inheritdoc />
    public override void WriteData(IPacket packet) {
        base.WriteData(packet);
        packet.Write(Version);
        packet.Write(Skin);
        packet.Write((byte) CrestType);
    }

    /// <inheritdoc />
    public override void ReadData(IPacket packet) {
        base.ReadData(packet);
        Version = packet.ReadUShort();
        Skin = packet.ReadString();
        CrestType = (CrestType) packet.ReadByte();
    }
}

/// <summary>
/// Packet data for server-bound player setting update.
/// </summary>
internal class ServerPlayerSettingUpdate : IPacketData {
    /// <inheritdoc />
    public bool IsReliable => true;

    /// <summary>
    /// Each update says all of the player's settings, so a lost one need not come again with a newer one.
    /// </summary>
    public bool DropReliableDataIfNewerExists => true;

    /// <summary>
    /// The encoded cloak colour, empty for the game's own look.
    /// </summary>
    public string Skin { get; set; } = "";

    /// <summary>
    /// The type of crest the player is using.
    /// </summary>
    public CrestType? CrestType { get; set; }

    /// <summary>
    /// How many updates of the player's settings their game had sent when it sent this.
    /// </summary>
    public ushort Version { get; set; }

    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        packet.Write(Version);
        packet.Write(Skin);
        packet.Write(CrestType.HasValue);
        if (CrestType.HasValue) {
            packet.Write((byte) CrestType.Value);
        }
    }

    /// <inheritdoc />
    public void ReadData(IPacket packet) {
        Version = packet.ReadUShort();
        Skin = packet.ReadString();
        CrestType = packet.ReadBool() ? (CrestType) packet.ReadByte() : null;
    }
}
