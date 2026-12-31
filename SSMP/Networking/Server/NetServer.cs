using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading;
using SSMP.Logging;
using SSMP.Networking.Packet;
using SSMP.Networking.Packet.Connection;
using SSMP.Networking.Packet.Data;
using SSMP.Networking.Packet.Update;
using SSMP.Networking.Transport.Common;
using SSMP.Networking.Transport.SteamRelay;

namespace SSMP.Networking.Server;

/// <summary>
/// Server that manages connection with clients.
/// </summary>
internal class NetServer {
    /// <summary>
    /// The time to throttle a client after they were rejected connection in milliseconds.
    /// </summary>
    private const int ThrottleTime = 2500;

    /// <summary>
    /// The packet manager instance.
    /// </summary>
    private readonly PacketManager _packetManager;

    /// <summary>
    /// Underlying encrypted transport server instance.
    /// </summary>
    private IEncryptedTransportServer? _transportServer;

    /// <summary>
    /// Dictionary mapping client IDs to net server clients.
    /// </summary>
    private readonly ConcurrentDictionary<ushort, NetServerClient> _clientsById;

    /// <summary>
    /// Dictionary for throttling clients by their endpoint.
    /// Maps endpoint to a stopwatch tracking their last connection attempt.
    /// Steam clients (which return null ThrottleKey) are not throttled.
    /// </summary>
    private readonly ConcurrentDictionary<IPEndPoint, Stopwatch> _throttledClients;

    private Receiver? _receiver;

    /// <summary>
    /// Wait handle for inter-thread signaling when new data is ready to be processed.
    /// </summary>
    private readonly AutoResetEvent _processingWaitHandle;

    /// <summary>
    /// The bytes of each connection that did not complete a packet yet, kept apart per connection.
    ///
    /// This cannot be one buffer for the whole server. The queue below carries the data of every player mixed
    /// together, and reassembly glues whatever arrives next onto whatever is held here, so a shared buffer glued one
    /// player's half-finished packet onto the next player's packet and lost the framing of the stream for good. The
    /// symptom is "Invalid packet length read: 0", after which that connection receives nothing more and times out
    /// five seconds later. Only a packet above the MTU is ever split, so this stayed hidden until two players
    /// exchanged one - which is what the world progress of a two-player save is.
    ///
    /// Keyed by the transport client itself, not by its identifier: a player who reconnects gets a new transport
    /// client, and must start from an empty buffer rather than inherit the bytes of the session that died.
    /// </summary>
    private readonly ConcurrentDictionary<IEncryptedTransportClient, LeftoverBuffer> _leftoverByClient = new();

    /// <summary>
    /// The leftover bytes of a single connection, in a class because a dictionary value cannot be passed by
    /// reference.
    /// </summary>
    private sealed class LeftoverBuffer {
        public byte[]? Data;
    }

    /// <summary>
    /// Cancellation token source for all threads of the server.
    /// </summary>
    private CancellationTokenSource? _taskTokenSource;

    /// <summary>
    /// Processing thread for handling received data.
    /// </summary>
    private Thread? _processingThread;

    /// <summary>
    /// Event that is called when a client times out.
    /// </summary>
    public event Action<NetServerClient>? ClientTimeoutEvent;

    /// <summary>
    /// Event that is called when something arrives from a client after a stretch in which nothing did, with the ID of
    /// the client.
    /// </summary>
    public event Action<ushort>? ClientReceiveResumedEvent;

    /// <summary>
    /// Event that is called once in a stretch in which nothing arrives from a client whose link has carried things, as
    /// the link to it is being made anew, with the ID of the client (UpdateManager.LinkStalled).
    /// </summary>
    public event Action<ushort>? ClientLinkStalledEvent;

    /// <summary>
    /// Event that is called once the link to a client other than the host's own game has been held up either way for a
    /// moment, with the ID of the client and how long it has been, in seconds (UpdateManager.LinkHeldUp).
    /// </summary>
    public event Action<ushort, double>? ClientLinkHeldUpEvent;

