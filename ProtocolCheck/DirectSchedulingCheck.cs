extern alias production;

using System.Reflection;
using production::SSMP.Game.Client.Save;
using production::SSMP.Math;
using production::SSMP.Networking;
using production::SSMP.Networking.Client;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Networking.Packet.Update;
using production::SSMP.Networking.Server;
using production::SSMP.Networking.Transport.UDP;

namespace ProtocolCheck;

internal static partial class CoopEventOrderCheck {
    private const int DirectLimit = UdpMessageFraming.SingleDatagramPayloadLimit;

    public static void RunDirectScheduling() {
        foreach (var split in new[] { false, true }) {
            CheckInterruptedReplay(split, fail: true, ackOld: false);
            CheckInterruptedReplay(split, fail: true, ackOld: true);
            CheckInterruptedReplay(split, fail: false, ackOld: true);
        }
        foreach (var size in new[] { 65494, 65495, 65500 }) {
            CheckUdpResendBoundary(size, 0);
            CheckUdpResendBoundary(size - 8, 42);
        }
        CheckOrderedMovementBacklog(false, 0);
        CheckOrderedMovementBacklog(true, 0);
        CheckOrderedMovementBacklog(false, DirectLimit);
        CheckFullQuickSession();
        CheckReconnectPacing();
        foreach (var udp in new[] { false, true }) {
            CheckBacklog(udp, 0, 67);
            CheckBacklog(udp, 0, 68);
            CheckBacklog(udp, 0, 72);
            CheckForwardedBacklog(udp, 0);
        }
        CheckForwardedBacklog(false, 0, 800);
        CheckBacklog(false, DirectLimit, 72);
        CheckForwardedBacklog(false, DirectLimit);
        CheckOverflowBoundaries();
        CheckOverflowResends();
        CheckOverflowCollections();
        CheckInterruptedSplit();
        CheckInvalidEvent();
        CheckDirectMixedTraffic();
        DispatchMixedSenders(DirectLimit);
        CheckForwardedCombatOrder();
        CheckDirectBoundary();
        CheckAckDuringSend();
        CheckWorldProgressParts();
        CheckDirectBarriers();
        CheckDownstreamMovement();
        Console.WriteLine("Steam direct scheduling passed: real frames, byte limit, combat order, fair bulk, " +
                          "sequence wrap, ACK, replay, epoch, scene reentry, oversized relay and UDP updates.");
    }

    private static void CheckReconnectPacing() {
        var sender = new ClientUpdateManager { Transport = new CapturingTransport(true) };
        var interval = sender.CurrentSendRate;
        var estimate = new RttEstimate();
        estimate.Add(650);
        SetField(FindField(sender, "_rttTracker").GetValue(sender)!, "_estimate", estimate);
        sender.OnReceivePacket<ClientUpdatePacket, ClientUpdatePacketId>(new ClientUpdatePacket());
        Require(sender.CurrentSendRate > interval, "A congested connection must first slow down.");

        sender.Transport = new CapturingTransport(false);
        sender.Reset();
        var afterCongestion = sender.CurrentSendRate;
        SetField(sender, "_transportRenewSession", (Func<bool>) (() => true));
        Require(Call("RenewLink") && Call("HeldAfterRenewal"), "A renewed link must wait within its session.");
        sender.Transport = new CapturingTransport(true);
        sender.Reset();
        var held = Call("HeldAfterRenewal");
        Require(afterCongestion == interval && !held,
            $"A new session inherited old pacing: interval {afterCongestion} ms, held {held}.");

        bool Call(string name) => (bool) typeof(ClientUpdateManager).BaseType!
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(sender, null)!;
    }

    private static CoopSaveUpdate HostPart(int part, ushort total = 20) => new() {
        Kind = CoopSaveUpdateKind.HostSave, Key = 11, Part = (ushort) part, PartCount = total,
        Bytes = Enumerable.Repeat((byte) part, 900).ToArray()
    };

    private static void CheckBacklog(bool udp, int limit, ushort total) {
        var wire = new CapturingTransport(udp) { ActiveDatagramLimit = limit, HandlesFragmentation = udp };
        var sender = new ClientUpdateManager { Transport = wire };
        var ackWire = new CapturingTransport(udp);
        var other = new ServerUpdateManager { Transport = ackWire };
        var barrier = total == 72;
        if (barrier) {
            sender.BeginQuickEpoch(42);
            other.BeginQuickEpoch(42);
            sender.SetLeftScene("arena");
            sender.SetEnterSceneData("cave", Vector2.Zero, true, 0, 1);
            sender.UpdatePlayerPosition(new Vector2(2, 3), Vector2.Zero);
            sender.SetCoopCheckUpdate(new CoopCheckUpdate { Kind = CoopCheckKind.Attacks, Data = new byte[24] });
        }
        for (var i = 0; i < total; i++) {
            sender.SetCoopSaveUpdate(HostPart(i, total));
        }
        sender.SetCoopHitUpdate(new CoopHitUpdate { Scene = "arena", Path = "enemy", Took = 7 });
        if (barrier) {
            sender.SetCoopSaveUpdate(new CoopSaveUpdate { Kind = CoopSaveUpdateKind.CreatureDeath });
        }
        wire.AfterWrite = () => sender.OnReceivePacket<ClientUpdatePacket, ClientUpdatePacketId>(
            new ClientUpdatePacket { Sequence = (ushort) (100 + wire.Frames.Count) });
        Flush(sender);
        var scenario = $"UDP={udp}, limit={limit}, parts={total}";
        Require(wire.Frames.Count > 0, $"The first turn silently lost the save and hit: {scenario}.");
        if (total == 67) {
            Require(wire.Frames.Single().Length == 64732,
                $"Expected a 64732-byte mixed frame, got {wire.Frames[0].Length}.");
        }
        if (limit > 0) {
            Require(wire.Frames.Count <= 8, "A split barrier exceeded the direct send budget.");
            for (var i = 0; i < 10; i++) {
                Flush(sender);
            }
            Require(wire.Frames.All(b => b.Length <= limit), "The oversized barrier bypassed direct scheduling.");
        }
        wire.AfterWrite = null;
        List<ServerUpdatePacket> Payloads() => wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>)
            .Where(f => f.HasPayload).ToList();
        var frames = Payloads();
        for (var i = 0; i < frames.Count; i++) {
            var frame = frames[i];
            Require(frame.Sequence == i && frame.ReliableNumber == i + 1 &&
                    (frame.Numbering & NumberingFlags.Numbered) != 0 && (i == 0 || frame.Ack == 100 + i) &&
                    frame.QuickEpoch == (barrier ? 42ul : 0ul), $"Numbering, ACK or epoch lost: {scenario}.");
        }
        if (barrier) {
            var first = frames[0].GetPacketData();
            Require(first.ContainsKey(ServerUpdatePacketId.PlayerLeaveScene) &&
                    first.ContainsKey(ServerUpdatePacketId.PlayerEnterScene) &&
                    first.ContainsKey(ServerUpdatePacketId.PlayerUpdate) &&
                    frames[^1].GetPacketData().ContainsKey(ServerUpdatePacketId.CoopCheckUpdate),
                $"Room and check must bracket the events: {scenario}.");
        }

