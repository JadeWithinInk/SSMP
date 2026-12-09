extern alias production;

using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using production::SSMP.Api.Server;
using production::SSMP.Game.Server;
using production::SSMP.Game.Server.Auth;
using production::SSMP.Game.Settings;
using production::SSMP.Networking;
using production::SSMP.Networking.Client;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Networking.Packet.Update;
using production::SSMP.Networking.Server;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static partial class CoopEventOrderCheck {
    public static void RunRoomPause() {
        CheckRoomPause(legacy: true);
        CheckRoomPause(legacy: false);
        CheckPauseStateResend();
        Console.WriteLine("Room pause passed: shared state, stale and repeated requests, late join, disconnect, epochs and UDP replay.");
    }

    private static void CheckPauseStateResend() {
        var wire = new CapturingTransport(true);
        var server = new ServerUpdateManager { Transport = wire };
        var paused = LoseState(new RoomPauseState(1, true));
        var resumed = LoseState(new RoomPauseState(2, false));
        server.ResendReliableData(paused);
        server.ResendReliableData(resumed);
        Flush(server);

        var dispatcher = new PendingDispatcher();
        var packets = new PacketManager(dispatcher);
        var recipient = new ClientUpdateManager { Transport = new CapturingTransport(true) };
        RoomPauseState state = default;
        packets.RegisterClientUpdatePacketHandler<RoomPauseUpdate>(ClientUpdatePacketId.RoomPause,
            update => state = state.Accept(update.State));
        Receive(recipient, packets, wire.Frames.Single());
        dispatcher.Drain();
        Require(state == new RoomPauseState(2, false), "An aggregated UDP resend must deliver the newest pause revision.");

        ClientUpdatePacket LoseState(RoomPauseState sent) {
            server.SetRoomPause(sent);
            Flush(server);
            var packet = Read<ClientUpdatePacket, ClientUpdatePacketId>(wire.Frames.Single()).Single();
            wire.Frames.Clear();
            return packet;
        }
    }

    private static void CheckRoomPause(bool legacy) {
        var packets = new PacketManager();
        var network = new NetServer(packets);
        var players = new ConcurrentDictionary<ushort, ServerPlayerData>();
        var links = (ConcurrentDictionary<ushort, NetServerClient>) FindField(network, "_clientsById").GetValue(network)!;
        var whitelist = new WhiteList();
        var server = CreateTestServer(network, packets, players, whitelist);

        using var host = AddPeer();
        using var guest = AddPeer();
        players[host.Link.Id] = new ServerPlayerData(host.Link.Id, "host", "host", "host", whitelist) { CurrentScene = "arena" };
        players[guest.Link.Id] = new ServerPlayerData(guest.Link.Id, "guest", "guest", "guest", whitelist) { CurrentScene = "bench" };

        guest.Client.RequestRoomPause(guest.State.Revision);
        guest.Client.BeginQuickEpoch(7);
        guest.Link.UpdateManager.BeginQuickEpoch(8);
        Send(guest);
        host.Client.RequestRoomPause(host.State.Revision);
        Send(host);
        ExpectState(new RoomPauseState(1, true), "A guest must pause every peer once, even with a simultaneous request and different epochs.", host, guest);

        using var joiner = AddPeer();
        Join(joiner, "joiner");
        ExpectState(new RoomPauseState(1, true), "A late joiner must receive the room's current pause state.", joiner);

        Toggle(host);
        ExpectState(new RoomPauseState(2, false), "The host must be able to resume a pause started by a guest.", host, guest, joiner);
        Require(host.State.Accept(new RoomPauseState(1, true)) == host.State,
            "A late pause update cannot overwrite a newer resume.");

        Toggle(host);
        ExpectState(new RoomPauseState(3, true), "The host must be able to pause from a different scene.", host, guest, joiner);
        Toggle(guest);
        ExpectState(new RoomPauseState(4, false), "A guest must be able to resume a pause started by the host.", host, guest, joiner);
        Toggle(guest);
        ExpectState(new RoomPauseState(5, true), "The guest must be able to pause again after resuming.", host, guest, joiner);
        InvokeServer("OnClientTimeout", guest.Link.Id);
        Require(!players.ContainsKey(guest.Link.Id), "The initiating guest did not disconnect.");
        Toggle(joiner);
        ExpectState(new RoomPauseState(6, false), "A remaining guest must be able to resume after the initiator disconnects.", host, joiner);

        InvokeServer("OnServerShutdown");
        using var nextRoom = AddPeer();
        Join(nextRoom, "nextRoom");
        ExpectState(default, "A new room must start running with a fresh revision.", nextRoom);
        Require(nextRoom.LastReceived == default(RoomPauseState), "The new room must send its initial state to the first player.");

        PausePeer AddPeer() {
            var peer = new PausePeer(legacy, packets);
            links[peer.Link.Id] = peer.Link;
            return peer;
        }

        void Send(PausePeer peer) {
            Flush(peer.Client);
            foreach (var bytes in OvertakeAndDuplicate(peer.Uplink.Frames)) {
                foreach (var packet in Read<ServerUpdatePacket, ServerUpdatePacketId>(bytes)) {
                    var ingress = peer.Link.UpdateManager;
                    ingress.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(packet);
                    foreach (var ready in ingress.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(packet)) {
                        packets.HandleServerUpdatePacket(peer.Link.Id, ready, ingress.QuickEpoch);
                    }
                }
            }
            peer.Uplink.Frames.Clear();
        }

        void Toggle(PausePeer peer) {
            peer.Client.RequestRoomPause(peer.State.Revision);
            Send(peer);
        }

        void Join(PausePeer peer, string name) {
            var info = new ServerInfo();
            InvokeServer("OnConnectionRequest", peer.Link,
                new ClientInfo { Username = name, AuthKey = name, AddonData = [ModVersion.AsAddon()] }, info);
            Require(info.ConnectionResult == ServerConnectionResult.Accepted, "The real server join flow rejected the test peer.");
        }

        void InvokeServer(string method, params object[] args) => typeof(ServerManager)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(server, args);
    }

    private static void ExpectState(RoomPauseState expected, string message, params PausePeer[] peers) {
        foreach (var peer in peers) {
            peer.ReceiveState();
            Require(peer.State == expected, message);
        }
    }

    private static PauseTestServer CreateTestServer(NetServer network, PacketManager packets,
        ConcurrentDictionary<ushort, ServerPlayerData> players, WhiteList whitelist) {
        var server = (PauseTestServer) RuntimeHelpers.GetUninitializedObject(typeof(PauseTestServer));
        SetField(server, "_playerData", players);
        SetField(server, "_netServer", network);
        SetField(server, "_packetManager", packets);
        SetField(server, "_roomPauseLock", new object());
        SetField(server, "_heldUpTold", new ConcurrentDictionary<ushort, byte>());
        typeof(ServerManager).GetField(nameof(ServerManager.InternalServerSettings))!.SetValue(server, new ServerSettings());
        SetField(server, "AddonManager", new ServerAddonManager(null!));
        SetField(server, "_banList", new EmptyBanList());
        SetField(server, "_whiteList", whitelist);
        SetField(server, "_authorizedList", whitelist);
        InitializeBossParty(server);
        typeof(ServerManager).GetMethod("RegisterPacketHandlers", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(server, null);
        return server;
    }

    private sealed class EmptyBanList : BanList { }

    private sealed class PauseTestServer(NetServer network, PacketManager packets)
        : ServerManager(network, packets, new ServerSettings()) {
        protected override bool IsRoomHost(ServerPlayerData player) => player.Username == "host";
    }

    private sealed class PausePeer : IDisposable {
        private readonly CapturingTransport _downlink;
        private readonly PendingDispatcher _dispatcher = new();
        private readonly PacketManager _packets;

        internal readonly CapturingTransport Uplink;
        internal readonly ClientUpdateManager Client;
        internal readonly NetServerClient Link;
        internal RoomPauseState State { get; private set; }
        internal RoomPauseState? LastReceived { get; private set; }

        internal readonly List<BossRoomUpdate> Boss = [];
        internal int CombatMessages;
        internal int Victories;

        internal PausePeer(bool legacy, PacketManager serverPackets, string identity = "capture") {
            var limit = legacy ? 0 : DirectLimit;
            Uplink = new CapturingTransport(legacy) { ActiveDatagramLimit = limit };
            _downlink = new CapturingTransport(legacy) { ActiveDatagramLimit = limit, Identity = identity };
            Link = new NetServerClient(_downlink, serverPackets);
            Client = new ClientUpdateManager { Transport = Uplink };
            _packets = new PacketManager(_dispatcher);
            _packets.RegisterClientUpdatePacketHandler<BattleSceneUpdate>(ClientUpdatePacketId.BattleSceneUpdate, update => {
                if (update.Status == BattleSceneStatus.Won) {
                    Victories++;
                }
            });
            _packets.RegisterClientUpdatePacketHandler<BossRoomUpdate>(ClientUpdatePacketId.BossRoomUpdate, Boss.Add);
            _packets.RegisterClientUpdatePacketHandler<CoopHitUpdate>(ClientUpdatePacketId.CoopHitUpdate, _ => CombatMessages++);
            _packets.RegisterClientUpdatePacketHandler<CoopSaveUpdate>(ClientUpdatePacketId.CoopSaveUpdate, _ => CombatMessages++);
            _packets.RegisterClientUpdatePacketHandler<RoomPauseUpdate>(ClientUpdatePacketId.RoomPause, update => {
                LastReceived = update.State;
                State = State.Accept(update.State);
            });
        }

        internal void ReceiveState() {
            Flush(Link.UpdateManager);
            foreach (var frame in OvertakeAndDuplicate(_downlink.Frames)) Receive(Client, _packets, frame);
            _downlink.Frames.Clear();
            _dispatcher.Drain();
        }

        public void Dispose() => Link.Dispose();
    }
}
