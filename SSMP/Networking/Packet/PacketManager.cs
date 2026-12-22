using System;
using System.Collections.Generic;
using System.Linq;
using SSMP.Logging;
using SSMP.Networking.Packet.Connection;
using SSMP.Networking.Packet.Data;
using SSMP.Networking.Packet.Update;

namespace SSMP.Networking.Packet;

/// <summary>
/// Delegate for client packet handlers.
/// </summary>
internal delegate void ClientPacketHandler(IPacketData packet);

/// <summary>
/// Generic client packet handler delegate that has a IPacketData implementation as parameter.
/// </summary>
/// <typeparam name="TPacketData">The type of the packet data that is passed as parameter.</typeparam>
internal delegate void GenericClientPacketHandler<in TPacketData>(TPacketData packet) where TPacketData : IPacketData;

/// <summary>
/// Packet handler that only has the client ID as parameter and does not use the packet data.
/// </summary>
internal delegate void EmptyServerPacketHandler(ushort id);

/// <summary>
/// Packet handler for the server that has the client ID and packet data as parameters.
/// </summary>
internal delegate void ServerPacketHandler(ushort id, IPacketData packet);

/// <summary>
/// Generic server packet handler delegate that has a IPacketData implementation and client ID as parameter.
/// </summary>
/// <typeparam name="TPacketData">The type of the packet data that is passed as parameter.</typeparam>
internal delegate void GenericServerPacketHandler<in TPacketData>(ushort id, TPacketData packet)
    where TPacketData : IPacketData;

/// <summary>
/// Manages packets that are received by the given NetClient.
/// </summary>
internal class PacketManager(IPacketHandlerRegistryDispatcher? clientDispatcher = null) {
    #region Standard Packet Registries

    /// <summary>
    /// Calls a client's handler with the data that arrived, made once (see PacketHandlerRegistry.Execute).
    /// </summary>
    private static readonly Action<ClientPacketHandler, ushort, IPacketData> InvokeClientHandler =
        (handler, _, data) => {
            SceneHandoffTrace.Health("client-dispatched", data);
            handler(data);
        };

    /// <summary>
    /// Calls a server's handler with the ID of the client that sent the data and the data, made once.
    /// </summary>
    private static readonly Action<ServerPacketHandler, ushort, IPacketData> InvokeServerHandler =
        (handler, clientId, data) => handler(clientId, data);

    private readonly PacketHandlerRegistry<ClientUpdatePacketId, ClientPacketHandler> _clientUpdateRegistry = new(
        "client update", clientDispatcher ?? ClientPacketHandlerRegistryDispatcher.Instance
    );

    private readonly PacketHandlerRegistry<ClientConnectionPacketId, ClientPacketHandler> _clientConnectionRegistry =
        new(
            "client connection", ClientPacketHandlerRegistryDispatcher.Instance
        );

    private readonly PacketHandlerRegistry<ServerUpdatePacketId, ServerPacketHandler> _serverUpdateRegistry = new(
        "server update", ServerPacketHandlerRegistryDispatcher.Instance
    );

    private readonly PacketHandlerRegistry<ServerConnectionPacketId, ServerPacketHandler> _serverConnectionRegistry =
        new(
            "server connection", ServerPacketHandlerRegistryDispatcher.Instance
        );

    #endregion

    #region Packet Unpacking Helper

    /// <summary>
    /// Unpacks a dictionary of packet data and executes the given action for each.
    /// </summary>
    /// <param name="packetDataDict">The dictionary of packet data.</param>
    /// <param name="state">The state passed to each handler invocation.</param>
    /// <param name="handlerAction">The action to execute for each packet data.</param>
    private static void UnpackPacketDataDict<TPacketId, TState>(
        Dictionary<TPacketId, IPacketData> packetDataDict,
        TState state,
        Action<TState, TPacketId, IPacketData> handlerAction
    ) where TPacketId : notnull {
        foreach (var packetDataPair in packetDataDict) {
            var packetId = packetDataPair.Key;
            var packetData = packetDataPair.Value;

            // Check if this is a collection and if so, execute the handler for each instance in it
            if (packetData is RawPacketDataCollection rawPacketDataCollection) {
                foreach (var dataInstance in rawPacketDataCollection.DataInstances) {
                    handlerAction(state, packetId, dataInstance);
                }
            } else {
                handlerAction(state, packetId, packetData);
            }
        }
    }