    /// <summary>
    /// Event that is called once a hold-up told of by <see cref="ClientLinkHeldUpEvent"/> is over, with the ID of the
    /// client and how long it lasted, in seconds (UpdateManager.LinkFreed).
    /// </summary>
    public event Action<ushort, double>? ClientLinkFreedEvent;

    /// <summary>
    /// Event that is called when the server shuts down.
    /// </summary>
    public event Action? ShutdownEvent;

    /// <summary>
    /// Event that is called when a new client wants to connect.
    /// </summary>
    public event Action<NetServerClient, ClientInfo, ServerInfo>? ConnectionRequestEvent;
    internal event Action<ushort>? WaitingClientReady;
    internal event Action<ushort>? WaitingClientLeft;

    /// <inheritdoc />
    public bool IsStarted { get; private set; }

    public NetServer(
        PacketManager packetManager
    ) {
        _packetManager = packetManager;

        _clientsById = new ConcurrentDictionary<ushort, NetServerClient>();
        _throttledClients = new ConcurrentDictionary<IPEndPoint, Stopwatch>();

        _processingWaitHandle = new AutoResetEvent(false);
    }

    /// <summary>
    /// Starts the server on the given port.
    /// </summary>
    /// <param name="port">The networking port.</param>
    /// <param name="transportServer">The transport server to use.</param>
    public void Start(int port, IEncryptedTransportServer transportServer) {
        if (transportServer == null) {
            throw new ArgumentNullException(nameof(transportServer));
        }

        if (IsStarted) {
            Stop();
        }

        Logger.Info($"Starting NetServer on port {port}");

        _packetManager.RegisterServerConnectionPacketHandler<ClientInfo>(
            ServerConnectionPacketId.ClientInfo,
            OnClientInfoReceived
        );

        IsStarted = true;
        LinkWatch.Hosting = true;

        _taskTokenSource = new CancellationTokenSource();
        var token = _taskTokenSource.Token;
        var receiver = _receiver = new Receiver(_processingWaitHandle, token);
        _transportServer = transportServer;
        try {
            transportServer.ClientConnectedEvent += receiver.OnClientConnected;
            transportServer.Start(port);

            _processingThread = new Thread(() => StartProcessing(receiver, token)) { IsBackground = true };
            _processingThread.Start();
        } catch {
            try {
                StopInternal();
            } catch (Exception e) {
                Logger.Warn($"Error cleaning up failed server startup: {e.Message}");
            }
            throw;
        }
    }

    private sealed class Receiver(AutoResetEvent ready, CancellationToken token) {
        internal readonly ConcurrentQueue<ReceivedData> Pending = new();

        internal void OnClientConnected(IEncryptedTransportClient transportClient) {
            transportClient.DataReceivedEvent += (buffer, length) => {
                if (token.IsCancellationRequested) return;
                Pending.Enqueue(new ReceivedData {
                    TransportClient = transportClient,
                    Buffer = buffer,
                    NumReceived = length
                });
                ready.Set();
            };
        }
    }