        var packets = new PacketManager();
        var combat = new List<string>();
        var saved = new List<int>();
        packets.RegisterServerUpdatePacketHandler<CoopHitUpdate>(ServerUpdatePacketId.CoopHitUpdate,
            (_, hit) => combat.Add($"hit{hit.Took}"));
        packets.RegisterServerUpdatePacketHandler<CoopSaveUpdate>(ServerUpdatePacketId.CoopSaveUpdate, (_, save) => {
            if (save.Kind == CoopSaveUpdateKind.HostSave) {
                Require(save.Bytes.Length == 900 && save.Bytes.All(b => b == save.Part) && save.PartCount == total,
                    "A save part changed during the split.");
                saved.Add(save.Part);
            } else {
                combat.Add(save.Kind.ToString());
            }
        });
        void Deliver(ServerUpdatePacket frame) {
            other.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(frame);
            foreach (var ready in other.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(frame)) {
                packets.HandleServerUpdatePacket(Sender, ready, other.QuickEpoch);
            }
        }
        foreach (var frame in frames.Skip(1).Reverse()) {
            Deliver(frame);
        }
        Require(saved.Count == 0 && combat.Count == 0, "The missing first frame must hold later reliable events.");
        sender.ReplayUnacknowledgedOnNextAck();
        Flush(other);
        sender.TakeInOrder<ClientUpdatePacket, ClientUpdatePacketId>(
            Read<ClientUpdatePacket, ClientUpdatePacketId>(ackWire.Frames.Single()).Single());
        wire.Frames.Clear();
        Flush(sender);
        var replay = Payloads();
        Require(replay.Select(f => (f.Sequence, f.ReliableNumber)).SequenceEqual(
            frames.Select(f => (f.Sequence, f.ReliableNumber))), $"Missing original frames on replay: {scenario}.");
        foreach (var frame in replay.Concat(frames)) {
            Deliver(frame);
        }
        Require(saved.SequenceEqual(Enumerable.Range(0, total)) &&
                combat.SequenceEqual(barrier ? ["hit7", "CreatureDeath"] : ["hit7"]),
            $"Replay must deliver all parts and ordered combat exactly once: {scenario}.");
    }

    private static void CheckForwardedBacklog(bool udp, int limit, ushort total = 72) {
        var wire = new CapturingTransport(udp) { ActiveDatagramLimit = limit, HandlesFragmentation = udp };
        var server = new ServerUpdateManager { TransportClient = wire };
        server.AddPlayerLeaveSceneData(Sender, "arena");
        server.AddPlayerEnterSceneData(Sender, "arena", Vector2.Zero, true, 0);
        server.AddPlayerRoomData(Sender, "arena", PlayerUpdateType.None);
        for (var i = 0; i < total; i++) {
            var part = HostPart(i, total);
            part.FsmName = "gzip";
            part.PlayerId = Sender;
            part.Order = (uint) i;
            server.AddCoopSaveUpdateData(part);
        }
        server.AddCoopHitUpdateData(new CoopHitUpdate { PlayerId = Sender, Order = total, Path = "hit" });
        server.AddCoopSaveUpdateData(new CoopSaveUpdate {
            PlayerId = Sender, Order = total + 1u, Kind = CoopSaveUpdateKind.CreatureDeath, ObjectPath = "death"
        });
        server.AddCoopCheckUpdateData(new CoopCheckUpdate { Kind = CoopCheckKind.Attacks, Data = new byte[24] });
        Flush(server);
        Require(wire.Frames.Count > 0, $"Downstream barrier lost all records: UDP={udp}, limit={limit}.");
        if (limit > 0) {
            for (var i = 0; i < 10; i++) {
                Flush(server);
            }
            Require(wire.Frames.All(b => b.Length <= limit), "Oversized downstream barrier bypassed the direct limit.");
        }
        var first = Read<ClientUpdatePacket, ClientUpdatePacketId>(wire.Frames[0]).Single().GetPacketData();
        Require(first.ContainsKey(ClientUpdatePacketId.PlayerEnterScene) &&
                first.ContainsKey(ClientUpdatePacketId.PlayerLeaveScene) &&
                first.ContainsKey(ClientUpdatePacketId.PlayerRoom),
            "A split separated the reentry from its room declaration.");
        var recipient = new ClientUpdateManager { Transport = new CapturingTransport(udp) };
        var dispatcher = new PendingDispatcher();
        var handlers = new PacketManager(dispatcher);
        var seen = new List<(ushort Player, uint Order, string Name)>();
        Capture(handlers, seen);
        foreach (var bytes in OvertakeAndDuplicate(wire.Frames)) {
            Receive(recipient, handlers, bytes);
        }
        dispatcher.Drain();
        Require(seen.Where(e => e.Name == "").Select(e => (int) e.Order).SequenceEqual(Enumerable.Range(0, total)) &&
                seen.Where(e => e.Name != "").Select(e => e.Name).SequenceEqual(["hit", "death"]),
            "The forwarded save parts or hit and death were lost, reordered or repeated.");
    }

    private static void CheckOverflowBoundaries() {
        var wire = new CapturingTransport(false);
        var sender = new ClientUpdateManager { Transport = wire };
        sender.BeginQuickEpoch(7);
        void Send(int padding) {
            wire.Frames.Clear();
            sender.UpdatePlayerPosition(Vector2.Zero, Vector2.Zero);
            sender.SetCoopSaveUpdate(HostPart(0, 1));
            sender.SetCoopHitUpdate(new CoopHitUpdate { Path = "山谷", Hit = new byte[padding] });
            Flush(sender);
        }
        Send(0);
        var extra = ushort.MaxValue + sizeof(ushort) - wire.Frames.Single().Length;
        Send(extra);
        Require(wire.Frames.Single().Length == ushort.MaxValue + sizeof(ushort), "The last legal byte must fit.");
        Send(extra + 1);
        var split = wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>).ToArray();
        Require(split.Length == 3 && split[0].GetPacketData().ContainsKey(ServerUpdatePacketId.PlayerUpdate) &&
                (split[0].Numbering & NumberingFlags.Numbered) == 0 &&
                split[1].GetPacketData().ContainsKey(ServerUpdatePacketId.CoopHitUpdate) &&
                split[2].GetPacketData().ContainsKey(ServerUpdatePacketId.CoopSaveUpdate),
            "One byte over must send independent movement and combat ahead of bulk.");

        wire.Frames.Clear();
        for (var i = 0; i < 72; i++) {
            sender.SetCoopSaveUpdate(HostPart(i, 72));
        }
        sender.SetCoopSaveUpdate(new CoopSaveUpdate { Kind = CoopSaveUpdateKind.QuickSession });
        sender.SetCoopHitUpdate(new CoopHitUpdate());
        wire.AfterWrite = () => sender.BeginQuickEpoch(8);
        Flush(sender);
        var kept = wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>).ToArray();
        Require(kept.Length == 2 && kept[0].QuickEpoch == 7 && kept[1].QuickEpoch == 8 &&
                kept[1].ReliableNumber == kept[0].ReliableNumber + 1 &&
                ((RawPacketDataCollection) kept[1].GetPacketData()[ServerUpdatePacketId.CoopSaveUpdate])
                .DataInstances.Single() is CoopSaveUpdate { Kind: CoopSaveUpdateKind.QuickSession },
            "Only quick control can cross a load during the split, without leaving a gap.");
    }

    private static void CheckOverflowResends() {
        var wire = new CapturingTransport(true) { HandlesFragmentation = true };
        var sender = new ClientUpdateManager { Transport = wire };
        var other = new ServerUpdateManager { Transport = new CapturingTransport(true) };
        SetField(sender, "_localSequence", (ushort) 10);
        for (ushort sequence = 8; sequence < 10; sequence++) {
            var old = new ServerUpdatePacket { Sequence = sequence };
            var checks = new PacketDataCollection<CoopCheckUpdate>();
            checks.DataInstances.Add(new CoopCheckUpdate { Kind = CoopCheckKind.Detail, Data = new byte[33000] });
            old.SetSendingPacketData(ServerUpdatePacketId.CoopCheckUpdate, checks);
            sender.ResendReliableData(old);
        }
        sender.SetCoopHitUpdate(new CoopHitUpdate { Took = 7 });
        Flush(sender);
        other.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(new ServerUpdatePacket { Sequence = 8 });
        var delivered = new List<ServerUpdatePacket>();
        foreach (var frame in wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>)) {
            other.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(frame);
            delivered.AddRange(other.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(frame));
        }
        Require(delivered.Count == 3 && delivered.All(f => (f.Numbering & NumberingFlags.Numbered) != 0) &&
                delivered.Count(f => f.GetPacketData().ContainsKey(ServerUpdatePacketId.CoopCheckUpdate)) == 1 &&
                delivered.Count(f => f.GetPacketData().ContainsKey(ServerUpdatePacketId.CoopHitUpdate)) == 1,
            "Legacy resends must retain their original sequence for deduplication beside new hits.");
    }

    private static void CheckOverflowCollections() {
        var wire = new CapturingTransport(true) { HandlesFragmentation = true };
        var sender = new ClientUpdateManager { Transport = wire };
        for (var i = 0; i < 72; i++) {
            sender.SetBattleSceneUpdate(new BattleSceneUpdate { Path = new string('a', 920) });
            sender.SetBossRoomUpdate(new BossRoomUpdate { DialogueText = new string('b', 920) });
            sender.SetCoopCheckUpdate(new CoopCheckUpdate { Kind = CoopCheckKind.Attacks, Data = new byte[920] });
        }
        sender.SetCoopHitUpdate(new CoopHitUpdate { Took = 7 });
        Flush(sender);
        var records = wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>)
            .SelectMany(p => p.GetPacketData().Values.Cast<RawPacketDataCollection>())
            .SelectMany(c => c.DataInstances).ToList();
        Require(records.Count == 217 && records.Take(72).All(d => d is BattleSceneUpdate) &&
                records.Skip(72).Take(72).All(d => d is BossRoomUpdate) && records[144] is CoopHitUpdate { Took: 7 } &&
                records.Skip(145).All(d => d is CoopCheckUpdate),
            "Large battle, boss or check collections were dropped.");
    }

    private static void CheckInterruptedSplit() {
        var wire = new CapturingTransport(false);
        var sender = new ClientUpdateManager { Transport = wire };
        for (var i = 0; i < 72; i++) {
            sender.SetCoopSaveUpdate(HostPart(i, 72));
        }
        sender.SetLeftScene("arena");
        sender.SetCoopHitUpdate(new CoopHitUpdate { Took = 7 });
        wire.AfterWrite = () => throw new IOException("Simulated write failure");
        try {
            Flush(sender);
            throw new InvalidOperationException("Expected the transport write to fail.");
        } catch (TargetInvocationException e) when (e.InnerException is IOException) {
            wire.AfterWrite = null;
        }
        sender.SetCoopSaveUpdate(new CoopSaveUpdate { Kind = CoopSaveUpdateKind.CreatureDeath });
        Flush(sender);
        var events = wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>)
            .SelectMany(p => p.GetPacketData().Values.OfType<RawPacketDataCollection>())
            .SelectMany(c => c.DataInstances).ToList();
        Require(events.Count == 74 && events[0] is CoopHitUpdate { Took: 7 } &&
                events[^1] is CoopSaveUpdate { Kind: CoopSaveUpdateKind.CreatureDeath },
            "A transport failure discarded the rest of a split or let newer events overtake it.");
    }

    private static void CheckInterruptedReplay(bool split, bool fail, bool ackOld) {
        var wire = new CapturingTransport(false);
        var sender = new ClientUpdateManager { Transport = wire };
        var ackWire = new CapturingTransport(false);
        var other = new ServerUpdateManager { Transport = ackWire };
        sender.SetCoopHitUpdate(new CoopHitUpdate { Took = 4 });
        Flush(sender);
        void Ack() {
            Flush(other);
            var ack = Read<ClientUpdatePacket, ClientUpdatePacketId>(ackWire.Frames[^1]).Single();
            sender.TakeInOrder<ClientUpdatePacket, ClientUpdatePacketId>(ack);
            sender.TakeInOrder<ClientUpdatePacket, ClientUpdatePacketId>(ack);
        }
        sender.ReplayUnacknowledgedOnNextAck();
        Ack();
        if (split) {
            for (var i = 0; i < 72; i++) {
                sender.SetCoopSaveUpdate(HostPart(i, 72));
            }
        }
        sender.SetCoopHitUpdate(new CoopHitUpdate { Took = 7 });
        if (fail) {
            wire.AfterWrite = () => throw new IOException("Old replay interrupted");
        }
        try {
            Flush(sender);
            Require(!fail, "Expected the old replay to fail.");
        } catch (TargetInvocationException e) when (fail && e.InnerException is IOException) {
            wire.AfterWrite = null;
        }
        var replay = Read<ServerUpdatePacket, ServerUpdatePacketId>(wire.Frames[1]).ToArray();
        Require(replay.Length == 1 && replay[0].ReliableNumber == 1 && replay[0].Sequence == 0,
            "The previous replay included the newly prepared hit.");
        other.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(replay[0]);
        other.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(replay[0]);
        if (ackOld) {
            Ack();
        }
        sender.SetCoopSaveUpdate(new CoopSaveUpdate { Kind = CoopSaveUpdateKind.CreatureDeath });
        Flush(sender);
        var rest = wire.Frames.Skip(2).SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>).ToArray();
        var scenario = $"split={split}, failure={fail}, acknowledged={ackOld}";
        var start = ackOld ? 1 : 0;
        Require(rest.Length == (split ? 5 : 3) - start, $"Unexpected recovery frame count: {scenario}.");
        for (var i = 0; i < rest.Length; i++) {
            Require(rest[i].Sequence == i + start && rest[i].ReliableNumber == i + start + 1 &&
                    (rest[i].Numbering & NumberingFlags.Numbered) != 0,
                $"Replay lost or renumbered the current frame: {scenario}.");
        }
        var received = Enumerable.Reverse(rest).Concat(rest)
            .SelectMany(other.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>)
            .SelectMany(p => p.GetPacketData().Values.Cast<RawPacketDataCollection>())
            .SelectMany(c => c.DataInstances).ToArray();
        Require(received.Length == (split ? 74 : 2) && received[0] is CoopHitUpdate { Took: 7 } &&
                received[^1] is CoopSaveUpdate { Kind: CoopSaveUpdateKind.CreatureDeath } &&
                received.Skip(1).SkipLast(1).Cast<CoopSaveUpdate>().Select(s => (int) s.Part)
                    .SequenceEqual(Enumerable.Range(0, split ? 72 : 0)), $"Missing or duplicate events: {scenario}.");
        sender.ReplayUnacknowledgedOnNextAck();
        Ack();
        wire.Frames.Clear();
        Flush(sender);
        Require(!Read<ServerUpdatePacket, ServerUpdatePacketId>(wire.Frames.Single()).Single().HasPayload,
            "The final cumulative ACK did not release all replayed frames.");
    }

    private static void CheckUdpResendBoundary(int size, ulong epoch) {
        var wire = new CapturingTransport(true) { HandlesFragmentation = true };
        var sender = new ClientUpdateManager { Transport = wire };
        sender.BeginQuickEpoch(epoch);
        var data = Enumerable.Repeat((byte) 7, size).ToArray();
        sender.SetCoopCheckUpdate(new CoopCheckUpdate { Kind = CoopCheckKind.Detail, Data = data });
        Flush(sender);
        var original = Read<ServerUpdatePacket, ServerUpdatePacketId>(wire.Frames.Single()).Single();
        var length = wire.Frames.Single().Length;
        var numbered = (original.Numbering & NumberingFlags.Numbered) != 0;
        if (numbered) {
            SetField(sender, "_sendAgainNow", "test UDP loss");
        } else {
            sender.ResendReliableData(original);
        }
        wire.Frames.Clear();
        Flush(sender);
        var resent = wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>).Where(p => p.HasPayload)
            .ToArray();
        var scenario = $"detail={size}, epoch={epoch}";
        Require(resent.Length == 1 && resent[0].QuickEpoch == epoch &&
                ((RawPacketDataCollection) resent[0].GetPacketData()[ServerUpdatePacketId.CoopCheckUpdate])
                    .DataInstances.Single() is CoopCheckUpdate copy && copy.Data.SequenceEqual(data),
            $"Lost UDP resend at the frame limit: {scenario}.");
        Require(length == size + 37 + (epoch == 0 ? 0 : 8) && (length == 65531
                ? !numbered && resent[0].ContainsResentData && wire.Frames[0].Length == 65537 &&
                  (resent[0].Numbering & NumberingFlags.Numbered) == 0
                : numbered && resent[0].ReliableNumber == original.ReliableNumber &&
                  resent[0].Sequence == original.Sequence && wire.Frames[0].Length == length),
            $"Wrong UDP resend form: {scenario}.");
    }

    private static void CheckOrderedMovementBacklog(bool udp, int limit) {
        var wire = new CapturingTransport(udp) { ActiveDatagramLimit = limit, HandlesFragmentation = udp };
        var server = new ServerUpdateManager { TransportClient = wire };
        for (ushort id = 0; id < 200; id++) {
            var update = new PlayerUpdate();
            for (byte i = 0; i < 81; i++) {
                update.AnimationInfos.Add(new AnimationInfo { ClipId = id, Frame = i });
            }
            server.QueuePlayerUpdate(id, update, PlayerUpdateType.Animation);
        }
        server.AddPlayerLeaveSceneData(Sender, "arena");
        server.AddPlayerEnterSceneData(Sender, "arena", Vector2.Zero, true, 0);
        server.AddPlayerRoomData(Sender, "arena", PlayerUpdateType.None);
        server.SetSceneHostTransfer("arena");
        server.AddCoopHitUpdateData(new CoopHitUpdate { Took = 7 });
        Flush(server);
        var scenario = $"UDP={udp}, limit={limit}";
        var first = Read<ClientUpdatePacket, ClientUpdatePacketId>(wire.Frames[0]).Single().GetPacketData();
        Require(first.Count == 4 && first.ContainsKey(ClientUpdatePacketId.PlayerLeaveScene) &&
                first.ContainsKey(ClientUpdatePacketId.PlayerEnterScene) &&
                first.ContainsKey(ClientUpdatePacketId.PlayerRoom) &&
                first.ContainsKey(ClientUpdatePacketId.SceneHostTransfer),
            $"Movement backlog swallowed the room transition or host transfer: {scenario}.");
        if (limit > 0) {
            Require(wire.Frames.Count == 8, "The ordered movements must respect the direct send budget.");
            for (var i = 0; i < 8; i++) {
                Flush(server);
            }
            Require(wire.Frames.All(b => b.Length <= limit), "Direct movement exceeded the datagram limit.");
        }
        var frames = wire.Frames.SelectMany(Read<ClientUpdatePacket, ClientUpdatePacketId>).ToArray();
        Require(frames.All(f => (f.Numbering & NumberingFlags.Numbered) != 0) &&
                frames[^1].GetPacketData().ContainsKey(ClientUpdatePacketId.CoopHitUpdate),
            $"Movement must wait for the room change and precede the hit: {scenario}.");
        var recipient = new ClientUpdateManager { Transport = new CapturingTransport(udp) };
        var players = Enumerable.Reverse(frames).Concat(frames)
            .SelectMany(recipient.TakeInOrder<ClientUpdatePacket, ClientUpdatePacketId>).Skip(1).SkipLast(1)
            .SelectMany(p => ((RawPacketDataCollection) p.GetPacketData()[ClientUpdatePacketId.PlayerUpdate])
                .DataInstances.Cast<PlayerUpdate>()).ToArray();
        Require(players.Length == 200, $"Missing players: {scenario}.");
        for (var i = 0; i < players.Length; i++) {
            var player = players[i];
            Require(player.Id == i && player.AnimationInfos.Count == 81 &&
                    player.AnimationInfos.Select((a, j) => a.ClipId == i && a.Frame == j).All(ok => ok),
                $"Movement was split within a player or delivered out of order: {scenario}.");
        }
    }

    private static void CheckFullQuickSession() {
        var wire = new CapturingTransport(false);
        var sender = new ClientUpdateManager { Transport = wire };
        sender.SetCoopSaveUpdate(HostPart(0, 1));
        for (var i = 0; i < 68; i++) {
            sender.SetCoopSaveUpdate(new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.QuickSession, Sequence = (ulong) i, Bytes = new byte[i == 67 ? 787 : 900]
            });
        }
        wire.AfterWrite = () => sender.BeginQuickEpoch(12345);
        Flush(sender);
        var frames = wire.Frames.Skip(1).SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>).ToArray();
        var controls = frames.SelectMany(p =>
            ((RawPacketDataCollection) p.GetPacketData()[ServerUpdatePacketId.CoopSaveUpdate])
                .DataInstances.Cast<CoopSaveUpdate>());
        Require(frames.All(p => p.QuickEpoch == 12345) &&
                controls.Select(s => (int) s.Sequence).SequenceEqual(Enumerable.Range(0, 68)),
            "The new epoch trailer displaced pending quick-session data.");
    }

    private static void CheckInvalidEvent() {
        var wire = new CapturingTransport(false);
        var sender = new ClientUpdateManager { Transport = wire };
        sender.SetCoopHitUpdate(new CoopHitUpdate { Took = 7 });
        sender.SetCoopHitUpdate(new CoopHitUpdate { Path = new string('x', 65536) });
        sender.SetCoopHitUpdate(new CoopHitUpdate { Hit = new byte[65535] });
        sender.SetCoopHitUpdate(new CoopHitUpdate { Took = 8 });
        Flush(sender);
        var hits = wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>)
            .SelectMany(p => p.GetPacketData().Values.OfType<RawPacketDataCollection>())
            .SelectMany(c => c.DataInstances).Cast<CoopHitUpdate>();
        Require(hits.Select(h => h.Took).SequenceEqual([7, 8]), "An invalid hit discarded its valid neighbours.");
    }

    private static void CheckDirectMixedTraffic() {
        var wire = new CapturingTransport(false) { ActiveDatagramLimit = DirectLimit };
        var sender = new ClientUpdateManager { Transport = wire };
        var other = new ServerUpdateManager { Transport = new CapturingTransport(false) };
        SetField(sender, "_localSequence", (ushort) (ushort.MaxValue - 1));
        SetField(sender, "_lastReliableSent", (ushort) (ushort.MaxValue - 1));
        SetField(other, "_lastReliableTaken", (ushort) (ushort.MaxValue - 1));
        SetField(sender, "_coopOrder", uint.MaxValue - 21);
        for (var i = 0; i < 20; i++) sender.SetCoopSaveUpdate(HostPart(i));
        sender.OnReceivePacket<ClientUpdatePacket, ClientUpdatePacketId>(new ClientUpdatePacket { Sequence = 79 });
        var packets = new PacketManager();
        var combat = new List<string>();
        var saved = new List<int>();
        packets.RegisterServerUpdatePacketHandler<CoopHitUpdate>(ServerUpdatePacketId.CoopHitUpdate,
            (_, h) => combat.Add(h.Path));
        packets.RegisterServerUpdatePacketHandler<CoopSaveUpdate>(ServerUpdatePacketId.CoopSaveUpdate, (_, s) => {
            if (s.Kind == CoopSaveUpdateKind.HostSave) {
                Require(s.Bytes.Length == 900 && s.Bytes.All(b => b == s.Part), "A save part changed on the wire.");
                saved.Add(s.Part);
            } else {
                combat.Add(s.Kind.ToString());
            }
        });

        var expected = new List<string>();
        for (var turn = 0; turn < 20; turn++) {
            sender.UpdatePlayerPosition(new Vector2(turn, 1), Vector2.Zero);
            for (var i = 0; i < 8; i++) {
                var name = $"hit{turn}/{i}";
                sender.SetCoopHitUpdate(new CoopHitUpdate { Path = name, Hit = new byte[650] });
                expected.Add(name);
            }
            sender.SetCoopSaveUpdate(new CoopSaveUpdate { Kind = CoopSaveUpdateKind.CreatureDeath });
            sender.SetCoopSaveUpdate(new CoopSaveUpdate { Kind = CoopSaveUpdateKind.OwnCreature });
            expected.AddRange(["CreatureDeath", "OwnCreature"]);
            var start = wire.Frames.Count;
            Flush(sender);
            var batch = wire.Frames.Skip(start).Select(b => Read<ServerUpdatePacket, ServerUpdatePacketId>(b).Single()).ToList();
            Require(batch.Count == 9 && !wire.ReliableWrites[start] && wire.ReliableWrites.Skip(start + 1).All(r => r),
                "The send turn must carry one independent movement and eight reliable writes.");
            Require(batch[0].GetPacketData().Count == 1 &&
                    batch[0].GetPacketData()[ServerUpdatePacketId.PlayerUpdate] is PlayerUpdate move && move.Position.X == turn,
                "The current movement must be first even under sustained save and combat load.");
            Require(batch[^1].GetPacketData()[ServerUpdatePacketId.CoopSaveUpdate] is PacketDataCollection<CoopSaveUpdate> part &&
                    ((CoopSaveUpdate) part.DataInstances.Single()).Part == turn, "The reserved save slot was lost.");
            Require(wire.Frames.Skip(start).All(b => b.Length <= DirectLimit), "A scheduled frame exceeds the UDP limit.");
        }
        for (var i = 0; i < 4; i++) Flush(sender);
        var frames = wire.Frames.Select(b => Read<ServerUpdatePacket, ServerUpdatePacketId>(b).Single()).ToList();
        for (var i = 0; i < frames.Count; i++) {
            Require(frames[i].Sequence == unchecked((ushort) (ushort.MaxValue - 1 + i)) && frames[i].Ack == 79,
                "Every split frame needs a fresh packet sequence and the current ACK.");
        }
        foreach (var group in frames.Chunk(9)) {
            foreach (var frame in Enumerable.Reverse(group).SelectMany(p => new[] { p, p })) {
                other.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(frame);
                foreach (var ready in other.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(frame))
                    packets.HandleServerUpdatePacket(Sender, ready, other.QuickEpoch);
            }
        }
        Require(combat.SequenceEqual(expected) && saved.SequenceEqual(Enumerable.Range(0, 20)),
            "Reordered and duplicated writes must dispatch hits, deaths, phases and save parts once in order.");

        sender.ReplayUnacknowledgedOnNextAck();
        var ackWire = new CapturingTransport(false);
        var ackSender = new ServerUpdateManager { Transport = ackWire };
        SetField(ackSender, "_lastReliableTaken", unchecked((ushort) (frames[^1].ReliableNumber - 3)));
        Flush(ackSender);
        var ack = Read<ClientUpdatePacket, ClientUpdatePacketId>(ackWire.Frames.Single()).Single();
        sender.TakeInOrder<ClientUpdatePacket, ClientUpdatePacketId>(ack);
        var replayStart = wire.Frames.Count;
        sender.UpdatePlayerPosition(Vector2.Zero, Vector2.Zero);
        Flush(sender);
        var replay = wire.Frames.Skip(replayStart + 1).SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>).ToList();
        var originals = frames.Where(f => (f.Numbering & NumberingFlags.Numbered) != 0).TakeLast(3).ToList();
        Require(!wire.ReliableWrites[replayStart] && wire.ReliableWrites.Skip(replayStart + 1).All(r => r) &&
                wire.Frames.Skip(replayStart).All(b => b.Length <= DirectLimit) &&
                replay.Select(p => (p.Sequence, p.ReliableNumber)).SequenceEqual(originals.Select(p => (p.Sequence, p.ReliableNumber))),
            "Movement must precede replay of just the unacknowledged original numbered frames.");
    }

    private static void CheckForwardedCombatOrder() {
        var wire = new CapturingTransport(false) { ActiveDatagramLimit = DirectLimit };
        var server = new ServerUpdateManager { Transport = wire };
        server.AddCoopHitUpdateData(new CoopHitUpdate { PlayerId = Sender, Order = 40, Path = "hit" });
        server.AddCoopSaveUpdateData(new CoopSaveUpdate {
            PlayerId = Sender, Order = 41, Kind = CoopSaveUpdateKind.CreatureDeath, ObjectPath = "death"
        });
        server.AddCoopSaveUpdateData(new CoopSaveUpdate {
            PlayerId = OtherSender, Order = 3, Kind = CoopSaveUpdateKind.OwnCreature, ObjectPath = "phase"
        });
        Flush(server);
        var recipient = new ClientUpdateManager { Transport = new CapturingTransport(false) };
        var dispatcher = new PendingDispatcher();
        var handlers = new PacketManager(dispatcher);
        var seen = new List<(ushort Player, uint Order, string Name)>();
        Capture(handlers, seen);
        foreach (var bytes in OvertakeAndDuplicate(wire.Frames)) Receive(recipient, handlers, bytes);
        dispatcher.Drain();
        Require(seen.Select(item => item.Name).SequenceEqual(["hit", "phase", "death"]),
            "Cutting forwarded combat frames must preserve the original dispatch slots across different senders.");
    }

    private static void CheckDirectBoundary() {
        var wire = new CapturingTransport(false) { ActiveDatagramLimit = DirectLimit };
        var sender = new ClientUpdateManager { Transport = wire };
        sender.BeginQuickEpoch(7);
        void SendPair(int extra) {
            sender.SetCoopSaveUpdate(new CoopSaveUpdate { Kind = CoopSaveUpdateKind.WorldState, Scene = "山谷" });
            sender.SetCoopSaveUpdate(new CoopSaveUpdate { Kind = CoopSaveUpdateKind.WorldState, Scene = new string('x', extra) });
            Flush(sender);
        }
        SendPair(0);
        var padding = DirectLimit - wire.Frames.Single().Length;
        SendPair(padding);
        Require(wire.Frames.Count == 2 && wire.Frames[1].Length == 1188, "The exact framed limit should fit.");
        SendPair(padding + 1);
        Require(wire.Frames.Count == 4 && wire.Frames.Skip(2).All(b => b.Length < DirectLimit),
            "One byte past the limit must split before transmitting, including UTF-8 and the epoch trailer.");
        sender.SetCoopSaveUpdate(new CoopSaveUpdate { Kind = CoopSaveUpdateKind.WorldState, Scene = new string('x', 1400) });
        sender.UpdatePlayerPosition(Vector2.Zero, Vector2.Zero);
        Flush(sender);
        Require(wire.Frames[^2].Length < DirectLimit && wire.Frames[^1].Length > DirectLimit && wire.ReliableWrites[^1],
            "An indivisible large record must use the reliable relay without taking movement along.");
    }

    private static void CheckAckDuringSend() {
        var wire = new CapturingTransport(false) { ActiveDatagramLimit = DirectLimit };
        var sender = new ClientUpdateManager { Transport = wire };
        sender.SetCoopSaveUpdate(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.QuickSession, ObjectPath = new string('a', 64), Scene = "Citadel_03",
            Amounts = [1800], Bytes = new byte[900]
        });
        sender.SetCoopSaveUpdate(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.QuickSession, Sequence = 1, ObjectPath = new string('a', 64), Scene = "Citadel_03",
            Amounts = [1800], Bytes = new byte[900]
        });
        sender.SetCoopSaveUpdate(new CoopSaveUpdate { Kind = CoopSaveUpdateKind.QuickSession, StateName = "commit" });
        wire.AfterWrite = () => sender.OnReceivePacket<ClientUpdatePacket, ClientUpdatePacketId>(
            new ClientUpdatePacket { Sequence = (ushort) (20 + wire.Frames.Count) });
        Flush(sender);
        var frames = wire.Frames.Select(b => Read<ServerUpdatePacket, ServerUpdatePacketId>(b).Single()).ToArray();
        var saves = frames.Select(p => (CoopSaveUpdate) ((RawPacketDataCollection)
            p.GetPacketData()[ServerUpdatePacketId.CoopSaveUpdate]).DataInstances.Single()).ToArray();
        Require(frames.Length == 3 && frames[1].Ack == 21 && frames[2].Ack == 22 &&
                saves[0].Bytes.Length == 900 && saves[1].Sequence == 1 && saves[2].StateName == "commit" &&
                wire.Frames.All(b => b.Length <= DirectLimit) && wire.ReliableWrites.All(r => r),
            "Quick parts and commit must stay in order, with current ACKs sampled between writes.");
    }

    private static void CheckWorldProgressParts() {
        var items = Enumerable.Range(0, 160).Select(i => (Scene: $"缝合镇{i}", Id: $"世界对象{i}")).ToList();
        var flags = Enumerable.Range(0, 32).Select(i => (Name: $"标记{i}", Value: i)).ToList();
        var parts = WorldStateParts.Build(["boss"], items, [("wish", 9)], flags, direct: true);
        Require(WorldStateParts.Build(["boss"], items, [("wish", 9)], flags, direct: false).Count == 4,
            "Other transports must keep the original 64-entry world progress parts.");
        var wire = new CapturingTransport(false) { ActiveDatagramLimit = DirectLimit };
        var sender = new ClientUpdateManager { Transport = wire };
        sender.BeginQuickEpoch(9);
        for (var i = 0; i < parts.Count; i++) {
            parts[i].Part = (ushort) i;
            parts[i].PartCount = (ushort) parts.Count;
            sender.SetCoopSaveUpdate(parts[i]);
        }
        Flush(sender);
        Require(wire.Frames.All(b => b.Length <= DirectLimit), "Actual world progress frames must fit.");
        var restored = wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>)
            .SelectMany(p => ((RawPacketDataCollection) p.GetPacketData()[ServerUpdatePacketId.CoopSaveUpdate])
                .DataInstances.Cast<CoopSaveUpdate>()).ToArray();
        Require(restored.Length == parts.Count && restored.All(s => s.PartCount == parts.Count) &&
                restored.Select(s => (int) s.Part).SequenceEqual(Enumerable.Range(0, parts.Count)) &&
                restored.SelectMany(s => s.Records).SequenceEqual(["boss"]) &&
                restored.SelectMany(s => s.ItemScenes.Zip(s.ItemIds)).SequenceEqual(items) &&
                restored.SelectMany(s => s.WishNames.Zip(s.WishValues)).SequenceEqual([("wish", 9)]) &&
                restored.SelectMany(s => s.FlagNames.Zip(s.FlagValues)).SequenceEqual(flags),
            "World parts must reconstruct the same indexed objects, wishes and flags.");
    }

    private static void CheckDirectBarriers() {
        var wire = new CapturingTransport(false) { ActiveDatagramLimit = DirectLimit };
        var sender = new ClientUpdateManager { Transport = wire };
        for (var i = 0; i < 20; i++) sender.SetCoopSaveUpdate(HostPart(i));
        sender.SetCoopSaveUpdate(new CoopSaveUpdate { Kind = CoopSaveUpdateKind.QuickSession, Part = 1 });
        sender.SetCoopHitUpdate(new CoopHitUpdate { Path = "old" });
        Flush(sender);
        Require(wire.Frames.Count == 8, "The quick control must wait for preceding save pieces.");
        sender.BeginQuickEpoch(55);
        sender.UpdatePlayerPosition(Vector2.Zero, Vector2.Zero);
        Flush(sender);
        var after = wire.Frames.Skip(8).Select(b => Read<ServerUpdatePacket, ServerUpdatePacketId>(b).Single()).ToArray();
        Require(after.Length == 2 && after.All(p => p.QuickEpoch == 55) &&
                ((CoopSaveUpdate) ((RawPacketDataCollection) after[0].GetPacketData()[ServerUpdatePacketId.CoopSaveUpdate])
                    .DataInstances.Single()).Kind == CoopSaveUpdateKind.QuickSession &&
                after[1].GetPacketData().ContainsKey(ServerUpdatePacketId.PlayerUpdate),
            "The epoch change must discard queued world data and preserve the control before new movement.");

        for (var i = 0; i < 20; i++) sender.SetCoopSaveUpdate(HostPart(i));
        Flush(sender);
        wire.ActiveDatagramLimit = 0;
        sender.SetCoopHitUpdate(new CoopHitUpdate());
        sender.UpdatePlayerPosition(Vector2.Zero, Vector2.Zero);
        Flush(sender);
        var last = Read<ServerUpdatePacket, ServerUpdatePacketId>(wire.Frames[^1]).Single().GetPacketData();
        Require(wire.Frames.Count == 31 && last.ContainsKey(ServerUpdatePacketId.PlayerUpdate) &&
                last.ContainsKey(ServerUpdatePacketId.CoopHitUpdate), "Relay fallback must drain and resume original batching.");
    }

    private static void CheckDownstreamMovement() {
        var wire = new CapturingTransport(false) { ActiveDatagramLimit = DirectLimit };
        var server = new ServerUpdateManager { Transport = wire };
        for (ushort id = 0; id < 100; id++) {
            server.QueuePlayerUpdate(id, new PlayerUpdate { Position = new Vector2(id, 0) }, PlayerUpdateType.Position);
        }
        server.AddCoopHitUpdateData(new CoopHitUpdate());
        Flush(server);
        var ids = wire.Frames.SkipLast(1).SelectMany(b =>
            ((RawPacketDataCollection) Read<ClientUpdatePacket, ClientUpdatePacketId>(b).Single()
                .GetPacketData()[ClientUpdatePacketId.PlayerUpdate]).DataInstances.Cast<PlayerUpdate>().Select(p => p.Id));
        Require(wire.Frames.Count == 3 && wire.Frames.All(b => b.Length <= DirectLimit) &&
                ids.SequenceEqual(Enumerable.Range(0, 100).Select(i => (ushort) i)), "Forwarded players must fit whole per peer.");

        server.AddPlayerLeaveSceneData(4, "cave");
        server.AddPlayerEnterSceneData(4, "cave", Vector2.Zero, true, 0);
        server.AddPlayerRoomData(4, "cave", PlayerUpdateType.None);
        server.AddCoopHitUpdateData(new CoopHitUpdate());
        Flush(server);
        var last = Read<ClientUpdatePacket, ClientUpdatePacketId>(wire.Frames[^1]).Single().GetPacketData();
        Require(wire.Frames.Count == 4 && last.ContainsKey(ClientUpdatePacketId.PlayerEnterScene) &&
                last.ContainsKey(ClientUpdatePacketId.PlayerLeaveScene) && last.ContainsKey(ClientUpdatePacketId.PlayerRoom),
            "Same-frame scene reentry and room declaration must remain atomic.");
    }
}
