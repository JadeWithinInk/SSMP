namespace SSMP.Networking.Packet.Connection;

/// <summary>
/// Enumeration of packet IDs for connection-phase packets for server-to-client communication.
/// </summary>
internal enum ClientConnectionPacketId {
    /// <summary>
    /// Information about the server meant for the client detailing whether the connection was accepted.
    /// </summary>
    ServerInfo = 0,

    Reserved1 = 1,

    // A presence bit with no payload, so older readers can skip it.
    RoomTargets = 2,
    AuthoritativeHostSaves = 3,
    WaitingForBoss = 4,
}