    /// <summary>
    /// Starts processing queued network data.
    /// </summary>
    private void StartProcessing(Receiver receiver, CancellationToken token) {
        WaitHandle[] waitHandles = [_processingWaitHandle, token.WaitHandle];
        var connections = new ConditionalWeakTable<IEncryptedTransportClient, NetServerClient>();

        while (!token.IsCancellationRequested) {
            WaitHandle.WaitAny(waitHandles);

            // Process all available items in one go
            while (receiver.Pending.TryDequeue(out var receivedData)) {
                if (token.IsCancellationRequested) break;

                var transportClient = receivedData.TransportClient;

                if (connections.TryGetValue(transportClient, out var client)) {
                    if (!IsCurrent(client)) continue;
                } else {
                    // Extract throttle key for throttling
                    var throttleKey = transportClient.EndPoint;

                    if (throttleKey != null && _throttledClients.TryGetValue(throttleKey, out var clientStopwatch)) {
                        if (clientStopwatch.ElapsedMilliseconds < ThrottleTime) {
                            // Reset stopwatch and ignore packets so the client times out
                            clientStopwatch.Restart();
                            continue;
                        }

                        // Stopwatch exceeds max throttle time so we remove the client from the dict
                        _throttledClients.TryRemove(throttleKey, out _);
                    }

                    Logger.Info(
                        $"Received packet from unknown client: {transportClient.ToDisplayString()}, creating new client"
                    );

                    // We didn't find a client with the given identifier, so we assume it is a new client
                    // that wants to connect
                    client = CreateNewClient(transportClient);
                    connections.Add(transportClient, client);
                }

                var leftover = _leftoverByClient.GetOrAdd(transportClient, _ => new LeftoverBuffer());
                var packets = PacketManager.HandleReceivedData(
                    receivedData.Buffer,
                    receivedData.NumReceived,
                    ref leftover.Data
                );

                HandleClientPackets(client, packets);
            }
        }
    }

    /// <summary>
    /// Create a new client and start sending UDP updates and registering the timeout event.
    /// </summary>
    /// <param name="transportClient">The transport client to create the client from.</param>
    /// <returns>A new net server client instance.</returns>
    private NetServerClient CreateNewClient(IEncryptedTransportClient transportClient) {
        var netServerClient = new NetServerClient(transportClient, _packetManager);

        netServerClient.ChunkSender.Start();

        netServerClient.ConnectionManager.ConnectionRequestEvent += OnConnectionRequest;
        netServerClient.ConnectionManager.ConnectionTimeoutEvent += () => HandleClientTimeout(netServerClient);
        netServerClient.ConnectionManager.StartAcceptingConnection();

        netServerClient.UpdateManager.TimeoutEvent += () => HandleClientTimeout(netServerClient);
        netServerClient.UpdateManager.ReceiveResumed += _ => {
            if (netServerClient.IsRegistered) {
                ClientReceiveResumedEvent?.Invoke(netServerClient.Id);
            }
        };
        netServerClient.UpdateManager.LinkStalled += () => {
            if (netServerClient.IsRegistered) {
                ClientLinkStalledEvent?.Invoke(netServerClient.Id);
            }
        };

        // The host's own game never leaves the machine
        if (!transportClient.IsLocal) {
            netServerClient.UpdateManager.LinkHeldUp += held => {
                if (netServerClient.IsRegistered) {
                    ClientLinkHeldUpEvent?.Invoke(netServerClient.Id, held);
                }
            };
            netServerClient.UpdateManager.LinkFreed += heldFor => {
                if (netServerClient.IsRegistered) {
                    ClientLinkFreedEvent?.Invoke(netServerClient.Id, heldFor);
                }
            };
        }
        netServerClient.UpdateManager.StartUpdates();

        // Only add to _clientsById dictionary
        _clientsById.TryAdd(netServerClient.Id, netServerClient);

        return netServerClient;
    }

    /// <summary>
    /// Handles the event when a client times out. Disconnects the UDP client and cleans up any references
    /// to the client.
    /// </summary>
    /// <param name="client">The client that timed out.</param>
    private void HandleClientTimeout(NetServerClient client) {
        var transport = _transportServer;
        if (!DetachClient(client)) return;
        var id = client.Id;

        try {
            ClientTimeoutEvent?.Invoke(client);
        } finally {
            CloseClient(client, transport);
        }

        Logger.Info($"Client {id} timed out");
    }

