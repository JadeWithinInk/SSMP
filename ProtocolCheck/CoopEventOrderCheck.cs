extern alias production;

using System.Reflection;
using production::SSMP.Game.Client.Save;
using production::SSMP.Networking;
using production::SSMP.Networking.Client;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Connection;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Networking.Packet.Update;
using production::SSMP.Networking.Server;
using production::SSMP.Networking.Transport.Common;
using production::SSMP.Networking.Transport.UDP;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static partial class CoopEventOrderCheck {
    private const ushort Sender = 12;
    private const ushort OtherSender = 20;

    public static void Run() {
        CheckServerStartup();
        CheckTimeoutDuringHandshake();
        CheckSemiPersistentReset();
        CheckCombatDeparture();
        foreach (var legacy in new[] { false, true }) {
            ForwardHitHitDeath(legacy, splitAtSource: false);
            ForwardHitHitDeath(legacy, splitAtSource: true);
            CheckLinkStatus(legacy);
            CheckRoomChat(legacy);
            CheckBattleOrder(legacy);
        }
        CheckConnectionUpdates();
        CheckRoomDelivery();
        CheckSaveUpdateDecoding();
        DispatchMixedSenders();
        RetransmitLegacyGap();
        CheckSearchRoundVariables();
        CheckSearchWaits();
        CheckSearchReplacement(interveningHit: false, flushRound: false);
        CheckSearchReplacement(interveningHit: false, flushRound: true);
        CheckSearchReplacement(interveningHit: true, flushRound: false);

        CheckReservedFields();

        Console.WriteLine("Co-op event order passed: both dispatchers, hit-hit-death across packets, " +
                          "sender identity, wrap, Steam duplicates, legacy UDP retransmission and search compaction.");
    }

    private static void CheckServerStartup() {
        var packets = new PacketManager();
        var network = new NetServer(packets);
        var server = new HandoffServer(network, packets);
        server.Initialize();
        var joined = new TaskCompletionSource<IEncryptedTransportClient>();
        network.ConnectionRequestEvent += (client, _, info) => {
            if (info.ConnectionResult == ServerConnectionResult.Accepted) joined.TrySetResult(client.TransportClient);
        };

        var hello = new ServerConnectionPacket();
        hello.SetSendingPacketData(ServerConnectionPacketId.ClientInfo, new ClientInfo {
            Username = "Guest", AuthKey = "guest", HandshakeVersion = ModVersion.HandshakeVersion
        });
        var raw = new Packet();
        hello.CreatePacket(raw);
        var wire = new CapturingTransport(true);
        new ClientUpdateManager { Transport = wire }.SetSliceData(0, 0, 1, raw.ToArray());
        var frame = wire.Frames.Single();
        var failed = new StartupTransport(frame, fail: true);
        var retry = new StartupTransport(frame[..1]);
        try {
            try {
                server.Start(0, failed);
                throw new InvalidOperationException("The transport startup failure was swallowed.");
            } catch (IOException) {
            }

            var rolledBack = !network.IsStarted && !LinkWatch.Hosting && failed.Stopped &&
                             NoHandlers("_serverConnectionRegistry") && NoHandlers("_serverUpdateRegistry");
            server.Start(0, retry);
            failed.Client.Receive(frame);
            retry.Client.Receive(frame[1..]);
            var received = joined.Task.Wait(TimeSpan.FromSeconds(3)) && joined.Task.Result == retry.Client;
            Require(rolledBack && received,
                $"Startup failure rolled back={rolledBack}, handshake across Start delivered to retry={received}.");
        } finally {
            server.Stop();
        }
        Require(retry.Stopped && !LinkWatch.Hosting, "Stopping a restarted server left its listener active.");

        bool NoHandlers(string field) {
            var registry = FindField(packets, field).GetValue(packets)!;
            return FindField(registry, "_handlers").GetValue(registry) is System.Collections.IDictionary { Count: 0 };
        }
    }

    private static void CheckTimeoutDuringHandshake() {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var room = new HandoffRoom(true);
        var links = (System.Collections.Concurrent.ConcurrentDictionary<ushort, NetServerClient>)
            FindField(room.Network, "_clientsById").GetValue(room.Network)!;
        var transport = new StartupTransport([48]);
        var next = new CapturingTransport(true);
        var timeout = typeof(NetServer).GetMethod("HandleClientTimeout", flags)!;
        room.Network.Start(0, transport);
        try {
            Require(SpinWait.SpinUntil(() => links.Count > 0, TimeSpan.FromSeconds(3)), "Initial link was not created.");
            var old = links.Values.Single();
            room.Network.ClientTimeoutEvent += _ => transport.Client.Receive([0]);
            var info = new ClientInfo {
                Username = "joining", AuthKey = "joining", HandshakeVersion = ModVersion.HandshakeVersion
            };
            room.Network.ConnectionRequestEvent += (client, _, _) => timeout.Invoke(room.Network, [client]);
            typeof(NetServer).GetMethod("OnClientInfoReceived", flags)!.Invoke(room.Network, [old.Id, info]);
            var orphan = room.Players.ContainsKey(old.Id);
            transport.Client.Receive([0]);
            transport.Accept(next);
            next.Receive([48]);
            Require(SpinWait.SpinUntil(() => links.Values.Any(link => link.TransportClient == next),
                TimeSpan.FromSeconds(3)), "An independent new link did not arrive.");
            var rebuilt = links.Values.Any(link => link.TransportClient == transport.Client);
            Require(!orphan && !rebuilt, $"Timeout during registration left a player={orphan}, rebuilt transport={rebuilt}.");
        } finally {
            room.Network.Stop();
        }
    }

    private sealed class StartupTransport(byte[] first, bool fail = false) : IEncryptedTransportServer {
        public event Action<IEncryptedTransportClient>? ClientConnectedEvent;
        internal readonly CapturingTransport Client = new(true);
        internal bool Stopped { get; private set; }
        internal void Accept(CapturingTransport peer) => ClientConnectedEvent?.Invoke(peer);

        public void Start(int port) {
            ClientConnectedEvent?.Invoke(Client);
            Client.Receive(first);
            if (fail) throw new IOException("Transport failed after receiving data.");
        }

        public void Stop() => Stopped = ClientConnectedEvent == null;
        public void DisconnectClient(IEncryptedTransportClient client) { }
    }

    private static void CheckBattleOrder(bool legacy) {
        var up = new CapturingTransport(legacy);
        var down = new CapturingTransport(legacy);
        var client = new ClientUpdateManager { Transport = up };
        var server = new ServerUpdateManager { Transport = down };
        var dispatcher = new PendingDispatcher();
        var handlers = new PacketManager(dispatcher);
        var sent = new List<short>();
        var seen = new List<BossRoomUpdateKind>();
        handlers.RegisterServerUpdatePacketHandler<BattleSceneUpdate>(ServerUpdatePacketId.BattleSceneUpdate,
            (_, update) => sent.Add(update.Enemies));
        handlers.RegisterClientUpdatePacketHandler<BossRoomUpdate>(ClientUpdatePacketId.BossRoomUpdate,
            update => seen.Add(update.Kind));

        foreach (short remaining in new short[] { 3, 2 }) {
            client.SetBattleSceneUpdate(new BattleSceneUpdate {
                SceneName = "arena", Status = BattleSceneStatus.Running, Wave = 1, Enemies = remaining
            });
            Flush(client);
        }
        BossRoomUpdateKind[] phases = [BossRoomUpdateKind.PartyStarted, BossRoomUpdateKind.PartyFinished];
        foreach (var phase in phases) {
            server.AddBossRoomUpdateData(new BossRoomUpdate { Kind = phase, Visit = 1, Fight = 2 });
            Flush(server);
        }
        foreach (var wire in OvertakeAndDuplicate(up.Frames)) {
            foreach (var frame in Read<ServerUpdatePacket, ServerUpdatePacketId>(wire)) {
                server.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(frame);
                foreach (var ready in server.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(frame)) {
                    handlers.HandleServerUpdatePacket(Sender, ready, server.QuickEpoch);
                }
            }
        }
        foreach (var wire in OvertakeAndDuplicate(down.Frames)) Receive(client, handlers, wire);
        dispatcher.Drain();
        Require(sent.SequenceEqual<short>([3, 2]) && seen.SequenceEqual(phases),
            $"Reordered battle events (UDP={legacy}): enemies [{string.Join(",", sent)}], party [{string.Join(",", seen)}].");
    }

    private static void CheckReservedFields() {
        var source = new ServerUpdatePacket();
        source.SetSendingPacketData(ServerUpdatePacketId.RoomPauseRequest, new RoomPauseRequest { ObservedRevision = 11 });
        var packet = new Packet();
        source.CreatePacket(packet);
        foreach (var offset in new[] { 5, 2, 1 }) {
            var wire = packet.ToArray();
            wire[^offset] = 1;
            byte[]? leftover = null;
            var frame = PacketManager.HandleReceivedData(wire, wire.Length, ref leftover).Single();
            var incoming = new ServerUpdatePacket();
            Require(!incoming.ReadPacket(frame) && incoming.OnlyHeadersRead && incoming.GetPacketData().Count == 0,
                "Unsupported trailing sections must not dispatch even a valid room pause request.");
        }
    }

    private static void CheckRoomChat(bool legacy) {
        var room = new HandoffRoom(legacy);
        using var sender = room.Add("sender", "");
        using var peer = room.Add("peer", "elsewhere");
        var upload = new CapturingTransport(legacy) { ActiveDatagramLimit = legacy ? 0 : DirectLimit };
        var client = new ClientUpdateManager { Transport = upload };
        var longLine = new string('聊', ChatMessage.MaxLength);
        client.SendChat("   ");
        client.SendChat("  /help");
        client.SendChat("/unknown");
        client.SendChat("one\ntwo");
        client.SendChat(longLine + "!");
        client.SendChat("等一下！");
        client.BeginQuickEpoch(2);
        client.SendChat(longLine);
        client.SendChat(longLine);
        Flush(client);
        client.SendChat("ready");
        Flush(client);
        var expected = new[] { "等一下！", longLine, longLine, "ready" };
        var sent = upload.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>)
            .SelectMany(frame => ((PacketDataCollection<ChatMessage>) frame.GetPacketData()[ServerUpdatePacketId.Chat])
                .DataInstances.Cast<ChatMessage>()).Select(message => message.Text);
        Require(sent.SequenceEqual(expected), "Invalid lines and local commands must not leave the sender.");
        foreach (var wire in OvertakeAndDuplicate(upload.Frames)) room.Deliver(sender, wire);
        foreach (var target in new[] { sender, peer }) {
            var transport = (CapturingTransport) target.TransportClient;
            target.UpdateManager.BeginQuickEpoch(3);
            if (!legacy) {
                transport.ActiveDatagramLimit = DirectLimit;
                target.UpdateManager.QueuePlayerUpdate(Sender, new PlayerUpdate(), PlayerUpdateType.Position);
            }
            Flush(target.UpdateManager);
            if (!legacy) Require(transport.ReliableWrites[0] == false && transport.ReliableWrites.Skip(1).All(x => x),
                "Movement must be independent of reliable chat.");
            var dispatcher = new PendingDispatcher();
            var packets = new PacketManager(dispatcher);
            var seen = new List<(string, string)>();
            packets.RegisterClientUpdatePacketHandler<ChatMessage>(ClientUpdatePacketId.Chat,
                message => seen.Add((message.Sender, message.Text)));
            room.DispatchReplies(target, packets, dispatcher);
            Require(seen.SequenceEqual(expected.Select(line => ("sender", line))),
                $"Cross-scene chat and sender echo must be delivered once in order (UDP={legacy}, count={seen.Count}).");
        }
    }

    private static void CheckLinkStatus(bool legacy) {
        var wire = new CapturingTransport(legacy) { ActiveDatagramLimit = legacy ? 0 : DirectLimit };
        var server = new ServerUpdateManager { Transport = wire };
        server.AddLinkStatus(Sender, true, -1);
        server.BeginQuickEpoch(7);
        server.AddLinkStatus(OtherSender, true, 2.4);
        server.AddLinkStatus(Sender, false, 4.5);
        if (!legacy) {
            server.QueuePlayerUpdate(Sender, new PlayerUpdate(), PlayerUpdateType.Position);
        }
        Flush(server);

        Require(legacy ? wire.Frames.Count == 1 : wire.ReliableWrites.SequenceEqual([false, true]),
            "Direct movement must stay independent of reliable link notifications.");
        var batch = Read<ClientUpdatePacket, ClientUpdatePacketId>(wire.Frames[^1]).Single();
        Require(batch.GetPacketData()[ClientUpdatePacketId.LinkStatus] is PacketDataCollection<LinkStatus> {
            IsReliable: true, DropReliableDataIfNewerExists: false
        }, "Every link transition must survive reliable delivery.");

        var recipient = new ClientUpdateManager { Transport = new CapturingTransport(legacy) };
        var dispatcher = new PendingDispatcher();
        var handlers = new PacketManager(dispatcher);
        var seen = new List<(ushort, bool, int)>();
        handlers.RegisterClientUpdatePacketHandler<LinkStatus>(ClientUpdatePacketId.LinkStatus,
            status => seen.Add((status.PlayerId, status.Stalled, status.Seconds)));
        Receive(recipient, handlers, wire.Frames[^1]);
        Receive(recipient, handlers, wire.Frames[^1]);
        recipient.BeginQuickEpoch(8);
        dispatcher.Drain();
        Require(seen.SequenceEqual([(Sender, true, 0), (OtherSender, true, 2), (Sender, false, 5)]),
            "Link changes must dispatch once in batch order across quick loads with nonnegative rounded seconds.");
    }

    private static void CheckConnectionUpdates() {
        Require(Enum.GetName((ServerUpdatePacketId) 23) == "Chat" &&
                Enum.GetName((ClientUpdatePacketId) 27) == "Chat",
            "Room chat needs dedicated uplink and downlink slots without reusing old message IDs.");
        Require(Enum.GetValues<ServerUpdatePacketId>()[8] == ServerUpdatePacketId.Reserved11 &&
                Enum.GetValues<ClientUpdatePacketId>()[14] == ClientUpdatePacketId.LinkStatus,
            "The existing bit positions of subsequent updates must not shift.");
        var uplink = new ServerUpdatePacket();
        uplink.SetSendingPacketData(ServerUpdatePacketId.Reserved11, new EmptyData());
        Require(!Accepted(uplink, new ServerUpdatePacket()), "The reserved uplink must reject the entire payload.");
        var settings = new ServerUpdatePacket();
        settings.SetSendingPacketData(ServerUpdatePacketId.Reserved13, new ServerSettingsUpdate {
            ServerSettings = new production::SSMP.Game.Settings.ServerSettings { CoopActions = false, DisplayNames = false }
        });
        Require(!Accepted(settings, new ServerUpdatePacket()), "Clients must not be able to push room rules.");
        Require(ModVersion.HandshakeVersion != $"{ModVersion.Short}-33mr" &&
                ModVersion.HandshakeVersion != $"{ModVersion.Short}-21mr" &&
                ModVersion.HandshakeVersion != $"{ModVersion.Short}-22mr", "Incompatible room protocols must not mix.");
        foreach (var reason in new[] { 0, 1, 2 }) {
            var downlink = new ClientUpdatePacket();
            downlink.SetSendingPacketData(ClientUpdatePacketId.ServerClientDisconnect,
                new ServerClientDisconnect { Reason = (DisconnectReason) reason });
            Require(Accepted(downlink, new ClientUpdatePacket()) == (reason == 0),
                "Only server shutdown may disconnect a peer.");
        }

        static bool Accepted<TId>(UpdatePacket<TId> outgoing, UpdatePacket<TId> incoming) where TId : Enum {
            var raw = new Packet();
            outgoing.CreatePacket(raw);
            var bytes = raw.ToArray();
            byte[]? leftover = null;
            var frame = PacketManager.HandleReceivedData(bytes, bytes.Length, ref leftover).Single();
            return incoming.ReadPacket(frame);
        }
    }

    private static void CheckSaveUpdateDecoding() {
        var source = new CoopSaveUpdate {
            Records = ["boss"], ItemScenes = ["room"], ItemIds = ["key"], FlagNames = ["flag"], FlagValues = [7],
            WishNames = ["wish"], WishValues = [3], Amounts = [2], Values = [1.5f], Names = ["name"],
            Bytes = [4, 5], Order = 17
        };
        var batch = new Packet();
        var outgoing = new PacketDataCollection<CoopSaveUpdate>();
        outgoing.DataInstances.Add(source);
        outgoing.DataInstances.Add(new CoopSaveUpdate());
        outgoing.WriteData(batch);
        var bytes = batch.ToArray();
        var incoming = new CoopSaveUpdateCollection();
        incoming.ReadData(new Packet(bytes, 0, bytes.Length));

        var filled = (CoopSaveUpdate) incoming.DataInstances[0];
        var empty = (CoopSaveUpdate) incoming.DataInstances[1];
        var forwarded = (CoopSaveUpdate) filled.ForwardedTo(null);
        var emptyPacket = new Packet();
        empty.WriteData(emptyPacket);
        var emptyBytes = emptyPacket.ToArray();
        filled.ReadData(new Packet(emptyBytes, 0, emptyBytes.Length));
        Require(filled.FlagValues.Count == 0 && filled.Names.Count == 0 && filled.Bytes.Length == 0,
            "Reading empty fields must replace a previous save update.");

        filled.FlagValues.Add(99);
        Require(empty.FlagValues.Count == 0 &&
                forwarded.Records.SequenceEqual(["boss"]) && forwarded.ItemScenes.SequenceEqual(["room"]) &&
                forwarded.ItemIds.SequenceEqual(["key"]) && forwarded.FlagNames.SequenceEqual(["flag"]) &&
                forwarded.FlagValues.SequenceEqual([7]) && forwarded.WishNames.SequenceEqual(["wish"]) &&
                forwarded.WishValues.SequenceEqual([3]) && forwarded.Amounts.SequenceEqual([2]) &&
                forwarded.Values.SequenceEqual([1.5f]) && forwarded.Names.SequenceEqual(["name"]) &&
                forwarded.Bytes.SequenceEqual(new byte[] { 4, 5 }) && forwarded.Order == 17,
            "Decoded events and earlier forwarded views must keep their own payload after another read.");
    }

    private static void CheckSearchRoundVariables() {
        var search = new CreatureSearchRound<string>("find", 1, uint.MaxValue);
        search.RecordLoopStep("find", "ray");
        search.RecordLoopStep("ray", "find");
        var reads = 0;
        IEnumerable<string> ReadVariables(string state) {
            reads++;
            return [state, "shared"];
        }

        search.Collect("ray", ReadVariables);
        for (var i = 0; i < 990; i++) {
            search.Visit("find", "ray", ReadVariables);
            search.Visit("ray", "find", ReadVariables);
        }

        search.Collect("cancel", ReadVariables);
        Require(reads == 3 && search.Rounds == 992 && search.Worked.SetEquals(["find", "ray", "cancel", "shared"]),
            "Search compaction must collect each state's variables once and keep the exit data.");
        Require(search.CanContinue(1, uint.MaxValue, "find", "ray") &&
                !search.CanContinue(2, uint.MaxValue, "find", "ray") && !search.CanContinue(1, 0, "find", "ray"),
            "A new frame or interleaved event must end a search's silent steps.");
        Require(!search.CanContinue(1, uint.MaxValue, "ray", "wait") &&
                !search.CanContinue(1, uint.MaxValue, "find", "find"),
            "A previously unseen transition must be published, even when it leads to a known search state.");
        search.Ended = true;
        Require(!search.CanContinue(1, uint.MaxValue, "find", "ray"),
            "A completed search cannot start suppressing steps again.");
    }

    private static void CheckSearchWaits() {
        foreach (var type in new[] { "Wait", "WaitRandom", "RandomWait", "NextFrameEvent", "WaitForHeroInPosition" }) {
            Require(CreatureSearchAction.CanWait(type), $"{type} must end silent searching before entering its state.");
        }

        Require(CreatureSearchAction.CanWait("SendEvent", delay: 0.1f) &&
                CreatureSearchAction.CanWait("SendEvent", variableDelay: true) &&
                CreatureSearchAction.CanWait("SendEvent", repeats: true),
            "Delayed, variable-delay and repeating events must end silent searching.");
        Require(!CreatureSearchAction.CanWait("SendEvent") && !CreatureSearchAction.CanWait("RayCast2d"),
            "An immediate event or a ray cast can stay in an observed search loop.");
    }

    private static void CheckSearchReplacement(bool interveningHit, bool flushRound, ushort[]? roomTargets = null) {
        var wire = new CapturingTransport(legacy: false);
        var sender = new ClientUpdateManager { Transport = wire, SupportsRoomTargets = roomTargets != null };
        SetField(sender, "_coopOrder", uint.MaxValue - 2);

        sender.SetCoopSaveUpdate(SearchStep("first"), roomTargets);
        sender.SetCoopSaveUpdate(SearchStep("retry"), roomTargets);
        var retryOrder = sender.CoopEventOrder;
        if (flushRound) {
            Flush(sender);
        }

        if (interveningHit) {
            sender.SetCoopHitUpdate(new CoopHitUpdate { Path = "hit" });
        }

        Require(sender.TryTakeBackCoopSaveUpdates(1, retryOrder) != interveningHit,
            "Only a search with no intervening co-op event may take back its pending step.");
        sender.SetCoopSaveUpdate(SearchStep("exit"), roomTargets);
        Flush(sender);

        var events = new List<(uint Order, string Name)>();
        var packets = new PacketManager();
        var epoch = new QuickEpochFence();
        packets.RegisterServerUpdatePacketHandler<CoopSaveUpdate>(ServerUpdatePacketId.CoopSaveUpdate, (_, save) =>
            events.Add((save.Order, save.ObjectPath)));
        packets.RegisterServerUpdatePacketHandler<CoopHitUpdate>(ServerUpdatePacketId.CoopHitUpdate, (_, hit) =>
            events.Add((hit.Order, hit.Path)));
        foreach (var bytes in wire.Frames) {
            foreach (var packet in Read<ServerUpdatePacket, ServerUpdatePacketId>(bytes)) {
                packets.HandleServerUpdatePacket(Sender, packet, epoch);
            }
        }

        var expected = new List<(uint, string)> { (uint.MaxValue - 1, "first") };
        if (interveningHit || flushRound) {
            expected.Add((uint.MaxValue, "retry"));
        }

        if (interveningHit) {
            expected.Add((0, "hit"));
        }

        expected.Add((interveningHit ? 1u : 0u, "exit"));
        Require(events.SequenceEqual(expected), "Search replacement must preserve event order, gaps and flushed steps.");

        static CoopSaveUpdate SearchStep(string name) => new() {
            Kind = CoopSaveUpdateKind.OwnCreature, ObjectPath = name
        };
    }

    private static void ForwardHitHitDeath(bool legacy, bool splitAtSource) {
        var uplink = new CapturingTransport(legacy);
        var downlink = new CapturingTransport(legacy);
        var sender = new ClientUpdateManager { Transport = uplink };
        var server = new ServerUpdateManager { Transport = downlink };
        var recipient = new ClientUpdateManager { Transport = new CapturingTransport(legacy) };
        var serverPackets = new PacketManager();
        var dispatcher = new PendingDispatcher();
        var clientPackets = new PacketManager(dispatcher);
        var expected = new (ushort, uint, string)[] {
            (Sender, uint.MaxValue - 1, "hit1"),
            (Sender, uint.MaxValue, "hit2"),
            (Sender, 0, "death")
        };
        var seenByServer = new List<(ushort, uint, string)>();
        var seenByRecipient = new List<(ushort, uint, string)>();

        serverPackets.RegisterServerUpdatePacketHandler<CoopHitUpdate>(ServerUpdatePacketId.CoopHitUpdate, (id, hit) => {
            seenByServer.Add((id, hit.Order, hit.Path));
            hit.PlayerId = id;
            server.AddCoopHitUpdateData(hit);
            Flush(server);
        });
        serverPackets.RegisterServerUpdatePacketHandler<CoopSaveUpdate>(
            ServerUpdatePacketId.CoopSaveUpdate, (id, save) => {
                seenByServer.Add((id, save.Order, save.ObjectPath));
                save.PlayerId = id;
                server.AddCoopSaveUpdateData(save);
                Flush(server);
            }
        );
        Capture(clientPackets, seenByRecipient);

        SetField(sender, "_coopOrder", uint.MaxValue - 2);
        SetField(sender, "_lastReliableSent", (ushort) (ushort.MaxValue - 1));
        SetField(server, "_lastReliableTaken", (ushort) (ushort.MaxValue - 1));
        SetField(server, "_lastReliableSent", (ushort) (ushort.MaxValue - 1));
        SetField(recipient, "_lastReliableTaken", (ushort) (ushort.MaxValue - 1));

        sender.SetCoopHitUpdate(new CoopHitUpdate { PlayerId = Sender, Path = "hit1" });
        sender.SetCoopHitUpdate(new CoopHitUpdate { PlayerId = OtherSender, Path = "hit2" });
        if (splitAtSource) {
            Flush(sender);
        }
        if (legacy && splitAtSource) {
            sender.RequestRoomPause(7);
            Flush(sender);
        }
        sender.SetCoopSaveUpdate(new CoopSaveUpdate {
            PlayerId = OtherSender,
            Kind = CoopSaveUpdateKind.CreatureDeath,
            ObjectPath = "death"
        });
        Flush(sender);

        var pausesSeen = 0;
        serverPackets.RegisterServerUpdatePacketHandler<RoomPauseRequest>(
            ServerUpdatePacketId.RoomPauseRequest, (_, _) => pausesSeen++
        );
        if (legacy && splitAtSource) {
            var pause = Read<ServerUpdatePacket, ServerUpdatePacketId>(uplink.Frames[1]).Single();
            Require((pause.Numbering & NumberingFlags.Numbered) == 0,
                "Legacy pause requests should keep their own reliability.");
        }

        foreach (var wire in OvertakeAndDuplicate(uplink.Frames)) {
            var packet = Read<ServerUpdatePacket, ServerUpdatePacketId>(wire).Single();
            server.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(packet);
            foreach (var ready in server.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(packet)) {
                serverPackets.HandleServerUpdatePacket(Sender, ready, server.QuickEpoch);
            }
        }

        Require(seenByServer.SequenceEqual(expected), $"Server changed order, legacy={legacy}, split={splitAtSource}.");
        Require(pausesSeen == (legacy && splitAtSource ? 1 : 0), "Legacy ordinary delivery must still deduplicate.");
        Require(downlink.Frames.Count == 3, "Forwarding should have split all three events across updates.");

        foreach (var wire in OvertakeAndDuplicate(downlink.Frames)) {
            Receive(recipient, clientPackets, wire);
        }
        dispatcher.Drain();

        Require(seenByRecipient.SequenceEqual(expected),
            $"Recipient changed order, legacy={legacy}, split={splitAtSource}.");
    }

    private static void DispatchMixedSenders(int directLimit = 0) {
        var wire = new CapturingTransport(legacy: false) { ActiveDatagramLimit = directLimit };
        var server = new ServerUpdateManager { Transport = wire };
        var recipient = new ClientUpdateManager { Transport = new CapturingTransport(legacy: false) };
        var dispatcher = new PendingDispatcher();
        var clientPackets = new PacketManager(dispatcher);
        var seen = new List<(ushort Player, uint Order, string Event)>();
        Capture(clientPackets, seen);

        server.AddCoopHitUpdateData(new CoopHitUpdate { PlayerId = Sender, Order = uint.MaxValue - 1, Path = "hit1" });
        server.AddCoopSaveUpdateData(new CoopSaveUpdate { PlayerId = OtherSender, Order = 3, ObjectPath = "save" });
        server.AddCoopHitUpdateData(new CoopHitUpdate { PlayerId = Sender, Order = uint.MaxValue, Path = "hit2" });
        server.AddCoopHitUpdateData(new CoopHitUpdate { PlayerId = OtherSender, Order = 50, Path = "hit" });
        server.AddCoopSaveUpdateData(new CoopSaveUpdate {
            PlayerId = Sender, Order = 0, Kind = CoopSaveUpdateKind.CreatureDeath, ObjectPath = "death"
        });
        Flush(server);
        foreach (var bytes in OvertakeAndDuplicate(wire.Frames)) Receive(recipient, clientPackets, bytes);
        dispatcher.Drain();

        Require(seen.Where(item => item.Player == Sender).Select(item => item.Event).SequenceEqual(["hit1", "hit2", "death"]),
            "A mixed forwarded packet put death before its hits.");
        Require(seen.Where(item => item.Player == OtherSender).Select(item => item.Event).SequenceEqual(["save", "hit"]),
            "The recipient must sort within each sender's independent counter.");
        Require(seen[0].Player == OtherSender, "Reordering one sender must preserve the other sender's slots.");
    }

    private static void RetransmitLegacyGap() {
        var outbound = new CapturingTransport(legacy: true);
        var sender = new ServerUpdateManager { Transport = outbound };
        var recipient = new ClientUpdateManager { Transport = new CapturingTransport(legacy: true) };
        var dispatcher = new PendingDispatcher();
        var clientPackets = new PacketManager(dispatcher);
        var seen = new List<(ushort, uint, string)>();
        Capture(clientPackets, seen);

        sender.AddCoopHitUpdateData(new CoopHitUpdate { PlayerId = Sender, Order = 1, Path = "hit" });
        Flush(sender);
        sender.AddCoopSaveUpdateData(new CoopSaveUpdate {
            PlayerId = Sender, Order = 2, Kind = CoopSaveUpdateKind.CreatureDeath, ObjectPath = "death"
        });
        Flush(sender);

        Receive(recipient, clientPackets, outbound.Frames[1]);
        dispatcher.Drain();
        Require(seen.Count == 0, "The death must wait for the missing hit.");

        ExpireReliableFrames(sender);
        outbound.Frames.Clear();
        Flush(sender);

        foreach (var wire in outbound.Frames) {
            Receive(recipient, clientPackets, wire);
        }
        dispatcher.Drain();
        Require(seen.SequenceEqual([(Sender, 1u, "hit"), (Sender, 2u, "death")]),
            "Replaying the missing UDP packet must release the later event once.");
    }

    private static void ExpireReliableFrames(object sender) {
        var kept = (System.Collections.IEnumerable) FindField(sender, "_keptToSendAgain").GetValue(sender)!;
        foreach (var frame in kept) {
            SetField(frame, "_sentAt", DateTime.UtcNow.AddSeconds(-6));
        }
    }

    private static void Capture(PacketManager manager, List<(ushort, uint, string)> seen) {
        manager.RegisterClientUpdatePacketHandler<CoopHitUpdate>(
            ClientUpdatePacketId.CoopHitUpdate, hit => seen.Add((hit.PlayerId, hit.Order, hit.Path))
        );
        manager.RegisterClientUpdatePacketHandler<CoopSaveUpdate>(
            ClientUpdatePacketId.CoopSaveUpdate, save => seen.Add((save.PlayerId, save.Order, save.ObjectPath))
        );
    }

    private static void Receive(ClientUpdateManager recipient, PacketManager manager, byte[] wire) {
        foreach (var packet in Read<ClientUpdatePacket, ClientUpdatePacketId>(wire)) {
            recipient.OnReceivePacket<ClientUpdatePacket, ClientUpdatePacketId>(packet);
            foreach (var ready in recipient.TakeInOrder<ClientUpdatePacket, ClientUpdatePacketId>(packet)) {
                manager.HandleClientUpdatePacket(ready, recipient.QuickEpoch);
            }
        }
    }

    private static IEnumerable<byte[]> OvertakeAndDuplicate(List<byte[]> frames) =>
        frames.AsEnumerable().Reverse().SelectMany(frame => new[] { frame, frame });

    internal static IEnumerable<TPacket> Read<TPacket, TId>(byte[] wire)
        where TPacket : UpdatePacket<TId>, new()
        where TId : Enum {
        byte[]? leftover = null;
        var packets = PacketManager.HandleReceivedData(wire, wire.Length, ref leftover);
        Require(leftover == null && packets.Count > 0, "The complete wire data must contain framed update packets.");
        foreach (var raw in packets) {
            var packet = new TPacket();
            Require(packet.ReadPacket(raw), "The real update packet must round-trip over its wire format.");
            yield return packet;
        }
    }

    internal static void Flush(object manager) => manager.GetType().BaseType!
        .GetMethod("CreateAndSendPacket", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(manager, [false]);

    internal static void SetField(object target, string name, object value) => FindField(target, name).SetValue(target, value);

    private static FieldInfo FindField(object target, string name) {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = target.GetType();
        return type.GetField(name, Flags) ?? type.BaseType!.GetField(name, Flags)!;
    }

    private static void Require(bool condition, string message) {
        if (!condition) {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class PendingDispatcher : IPacketHandlerRegistryDispatcher {
        private readonly Queue<Action> _actions = new();

        public void Dispatch(Action action) => _actions.Enqueue(action);

        public void Drain() {
            while (_actions.TryDequeue(out var action)) {
                action();
            }
        }
    }

    internal sealed class CapturingTransport(bool legacy) : IReliableTransport, IDirectDatagramTransport,
        IEncryptedTransportClient, ITransportFragmentation {
        public System.Net.IPEndPoint? EndPoint => null;
        public bool IsLocal => false;
        public string ToDisplayString() => "capture";
        internal string Identity { get; init; } = "capture";
        public string GetUniqueIdentifier() => Identity;
        public int ActiveDatagramLimit { get; set; }
        public List<bool> ReliableWrites { get; } = [];
        public Action? AfterWrite { get; set; }
        public List<byte[]> Frames { get; } = [];
        public bool RequiresReliability => legacy;
        public bool RequiresSequencing => legacy;
        public int? Ping => null;
        public bool HandlesFragmentation { get; init; }
        public int MaxPacketSize => HandlesFragmentation
            ? UdpMessageFraming.DatagramLimit : ushort.MaxValue + sizeof(ushort);

        public event Action<byte[], int>? DataReceivedEvent;
        internal void Receive(byte[] data) => DataReceivedEvent?.Invoke(data, data.Length);

        public void Connect(string address, int port) { }
        public void Disconnect() { }

        public void Send(byte[] buffer, int offset, int length) => Capture(buffer, offset, length, false);
        public void SendReliable(byte[] buffer, int offset, int length) => Capture(buffer, offset, length, true);

        private void Capture(byte[] buffer, int offset, int length, bool reliable) {
            if (HandlesFragmentation) {
                var receiver = new UdpMessageFraming();
                byte[]? message = null;
                new UdpMessageFraming().Send(buffer, offset, length, MaxPacketSize, (data, start, size) => {
                    message = receiver.Receive(data.AsSpan(start, size), 0);
                });
                Frames.Add(message ?? throw new InvalidOperationException("Incomplete UDP message."));
            } else {
                Frames.Add(buffer.AsSpan(offset, length).ToArray());
            }
            ReliableWrites.Add(reliable);
            AfterWrite?.Invoke();
        }
    }
}
