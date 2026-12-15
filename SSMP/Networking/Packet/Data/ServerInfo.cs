using System;
using System.Collections.Generic;
using SSMP.Util;
using SSMP.Internals;

namespace SSMP.Networking.Packet.Data;

/// <summary>
/// Packet data for the server info data.
/// </summary>
internal class ServerInfo : IPacketData {
    /// <inheritdoc />
    public bool IsReliable => false;

    /// <inheritdoc />
    public bool DropReliableDataIfNewerExists => false;

    /// <summary>
    /// The result of the connection, whether it was accepted.
    /// </summary>
    public ServerConnectionResult ConnectionResult { get; set; } = ServerConnectionResult.RejectedOther;

    internal bool WaitingForBoss { get; set; }
    internal bool SupportsRoomTargets { get; set; }
    internal bool AuthoritativeHostSaves { get; set; }

    /// <summary>
    /// The message detailing why the connection was rejected if it was.
    /// </summary>
    public string ConnectionRejectedMessage { get; set; } = null!;

    internal string HandshakeVersion { get; set; } = ModVersion.HandshakeVersion;

    /// <summary>
    /// The server settings for the server. Packaged as a <see cref="Data.ServerSettingsUpdate"/> to allow serialization
    /// to packet data.
    /// </summary>
    public ServerSettingsUpdate ServerSettingsUpdate { get; set; } = null!;

    /// <summary>
    /// List of ID, username pairs for each connected client.
    /// </summary>
    public List<PlayerInfo> PlayerInfos { get; set; } = null!;

    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        packet.Write((byte) ConnectionResult);

        if (ConnectionResult == ServerConnectionResult.Accepted) {
            packet.Write(HandshakeVersion);
            ServerSettingsUpdate.WriteData(packet);

            packet.Write((ushort) PlayerInfos.Count);

            foreach (var playerInfo in PlayerInfos) {
                playerInfo.WriteData(packet);
            }

            return;
        }

        packet.Write(ConnectionRejectedMessage);
    }

    public void ReadData(IPacket packet) {
        var result = packet.ReadByte();
        ConnectionResult = ServerConnectionResult.RejectedOther;
        if (result is 0 or 1) {
            Handshake.SkipIncompatibleBody(packet);
            ConnectionRejectedMessage = ModVersion.LegacyHost;
            return;
        }
        if (result == (byte) ServerConnectionResult.RejectedOther) {
            ConnectionRejectedMessage = packet.ReadString();
            return;
        }
        if (result != (byte) ServerConnectionResult.Accepted) throw new FormatException("Unknown connection result");
        HandshakeVersion = Handshake.ReadVersion(packet);
        if (HandshakeVersion != ModVersion.HandshakeVersion) {
            Handshake.SkipIncompatibleBody(packet);
            ConnectionRejectedMessage = ModVersion.RejectionForJoining(ModVersion.HandshakeVersion, HandshakeVersion);
            return;
        }
        ServerSettingsUpdate = new ServerSettingsUpdate();
        ServerSettingsUpdate.ReadData(packet);
        var length = packet.ReadUShort();
        PlayerInfos = [];
        for (var i = 0; i < length; i++) {
            PlayerInfos.Add(PlayerInfo.ReadData(packet));
        }
        ConnectionResult = ServerConnectionResult.Accepted;
    }

    /// <summary>
    /// Class for player info that is used in the server info sent to the player.
    /// </summary>
    public class PlayerInfo {
        /// <summary>
        /// The ID of the player.
        /// </summary>
        public required ushort Id { get; init; }
        /// <summary>
        /// The username of the player.
        /// </summary>
        public required string Username { get; init; }
        /// <summary>
        /// The encoded cloak colour, empty for the game's own look.
        /// </summary>
        public required string Skin { get; init; }
        /// <summary>
        /// The current crest type of the player.
        /// </summary>
        public required CrestType CrestType { get; init; }
        /// <summary>
        /// The key that identifies the player for two-player saves, a hash of their authentication key.
        /// </summary>
        public required string SaveKey { get; init; }
        /// <summary>
        /// The room the player is in, or empty while they are in none.
        /// </summary>
        public required string Room { get; init; }

        /// <inheritdoc cref="IPacketData.WriteData" />
        public void WriteData(IPacket packet) {
            packet.Write(Id);
            packet.Write(Username);
            packet.Write(Skin);
            packet.Write((byte) CrestType);
            packet.Write(SaveKey);
            packet.Write(Room);
        }

        /// <summary>
        /// Read the data from the given packet into a new instance of <see cref="PlayerInfo"/>.
        /// </summary>
        /// <param name="packet">The packet to read from.</param>
        /// <returns>A new instance of <see cref="PlayerInfo"/>.</returns>
        public static PlayerInfo ReadData(IPacket packet) {
            return new PlayerInfo {
                Id = packet.ReadUShort(),
                Username = packet.ReadString(),
                Skin = packet.ReadString(),
                CrestType = (CrestType) packet.ReadByte(),
                SaveKey = packet.ReadString(),
                Room = packet.ReadString()
            };
        }
    }
}
