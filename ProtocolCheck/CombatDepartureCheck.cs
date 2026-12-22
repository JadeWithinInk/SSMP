extern alias production;

using production::SSMP.Networking.Client;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Networking.Packet.Update;
using production::SSMP.Networking.Server;

namespace ProtocolCheck;

internal static partial class CoopEventOrderCheck {
    private static void CheckCombatDeparture() {
        foreach (var (udp, limit) in new[] { (true, 0), (false, 0), (false, DirectLimit) }) {
            foreach (var departure in new[] { "leave", "disconnect" }) {
                Check($"hit forward {departure}", "hit " + departure);
                Check($"hit {departure}", "hit " + departure);
                Check($"hit split {departure}", "hit " + departure);
                Check($"loss {departure}", "loss " + departure);
                Check($"loss forward {departure}", "loss " + departure);
                Check($"{departure} hit", departure == "leave" ? "leave hit" : "disconnect");
            }
            Check("hit leave enter hit", "hit leave enter hit");
            Check("leave hit enter hit", "leave hit enter hit");
            Check("hit loss leave", "hit loss leave");
            CheckDepartureEpoch(udp, limit);

            void Check(string steps, string expected) => ForwardCombatAtDeparture(udp, limit, steps, expected);
        }
        CheckUnrelatedDeparture();
        CheckFinalCombatUpdate();
    }

    private static void ForwardCombatAtDeparture(bool udp, int limit, string steps, string expected) {
        var room = new HandoffRoom(udp);
        using var a = room.Add("a", "arena", true);
        using var b = room.Add("b", "arena");
        using var c = room.Add("c", "arena");
        var up = new CapturingTransport(udp) { ActiveDatagramLimit = limit };
        var sender = new ClientUpdateManager { Transport = up, SupportsRoomTargets = true };
        ((CapturingTransport) b.TransportClient).ActiveDatagramLimit = limit;
        ((CapturingTransport) c.TransportClient).ActiveDatagramLimit = limit;
        ushort[] targets = [b.Id, c.Id];
        uint strike = 7;
        foreach (var step in steps.Split(' ')) {
            switch (step) {
                case "hit":
                    sender.SetCoopHitUpdate(new CoopHitUpdate {
                        Kind = CoopHitKind.Object, Scene = "arena", Path = "boss", Took = 3, Strike = strike++
                    }, targets);
                    break;
                case "loss":
                    sender.SetCoopSaveUpdate(new CoopSaveUpdate {
                        Kind = CoopSaveUpdateKind.OwnCreature, PartCount = 24, Scene = "arena",
                        ObjectPath = "boss", Amounts = [3]
                    }, targets);
                    break;
                case "leave":
                    sender.SetLeftScene("arena");
                    break;
                case "enter":
                    sender.SetEnterSceneData("arena", new(1, 2), true, 0, 2);
                    break;
                case "disconnect":
                    sender.SetPlayerDisconnect();
                    break;
                case "split":
                    Flush(sender);
                    break;
                case "forward":
                    Deliver();
                    Flush(b.UpdateManager);
                    break;
                default:
                    throw new ArgumentException(step);
            }
        }
        Deliver();
        var first = ReadPeer(b);
        var second = ReadPeer(c);
        Require(first == expected && second == expected,
            $"UDP={udp}, direct={limit}, {steps}: expected {expected}, B={first}, C={second}.");

        void Deliver() {
            Flush(sender);
            foreach (var bytes in OvertakeAndDuplicate(up.Frames)) room.Deliver(a, bytes);
            up.Frames.Clear();
        }

        string ReadPeer(NetServerClient peer) {
            Flush(peer.UpdateManager);
            var dispatcher = new PendingDispatcher();
            var packets = new PacketManager(dispatcher);
            var seen = new List<string>();
            uint nextStrike = 7;
            packets.RegisterClientUpdatePacketHandler<CoopHitUpdate>(ClientUpdatePacketId.CoopHitUpdate,
                hit => seen.Add(hit.PlayerId == a.Id && hit.TargetId == peer.Id &&
                    hit.Strike == nextStrike++ && hit is { Kind: CoopHitKind.Object, Took: 3 } ? "hit" : "?"));
            packets.RegisterClientUpdatePacketHandler<CoopSaveUpdate>(ClientUpdatePacketId.CoopSaveUpdate,
                save => seen.Add(save.PlayerId == a.Id && save.TargetId == peer.Id &&
                    save is { Kind: CoopSaveUpdateKind.OwnCreature, PartCount: 24, Amounts: [3] } ? "loss" : "?"));
            packets.RegisterClientUpdatePacketHandler<ClientPlayerLeaveScene>(ClientUpdatePacketId.PlayerLeaveScene,
                leave => seen.Add(leave.Id == a.Id ? "leave" : "?"));
            packets.RegisterClientUpdatePacketHandler<ClientPlayerEnterScene>(ClientUpdatePacketId.PlayerEnterScene,
                enter => seen.Add(enter.Id == a.Id ? "enter" : "?"));
            packets.RegisterClientUpdatePacketHandler<ClientPlayerDisconnect>(ClientUpdatePacketId.PlayerDisconnect,
                left => seen.Add(left.Id == a.Id ? "disconnect" : "?"));
            room.DispatchReplies(peer, packets, dispatcher);
            return string.Join(" ", seen);
        }
    }