    internal static void UnpackOrderedUpdates<TPacketId, TState>(
        Dictionary<TPacketId, IPacketData> packetData,
        TPacketId saveId,
        TPacketId hitId,
        bool groupByPlayerId,
        TState state,
        Action<TState, TPacketId, IPacketData> handler
    ) where TPacketId : notnull {
        if (!packetData.ContainsKey(saveId) || !packetData.ContainsKey(hitId)) {
            UnpackPacketDataDict(packetData, state, handler);
            return;
        }

        var items = new List<(TPacketId Id, IPacketData Data)>();
        UnpackPacketDataDict(packetData, items, static (list, id, data) => list.Add((id, data)));

        var places = items.Select((item, index) => (Index: index, Event: item.Data as CoopEvent))
            .Where(place => place.Event != null)
            .GroupBy(place => groupByPlayerId ? place.Event!.PlayerId : 0);
        foreach (var sender in places) {
            var firstOrder = sender.First().Event!.Order;
            var ordered = sender.OrderBy(place => unchecked((int) (place.Event!.Order - firstOrder)))
                .Select(place => items[place.Index])
                .ToArray();
            var i = 0;
            foreach (var place in sender) {
                items[place.Index] = ordered[i++];
            }
        }

        foreach (var (id, data) in items) {
            handler(state, id, data);
        }
    }

    #endregion

    #region Client-related update packet handling

    public void HandleClientUpdatePacket(ClientUpdatePacket packet, QuickEpochFence fence) {
        var packetData = packet.GetPacketData();
        if (packetData.TryGetValue(ClientUpdatePacketId.PlayerEnterScene, out var entryData) &&
            entryData is PacketDataCollection<ClientPlayerEnterScene> entries) {
            foreach (ClientPlayerEnterScene entry in entries.DataInstances) {
                entry.OriginalOrder = packet.ReceivedOrder + entry.OriginalOffset;
            }
        }
        if (packet.ContainsResentData && packetData.TryGetValue(ClientUpdatePacketId.PlayerRoom, out var roomData) &&
            roomData is PacketDataCollection<ClientPlayerRoom> rooms) {
            SceneReentryOrder.OrderRooms(rooms.DataInstances, static room => ((ClientPlayerRoom) room).OriginalOffset);
        }

        UnpackOrderedUpdates(
            packetData,
            ClientUpdatePacketId.CoopSaveUpdate,
            ClientUpdatePacketId.CoopHitUpdate,
            groupByPlayerId: true,
            (Registry: _clientUpdateRegistry, Packet: packet, Fence: fence, Reentries: FindSceneReentries(packetData),
             Departures: packetData.GetValueOrDefault(ClientUpdatePacketId.PlayerLeaveScene) as RawPacketDataCollection),
            static (state, id, data) => {
                if (data is ClientPlayerEnterScene entry &&
                    state.Reentries?.TryGetValue(entry.Id, out var entering) == true && entering.Entry == entry) {
                    return;
                }

                // Which packet it came in, handed to whoever applies it. Positions are what this is for: an older
                // one arriving after a newer one is visible on the screen, as the other player snapping backwards
                // over ground they had already covered.
                if (data is PlayerUpdate playerUpdate) {
                    playerUpdate.ReceivedOrder = state.Packet.ReceivedOrder;
                } else if (data is PlayerMapUpdate icon) {
                    icon.OriginalOrder = state.Packet.ReceivedOrder + icon.OriginalOffset;
                } else if (data is ClientPlayerRoom room) {
                    room.OriginalOrder = state.Packet.ReceivedOrder + room.OriginalOffset;
                } else if (data is IOrderedStateUpdate ordered) {
                    data = state.Packet.LatestOrderedState(id, ordered);
                    if (data is ClientPlayerAlreadyInScene roster) {
                        roster.Departures = state.Departures;
                        foreach (var member in roster.PlayerEnterSceneList) {
                            member.OriginalOrder = roster.OriginalOrder;
                        }
                    }
                }

                var guard = state.Packet.CrossesQuickLoad(id, data) ? null : state.Fence;
                state.Registry.Execute(id, 0, data, InvokeClientHandler, guard, state.Packet.QuickEpoch);
                if (data is ClientPlayerLeaveScene leave && state.Reentries?.TryGetValue(leave.Id, out var reentry) == true &&
                    reentry.Departure == leave) {
                    state.Registry.Execute(
                        ClientUpdatePacketId.PlayerEnterScene, 0, reentry.Entry, InvokeClientHandler,
                        state.Fence, state.Packet.QuickEpoch
                    );
                }
            }
        );
    }