    /// <summary>
    /// Handle a list of packets from a registered client.
    /// </summary>
    /// <param name="client">The registered client.</param>
    /// <param name="packets">The list of packets to handle.</param>
    private void HandleClientPackets(NetServerClient client, List<Packet.Packet> packets) {
        var id = client.Id;

        foreach (var packet in packets) {
            // Connection-phase packets are handled via ChunkReceiver, not here.
            // All packets here should therefore be ServerUpdatePackets.
            var serverUpdatePacket = new ServerUpdatePacket();
            if (serverUpdatePacket.ReadPacket(packet)) {
                // Route all transports through UpdateManager for sequence/ACK tracking
                // UpdateManager will skip UDP-specific logic for Steam transports
                client.UpdateManager.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(serverUpdatePacket);
            } else if (client.IsRegistered) {
                // Taken in by its number where packets with reliable data are numbered, so that what came after it
                // does not wait for it
                if (!client.UpdateManager.TakesInUnreadable(serverUpdatePacket)) {
                    continue;
                }
            } else {
                Logger.Debug($"Received malformed packet from client: {client.TransportClient.ToDisplayString()}");

                var throttleKey = client.TransportClient.EndPoint;
                if (throttleKey != null) {
                    _throttledClients[throttleKey] = Stopwatch.StartNew();
                }

                continue;
            }

            // In the order the player sent them, each one once: a packet with reliable data that arrived before one
            // sent earlier waits for it (UpdateManager.TakeInOrder)
            foreach (var inOrder in client.UpdateManager.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(
                         serverUpdatePacket
                     )) {
                var packetData = inOrder.GetPacketData();
                if (packetData.Remove(ServerUpdatePacketId.Slice, out var sliceDataRaw)) {
                    client.ChunkReceiver.ProcessReceivedData((SliceData) sliceDataRaw);
                }

                if (packetData.Remove(ServerUpdatePacketId.SliceAck, out var sliceAckData)) {
                    client.ChunkSender.ProcessReceivedData((SliceAckData) sliceAckData);
                }

                if (client.WaitingForBoss) {
                    if (packetData.ContainsKey(ServerUpdatePacketId.PlayerDisconnect)) {
                        WaitingClientLeft?.Invoke(id);
                    } else if (packetData.GetValueOrDefault(ServerUpdatePacketId.BossRoomUpdate) is
                               PacketDataCollection<BossRoomUpdate> updates &&
                               updates.DataInstances.Exists(update => update is BossRoomUpdate { Kind: BossRoomUpdateKind.LobbyReady })) {
                        WaitingClientReady?.Invoke(id);
                    }
                    continue;
                }
                if (client.IsRegistered) {
                    // Counted for the smoothing of positions in the game that hosts: what the other players send
                    // comes to it here, while the packets from this server on to that game never stop
                    if (!client.TransportClient.IsLocal) {
                        LinkWatch.TookInFromOtherPlayer();
                    }

                    DispatchUpdate(client, inOrder);
                }
            }
        }
    }

    /// <summary>
    /// Callback method for when a connection request is received.
    /// </summary>
    /// <param name="clientId">The ID of the client.</param>
    /// <param name="clientInfo">The client info instance containing details about the client.</param>
    /// <param name="serverInfo">The server info instance that should be modified to reflect whether the client's
    /// connection is accepted or not.</param>
    private void OnConnectionRequest(ushort clientId, ClientInfo clientInfo, ServerInfo serverInfo) {
        if (!_clientsById.TryGetValue(clientId, out var client)) {
            Logger.Error($"Connection request for client without known ID: {clientId}");
            serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
            serverInfo.ConnectionRejectedMessage = "Unknown client";

            return;
        }

        // Invoke the connection request event ourselves first, then check the result
        ConnectionRequestEvent?.Invoke(client, clientInfo, serverInfo);
        if (!IsCurrent(client)) return;

        if (serverInfo.ConnectionResult == ServerConnectionResult.Accepted) {
            Logger.Debug(
                $"Connection request for client ID {clientId} was accepted, finishing connection sends, then registering client"
            );

            client.ConnectionManager.FinishConnection(() => {
                if (!IsCurrent(client)) return;
                Logger.Debug("Connection has finished sending data, registering client");

                client.IsRegistered = true;
                client.UpdateManager.MarkAccepted();
                client.ConnectionManager.StopAcceptingConnection();
                if (client.TransportClient is SteamRelayTransportClient relay) {
                    relay.AllowDirect(client.UpdateManager.ReplayUnacknowledgedOnNextAck);
                }
            });
        } else {
            // Connection rejected - stop accepting new connection attempts immediately
            // FinishConnection and throttling will be handled in OnClientInfoReceived after
            // ServerInfo has been sent
            client.ConnectionManager.StopAcceptingConnection();
        }
    }

