using SSMP.Logging;
using SSMP.Networking.Chunk;
using SSMP.Networking.Packet;
using SSMP.Networking.Packet.Connection;
using SSMP.Networking.Packet.Data;
using SSMP.Util;

namespace SSMP.Networking.Client;

/// <summary>
/// Client-side manager for handling connection-phase traffic.
/// </summary>
internal class ClientConnectionManager : ConnectionManager {
    /// <summary>
    /// The client-side chunk sender used to handle sending chunks.
    /// </summary>
    private readonly ChunkSender _chunkSender;

    /// <summary>
    /// The client-side chunk received used to receive chunks.
    /// </summary>
    private readonly ChunkReceiver _chunkReceiver;

    public ClientConnectionManager(
        PacketManager packetManager,
        ChunkSender chunkSender,
        ChunkReceiver chunkReceiver
    ) : base(packetManager) {
        _chunkSender = chunkSender;
        _chunkReceiver = chunkReceiver;

        _chunkReceiver.ChunkReceivedEvent += OnChunkReceived;
    }

    /// <summary>
    /// Start establishing the connection to the server with the given information.
    /// </summary>
    /// <param name="username">The username of the player.</param>
    /// <param name="authKey">The authentication key of the player.</param>
    public void StartConnection(string username, string authKey) {
        var connectionPacket = new ServerConnectionPacket();

        connectionPacket.SetSendingPacketData(
            ServerConnectionPacketId.ClientInfo, new ClientInfo {
                Username = username,
                AuthKey = authKey,
                HandshakeVersion = ModVersion.HandshakeVersion
            }
        );

        // Create the raw packet from the connection packet
        var packet = new Packet.Packet();
        connectionPacket.CreatePacket(packet);

        // All transports use ChunkSender for connection packets.
        _chunkSender.EnqueuePacket(packet);
    }

    /// <summary>
    /// Callback method for when a new connection-phase chunk is received from the server.
    /// </summary>
    /// <param name="packet">The raw packet that contains the data from the chunk.</param>
    private void OnChunkReceived(Packet.Packet packet) {
        // Create the connection packet instance and try to read it
        var connectionPacket = new ClientConnectionPacket();
        if (!connectionPacket.ReadPacket(packet)) {
            Logger.Debug("Received malformed connection packet chunk from server");
            return;
        }

        PacketManager.HandleClientConnectionPacket(connectionPacket);
    }
}