    private static Dictionary<ushort, (ClientPlayerLeaveScene Departure, ClientPlayerEnterScene Entry)>? FindSceneReentries(
        Dictionary<ClientUpdatePacketId, IPacketData> packetData
    ) {
        if (!packetData.TryGetValue(ClientUpdatePacketId.PlayerEnterScene, out var entries) ||
            entries is not RawPacketDataCollection entered ||
            !packetData.TryGetValue(ClientUpdatePacketId.PlayerLeaveScene, out var leaves) ||
            leaves is not RawPacketDataCollection left ||
            !packetData.TryGetValue(ClientUpdatePacketId.PlayerRoom, out var rooms) ||
            rooms is not RawPacketDataCollection currentRooms ||
            entered.DataInstances.Count == 0 || left.DataInstances.Count == 0 || currentRooms.DataInstances.Count == 0) {
            return null;
        }

        if (entered.DataInstances.Count == 1) {
            var entry = (ClientPlayerEnterScene) entered.DataInstances[0];
            var room = currentRooms.DataInstances.FindLast(data => ((ClientPlayerRoom) data).Id == entry.Id)
                as ClientPlayerRoom;
            if (room == null || room.SceneName != entry.SceneName) {
                return null;
            }

            var departure = left.DataInstances.FindLast(data =>
                data is ClientPlayerLeaveScene leave && leave.Id == entry.Id &&
                SceneReentryOrder.EnterFollowsLeave(entry.SceneName, leave.SceneName, room.SceneName)
            ) as ClientPlayerLeaveScene;
            return departure == null ? null : new() { [entry.Id] = (departure, entry) };
        }

        var latest = new Dictionary<ushort, (string Scene, ClientPlayerLeaveScene? Departure)>();
        foreach (ClientPlayerRoom room in currentRooms.DataInstances) {
            latest[room.Id] = (room.SceneName, null);
        }
        foreach (var data in left.DataInstances) {
            if (data is ClientPlayerLeaveScene leave && latest.TryGetValue(leave.Id, out var room) &&
                room.Scene == leave.SceneName) {
                latest[leave.Id] = (room.Scene, leave);
            }
        }

        Dictionary<ushort, (ClientPlayerLeaveScene, ClientPlayerEnterScene)>? reentries = null;
        foreach (ClientPlayerEnterScene entry in entered.DataInstances) {
            if (latest.TryGetValue(entry.Id, out var room) && room.Departure != null && entry.SceneName == room.Scene) {
                (reentries ??= new())[entry.Id] = (room.Departure, entry);
            }
        }
        return reentries;
    }

    private void RegisterClientUpdatePacketHandler(ClientUpdatePacketId packetId, ClientPacketHandler handler) =>
        _clientUpdateRegistry.Register(packetId, handler);

    public void RegisterClientUpdatePacketHandler(ClientUpdatePacketId packetId, Action handler) =>
        RegisterClientUpdatePacketHandler(packetId, _ => handler());

    public void RegisterClientUpdatePacketHandler<T>(
        ClientUpdatePacketId packetId,
        GenericClientPacketHandler<T> handler
    )
        where T : IPacketData => RegisterClientUpdatePacketHandler(packetId, iPacket => handler((T) iPacket));

    public void DeregisterClientUpdatePacketHandler(ClientUpdatePacketId packetId) =>
        _clientUpdateRegistry.Deregister(packetId);

