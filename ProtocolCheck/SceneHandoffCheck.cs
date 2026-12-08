extern alias production;

using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using production::SSMP.Game.Client.Entity;
using production::SSMP.Game.Server;
using production::SSMP.Game.Server.Auth;
using production::SSMP.Game.Settings;
using production::SSMP.Networking.Client;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Networking.Packet.Update;
using production::SSMP.Networking.Server;

namespace ProtocolCheck;

internal static partial class CoopEventOrderCheck {
    public static void RunSceneHandoff() {
        CheckSceneHandoff(permanentDeath: false);
        CheckSceneHandoff(permanentDeath: true);
        Console.WriteLine("Scene handoff passed: room departure and permanent-death dispatch, successor and observer notifications.");
    }

    private sealed class HandoffServer(NetServer network, PacketManager packets)
        : ServerManager(network, packets, new ServerSettings()) {
        protected override bool IsRoomHost(ServerPlayerData player) => false;
    }

    private static void CheckSceneHandoff(bool permanentDeath) {
        const string room = "arena";
        var packets = new PacketManager();
        var network = new NetServer(packets);
        var players = new ConcurrentDictionary<ushort, ServerPlayerData>();
        // Install only the live packet handlers, without loading server config or opening a socket.
        var manager = (HandoffServer) RuntimeHelpers.GetUninitializedObject(typeof(HandoffServer));
        SetField(manager, "_playerData", players);
        SetField(manager, "_netServer", network);
        SetField(manager, "_packetManager", packets);
        typeof(ServerManager).GetMethod("RegisterPacketHandlers", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(manager, null);

        var links = (ConcurrentDictionary<ushort, NetServerClient>) FindField(network, "_clientsById").GetValue(network)!;
        using var departing = AddPlayer("departing", room);
        using var firstPeer = AddPlayer("peer1", room);
        using var secondPeer = AddPlayer("peer2", room);
        using var elsewhere = AddPlayer("elsewhere", "bench");
        players[departing.Id].IsSceneHost = true;
        players[elsewhere.Id].IsSceneHost = true;

        var upload = new CapturingTransport(false);
        var sender = new ClientUpdateManager { Transport = upload };
        if (permanentDeath) {
            sender.SetCoopSaveUpdate(new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.RescueLost, Sequence = 1, Scene = room, TargetId = CoopTargets.Everyone
            });
        } else {
            sender.SetLeftScene(room);
        }
        Flush(sender);

        var ingress = departing.UpdateManager;
        foreach (var bytes in upload.Frames) {
            foreach (var frame in Read<ServerUpdatePacket, ServerUpdatePacketId>(bytes)) {
                ingress.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(frame);
                foreach (var ready in ingress.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(frame)) {
                    packets.HandleServerUpdatePacket(departing.Id, ready, ingress.QuickEpoch);
                }
            }
        }

        Require(players[departing.Id].DiedForGood == permanentDeath &&
                players[departing.Id].CurrentScene == (permanentDeath ? room : ""),
            "The server did not process the departure in its originating room visit.");
        var successor = players[firstPeer.Id].IsSceneHost ? firstPeer : secondPeer;
        var observer = successor == firstPeer ? secondPeer : firstPeer;
        Require(!players[departing.Id].IsSceneHost && players[successor.Id].IsSceneHost &&
                !players[observer.Id].IsSceneHost && players[elsewhere.Id].IsSceneHost,
            "The server must transfer only this room to a remaining live player.");

        CheckRole(departing, initiallyHost: true, expected: permanentDeath ? false : null);
        CheckRole(successor, initiallyHost: false, expected: true);
        CheckRole(observer, initiallyHost: false, expected: false);
        CheckRole(elsewhere, initiallyHost: true, expected: null);

        NetServerClient AddPlayer(string name, string scene) {
            var link = new NetServerClient(new CapturingTransport(false), packets);
            links[link.Id] = link;
            players[link.Id] = new ServerPlayerData(link.Id, name, name, "", new WhiteList()) {
                CurrentScene = scene, RoomsEntered = 1
            };
            return link;
        }

        static void CheckRole(NetServerClient client, bool initiallyHost, bool? expected) {
            var authority = new SceneAuthority();
            authority.Set(initiallyHost, -1, transfer: false);
            var mainThread = new PendingDispatcher();
            var received = new PacketManager(mainThread);
            var recipient = new ClientUpdateManager { Transport = new CapturingTransport(false) };
            var seen = new List<bool>();
            var takeovers = 0;
            received.RegisterClientUpdatePacketHandler<HostTransfer>(ClientUpdatePacketId.SceneHostTransfer, role => {
                Require(role.SceneName == room, "Transfer notification named the wrong room.");
                if (!authority.CanApply(role.OriginalOrder, transfer: true)) return;
                if (authority.Set(!role.Demote, role.OriginalOrder, transfer: true)) takeovers++;
                seen.Add(!role.Demote);
            });
            Flush(client.UpdateManager);
            foreach (var frame in ((CapturingTransport) client.TransportClient).Frames) {
                Receive(recipient, received, frame);
            }
            Require(authority.Role == initiallyHost, "A role changed before main-thread dispatch.");
            mainThread.Drain();
            Require(expected.HasValue ? seen.SequenceEqual([expected.Value]) : seen.Count == 0,
                "A peer lost or received an extra transfer notification.");
            Require(authority.Role == (expected ?? initiallyHost) && takeovers == (expected == true ? 1 : 0),
                "Only the successor should run the takeover callback.");
        }
    }
}