    /// <summary>
    /// Callback method for when client info is received in a connection packet.
    /// </summary>
    /// <param name="clientId">The ID of the client that sent the client info.</param>
    /// <param name="clientInfo">The client info instance.</param>
    private void OnClientInfoReceived(ushort clientId, ClientInfo clientInfo) {
        if (!_clientsById.TryGetValue(clientId, out var client)) {
            Logger.Error($"ClientInfo received from client without known ID: {clientId}");
            return;
        }

        if (client.IsRegistered || client.WaitingForBoss) return;

        // ProcessClientInfo will invoke OnConnectionRequest which populates the serverInfo,
        // and then send the ServerInfo packet to the client
        ServerInfo serverInfo;
        try {
            serverInfo = client.ConnectionManager.ProcessClientInfo(clientInfo);
        } catch (ObjectDisposedException) when (!IsCurrent(client)) {
            return;
        }
        if (!IsCurrent(client)) return;

        // If connection was rejected, we need to finish sending the rejection message
        // and then disconnect + throttle the client
        if (serverInfo.ConnectionResult != ServerConnectionResult.Accepted) {
            // The rejection message has now been enqueued (by ProcessClientInfo -> SendServerInfo)
            // Wait for it to finish sending, then disconnect and throttle
            var transport = _transportServer;
            client.ConnectionManager.FinishConnection(() => {
                if (!DetachClient(client)) return;
                CloseClient(client, transport);
                var throttleKey = client.TransportClient.EndPoint;
                if (throttleKey != null) {
                    _throttledClients[throttleKey] = Stopwatch.StartNew();
                }
            });
        }
    }

    /// <summary>
    /// Stops the server and cleans up everything.
    /// </summary>
    public void Stop() {
        if (!IsStarted) {
            return;
        }

        Logger.Info("Stopping NetServer");

        StopInternal();
        ShutdownEvent?.Invoke();
    }

    private void StopInternal() {
        IsStarted = false;
        LinkWatch.Hosting = false;

        // Request cancellation for the processing thread
        _taskTokenSource?.Cancel();

        // Wait for processing thread to exit gracefully (with timeout)
        if (_processingThread is { IsAlive: true }) {
            if (!_processingThread.Join(1000)) {
                // TODO: Stop currently falls back to best-effort teardown after the join timeout.
                // TODO: Revisit shutdown sequencing so processing cannot observe partially torn-down state.
                Logger.Warn("Processing thread did not exit within timeout");
            }
        }
        _processingThread = null;

        // Dispose and clear task token source
        _taskTokenSource?.Dispose();
        _taskTokenSource = null;

        // Clear leftover data
        _leftoverByClient.Clear();

        // Deregister the client info handler to prevent leaks when restarting the server
        _packetManager.DeregisterServerConnectionPacketHandler(ServerConnectionPacketId.ClientInfo);

        // Clean up existing clients
        foreach (var client in _clientsById.Values) {
            client.Dispose();
        }

        _clientsById.Clear();

        // Stop transport AFTER disconnecting clients to ensure we can send disconnect packets
        var transport = _transportServer;
        _transportServer = null;
        if (transport != null && _receiver != null) {
            transport.ClientConnectedEvent -= _receiver.OnClientConnected;
        }
        _receiver?.Pending.Clear();
        _receiver = null;
        transport?.Stop();

        // Reset client IDs so the next session starts from 0
        NetServerClient.ResetIds();

        // Clean up throttled clients
        _throttledClients.Clear();
    }