    private static void CheckDepartureEpoch(bool udp, int limit) {
        var wire = new CapturingTransport(udp) { ActiveDatagramLimit = limit };
        var sender = new ClientUpdateManager { Transport = wire };
        sender.SetCoopHitUpdate(new CoopHitUpdate { Took = 3, Strike = 7 });
        sender.SetPlayerDisconnect();
        sender.BeginQuickEpoch(9);
        Flush(sender);
        var packet = wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>).Single();
        Require(packet.QuickEpoch == 9 && (packet.Numbering & NumberingFlags.Numbered) != 0 &&
                packet.GetPacketData().Keys.SequenceEqual([ServerUpdatePacketId.PlayerDisconnect]),
            "Quick-load must discard old combat while keeping the numbered disconnect.");
    }

    private static void CheckUnrelatedDeparture() {
        var wire = new CapturingTransport(true);
        var server = new ServerUpdateManager { TransportClient = wire };
        server.AddCoopHitUpdateData(new CoopHitUpdate { PlayerId = Sender, Took = 3, Strike = 7 });
        server.AddCoopSaveUpdateData(new CoopSaveUpdate { PlayerId = OtherSender, Kind = CoopSaveUpdateKind.WorldChange });
        server.AddPlayerRoomData(OtherSender, "", PlayerUpdateType.None);
        server.AddPlayerLeaveSceneData(OtherSender, "arena");
        server.AddPlayerDisconnectData(OtherSender, "other");
        Flush(server);
        var data = wire.Frames.SelectMany(Read<ClientUpdatePacket, ClientUpdatePacketId>).Single().GetPacketData();
        Require(data.Count == 5, "An unrelated hit or non-combat save split the departing player's updates.");
    }

    private static void CheckFinalCombatUpdate() {
        const ushort total = 68;
        var wire = new CapturingTransport(false) { ActiveDatagramLimit = DirectLimit };
        var sender = new ClientUpdateManager { Transport = wire };
        for (var i = 0; i < total; i++) sender.SetCoopSaveUpdate(HostPart(i, total));
        Flush(sender);
        Require(wire.Frames.Count == 8, "A normal direct turn must keep its budget.");
        sender.SetCoopHitUpdate(new CoopHitUpdate { Took = 3, Strike = 7 });
        sender.SetPlayerDisconnect();
        Require(wire.Frames.Count == 8, "Queueing a departure wrote to the transport.");
        wire.AfterWrite = () => {
            wire.AfterWrite = null;
            sender.SetSemiPersistentReset();
        };
        SetField(sender, "_isUpdating", true);
        sender.StopUpdates();
        var frames = wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>).ToList();
        var parts = frames.SelectMany(p => p.GetPacketData().Values.OfType<PacketDataCollection<CoopSaveUpdate>>())
            .SelectMany(collection => collection.DataInstances.Cast<CoopSaveUpdate>()).Select(part => (int) part.Part);
        Require(parts.SequenceEqual(Enumerable.Range(0, total)) && frames.Count == total + 2 &&
                frames.All(p => (p.Numbering & NumberingFlags.Numbered) != 0) &&
                frames[^1].GetPacketData().ContainsKey(ServerUpdatePacketId.PlayerDisconnect) &&
                frames.Count(p => p.GetPacketData().ContainsKey(ServerUpdatePacketId.CoopHitUpdate)) == 1,
            $"The final update left pending combat or disconnect behind ({frames.Count} frames).");
    }
}