    #endregion

    #region Client-related connection packet handling

    public void HandleClientConnectionPacket(ClientConnectionPacket packet) {
        UnpackPacketDataDict(
            packet.GetPacketData(),
            _clientConnectionRegistry,
            static (registry, id, data) => registry.Execute(id, 0, data, InvokeClientHandler)
        );
    }

    private void RegisterClientConnectionPacketHandler(
        ClientConnectionPacketId packetId,
        ClientPacketHandler handler
    ) =>
        _clientConnectionRegistry.Register(packetId, handler);

    public void RegisterClientConnectionPacketHandler(ClientConnectionPacketId packetId, Action handler) =>
        RegisterClientConnectionPacketHandler(packetId, _ => handler());

    public void RegisterClientConnectionPacketHandler<T>(
        ClientConnectionPacketId packetId,
        GenericClientPacketHandler<T> handler
    )
        where T : IPacketData => RegisterClientConnectionPacketHandler(packetId, iPacket => handler((T) iPacket));

    public void DeregisterClientConnectionPacketHandler(ClientConnectionPacketId packetId) =>
        _clientConnectionRegistry.Deregister(packetId);

    #endregion

    #region Server-related update packet handling

    public void HandleServerUpdatePacket(ushort id, ServerUpdatePacket packet, QuickEpochFence fence) {
        var entries = packet.GetPacketData();
        var movementAfterEntry = entries.ContainsKey(ServerUpdatePacketId.PlayerEnterScene)
            ? entries.GetValueOrDefault(ServerUpdatePacketId.PlayerUpdate) as PlayerUpdate
            : null;
        UnpackOrderedUpdates(
            entries,
            ServerUpdatePacketId.CoopSaveUpdate,
            ServerUpdatePacketId.CoopHitUpdate,
            groupByPlayerId: false,
            (Registry: _serverUpdateRegistry, ClientId: id, Fence: fence, Packet: packet, Movement: movementAfterEntry),
            static (state, packetId, data) => {
                if (data is PlayerUpdate movement) {
                    if (state.Movement != null) return;
                    movement.ReceivedOrder = state.Packet.ReceivedOrder;
                } else if (data is IOrderedStateUpdate ordered) {
                    data = state.Packet.LatestOrderedState(packetId, ordered);
                }

                var guard = state.Packet.CrossesQuickLoad(packetId, data) ? null : state.Fence;
                state.Registry.Execute(
                    packetId, state.ClientId, data, InvokeServerHandler, guard, state.Packet.QuickEpoch
                );
                if (packetId == ServerUpdatePacketId.PlayerEnterScene && state.Movement is { } sameFrame) {
                    sameFrame.ReceivedOrder = state.Packet.ReceivedOrder;
                    state.Registry.Execute(ServerUpdatePacketId.PlayerUpdate, state.ClientId, sameFrame,
                        InvokeServerHandler, state.Fence, state.Packet.QuickEpoch);
                }
            }
        );
    }

    private void RegisterServerUpdatePacketHandler(ServerUpdatePacketId packetId, ServerPacketHandler handler) =>
        _serverUpdateRegistry.Register(packetId, handler);

    public void RegisterServerUpdatePacketHandler(ServerUpdatePacketId packetId, EmptyServerPacketHandler handler) =>
        RegisterServerUpdatePacketHandler(packetId, (id, _) => handler(id));

    public void RegisterServerUpdatePacketHandler<T>(
        ServerUpdatePacketId packetId,
        GenericServerPacketHandler<T> handler
    )
        where T : IPacketData => RegisterServerUpdatePacketHandler(packetId, (id, iPacket) => handler(id, (T) iPacket));

    public void DeregisterServerUpdatePacketHandler(ServerUpdatePacketId packetId) =>
        _serverUpdateRegistry.Deregister(packetId);

    #endregion

    #region Server-related connection packet handling

    public void HandleServerConnectionPacket(ushort id, ServerConnectionPacket packet) {
        UnpackPacketDataDict(
            packet.GetPacketData(),
            (Registry: _serverConnectionRegistry, ClientId: id),
            static (state, packetId, data) => state.Registry.Execute(packetId, state.ClientId, data, InvokeServerHandler)
        );
    }