    /// <summary>
    /// Callback method for when a client disconnects from the server.
    /// </summary>
    /// <param name="id">The ID of the client.</param>
    /// <param name="connectionToken">The connection that started leaving, if known.</param>
    public bool OnClientDisconnect(ushort id, object? connectionToken = null) {
        var transport = _transportServer;
        if (!_clientsById.TryGetValue(id, out var client)) {
            if (connectionToken == null) Logger.Warn($"Handling disconnect from ID {id}, but there's no matching client");
            return false;
        }

        if (connectionToken != null && client.ConnectionToken != connectionToken) return false;
        if (!DetachClient(client)) return false;
        CloseClient(client, transport);
        Logger.Info($"Client {id} disconnected");
        return true;
    }

    internal bool IsCurrent(NetServerClient client) =>
        _clientsById.TryGetValue(client.Id, out var current) && current == client;

    private bool DetachClient(NetServerClient client) =>
        ((ICollection<KeyValuePair<ushort, NetServerClient>>) _clientsById).Remove(new(client.Id, client));

    private void CloseClient(NetServerClient client, IEncryptedTransportServer? transport) {
        client.Dispose();
        if (transport == _transportServer) transport?.DisconnectClient(client.TransportClient);
        _leftoverByClient.TryRemove(client.TransportClient, out _);
    }

    /// <summary>
    /// Get the update manager for the client with the given ID.
    /// </summary>
    /// <param name="id">The ID of the client.</param>
    /// <returns>The update manager for the client, or null if there does not exist a client with the
    /// given ID.</returns>
    public ServerUpdateManager? GetUpdateManagerForClient(ushort id) {
        if (!_clientsById.TryGetValue(id, out var netServerClient)) {
            return null;
        }

        return netServerClient.WaitingForBoss ? null : netServerClient.UpdateManager;
    }

    /// <summary>
    /// The largest share of the packets that one of the clients sent over the last few seconds that did not arrive here
    /// (see UpdateManager.LossShare), for the ping display of the player whose server this is.
    /// </summary>
    public float WorstLossShare() {
        var worst = 0f;
        foreach (var pair in _clientsById) {
            worst = System.Math.Max(worst, pair.Value.UpdateManager.LossShare);
        }

        return worst;
    }

    /// <summary>
    /// Execute a given action for the update manager of all connected clients.
    /// </summary>
    /// <param name="dataAction">The action to execute with each update manager.</param>
    public void SetDataForAllClients(Action<ServerUpdateManager> dataAction) {
        foreach (var netServerClient in _clientsById.Values) {
            if (!netServerClient.WaitingForBoss) {
                dataAction(netServerClient.UpdateManager);
            }
        }
    }

    internal object UpdateDispatchLock { get; } = new();

    internal void DispatchUpdate(NetServerClient client, ServerUpdatePacket packet) {
        lock (UpdateDispatchLock) {
            if (IsCurrent(client)) {
                _packetManager.HandleServerUpdatePacket(client.Id, packet, client.UpdateManager.QuickEpoch);
            }
        }
    }

    internal void BeginQuickEpoch(ulong epoch, IEnumerable<ushort> players, Action<ushort> resetPlayer) {
        lock (UpdateDispatchLock) {
            foreach (var id in players) {
                var manager = GetUpdateManagerForClient(id);
                if (manager == null || manager.QuickEpoch.Value == epoch) continue;
                manager.BeginQuickEpoch(epoch);
                resetPlayer(id);
            }
        }
    }

}

/// <summary>
/// Data class for storing received data from a given IP end-point.
/// </summary>
internal class ReceivedData {
    /// <summary>
    /// The transport client that sent this data.
    /// </summary>
    public required IEncryptedTransportClient TransportClient { get; init; }

    /// <summary>
    /// Byte array of the buffer containing received data.
    /// </summary>
    public required byte[] Buffer { get; init; }

    /// <summary>
    /// The number of bytes in the buffer that were received. The rest of the buffer is empty.
    /// </summary>
    public int NumReceived { get; init; }
}