    private void RegisterServerConnectionPacketHandler(
        ServerConnectionPacketId packetId,
        ServerPacketHandler handler
    ) =>
        _serverConnectionRegistry.Register(packetId, handler);

    public void RegisterServerConnectionPacketHandler(
        ServerConnectionPacketId packetId,
        EmptyServerPacketHandler handler
    ) =>
        RegisterServerConnectionPacketHandler(packetId, (id, _) => handler(id));

    public void RegisterServerConnectionPacketHandler<T>(
        ServerConnectionPacketId packetId,
        GenericServerPacketHandler<T> handler
    )
        where T : IPacketData =>
        RegisterServerConnectionPacketHandler(packetId, (id, iPacket) => handler(id, (T) iPacket));

    public void DeregisterServerConnectionPacketHandler(ServerConnectionPacketId packetId) =>
        _serverConnectionRegistry.Deregister(packetId);

    #endregion

    public void EndClientSession() {
        _clientUpdateRegistry.EndSession();
        _clientConnectionRegistry.EndSession();
    }

    /// <summary>
    /// Parses the raw bytes into a list of packets.
    /// </summary>
    /// <param name="data">The raw data buffer.</param>
    /// <param name="length">The valid length of the data.</param>
    /// <param name="leftoverData">Reference to leftover data buffer.</param>
    /// <returns>List of parsed packets.</returns>
    public static List<Packet> HandleReceivedData(byte[] data, int length, ref byte[]? leftoverData) {
        return ByteArrayToPackets(data, length, ref leftoverData);
    }

    /// <summary>
    /// Converts a byte array into a list of Packets, handling fragmentation/leftovers.
    /// </summary>
    private static List<Packet> ByteArrayToPackets(byte[] data, int length, ref byte[]? leftoverData) {
        var packets = new List<Packet>();
        var readPosition = 0;

        // Prepend leftover data if any
        if (leftoverData != null) {
            // Create a new buffer combining leftover + new data
            // This is unavoidable allocation for stream reassembly
            var combined = new byte[leftoverData.Length + length];
            Array.Copy(leftoverData, 0, combined, 0, leftoverData.Length);
            Array.Copy(data, 0, combined, leftoverData.Length, length);

            data = combined;
            length = combined.Length;
            leftoverData = null;
        }

        while (readPosition < length) {
            // We need at least 2 bytes for the length
            if (length - readPosition < 2) {
                leftoverData = new byte[length - readPosition];
                Array.Copy(data, readPosition, leftoverData, 0, leftoverData.Length);
                break;
            }

            // Read packet length (ushort) from little-endian encoded stream
            // Use explicit little-endian conversion to avoid dependence on system endianness.
            var packetLengthValue = BitConverter.IsLittleEndian
                ? BitConverter.ToUInt16(data, readPosition)
                // Manual little-endian decode: low byte first, then high byte
                : (ushort) (data[readPosition] | (data[readPosition + 1] << 8));
            var packetLength = (int) packetLengthValue;

            // Sanity check against allocation attacks or corruption.
            // If the length reads as invalid, we imply that protocol framing is lost (e.g. we are reading garbage as
            // length).
            // In this case, we cannot safely find the next packet in the stream, so we must discard the rest of the
            // buffer.
            if (packetLength == 0) {
                Logger.Warn(
                    $"Invalid packet length read: {packetLength}. Discarding buffer to prevent processing garbage."
                );
                break;
            }

            if (length - readPosition < 2 + packetLength) {
                // Incomplete packet
                leftoverData = new byte[length - readPosition];
                Array.Copy(data, readPosition, leftoverData, 0, leftoverData.Length);
                break;
            }

            // We have a full packet. 
            // Copy data to ensure packet owns its buffer and is safe from reuse
            var packetData = new byte[packetLength];
            Array.Copy(data, readPosition + 2, packetData, 0, packetLength);
            packets.Add(new Packet(packetData, 0, packetLength));

            readPosition += 2 + packetLength;
        }

        return packets;
    }
}
