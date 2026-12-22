extern alias production;

using System.Diagnostics;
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
                Check($"hit split {departure}", "hit " + departure);
                foreach (var health in new[] { "hit", "loss", "set", "snapshot", "heal" }) {
                    Check($"{health} {departure}", $"{health} {departure}");
                    Check($"{health} forward {departure}", $"{health} {departure}");
                    Check($"{departure} {health}", departure == "leave" ? $"leave {health}" : "disconnect");
                }
            }
            Check("hit leave enter hit", "hit leave enter hit");
            Check("leave hit enter hit", "leave hit enter hit");
            Check("hit loss leave", "hit loss leave");
            CheckDepartureEpoch(udp, limit);

            void Check(string steps, string expected) => ForwardCombatAtDeparture(udp, limit, steps, expected);
        }
        CheckUnrelatedDeparture();
        CheckFinalCombatUpdate();
        ForwardCombatAtDeparture(true, 0, "set split hit split disconnect", "set hit disconnect", loseFirst: true);
        ForwardCombatAtDeparture(true, 0, "hit disconnect", "hit disconnect", loseFirst: true);
        CheckUdpFinalHitReplay();
        CheckUdpLateResend();
        CheckUdpDisconnectReplayLimit();
        CheckUdpDisconnectReplayReset();
        CheckDisconnectDuringWrite();
        CheckDisconnectWithEncodedResend(fail: false);
        CheckDisconnectWithEncodedResend(fail: true);
    }

    private static void ForwardCombatAtDeparture(
        bool udp, int limit, string steps, string expected, bool loseFirst = false
    ) {
        var room = new HandoffRoom(udp);
        using var a = room.Add("a", "arena", true);
        using var b = room.Add("b", "arena");
        using var c = room.Add("c", "arena");
        var up = new CapturingTransport(udp) { ActiveDatagramLimit = limit, HandlesFragmentation = udp };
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
                case "set":
                case "heal":
                    sender.SetCoopSaveUpdate(new CoopSaveUpdate {
                        Kind = CoopSaveUpdateKind.OwnCreature, Scene = "arena", ObjectPath = "boss", Key = 3,
                        PartCount = step switch { "loss" => 24, "set" => 25, _ => 26 },
                        Amounts = [step switch { "loss" => 3, "set" => 90, _ => 2 }],
                        FsmName = step == "set" ? "Control" : "", StateName = step == "set" ? "Refill" : ""
                    }, targets);
                    break;
                case "snapshot":
                    foreach (var target in targets) {
                        sender.SetCoopSaveUpdate(new CoopSaveUpdate {
                            Kind = CoopSaveUpdateKind.OwnCreature, Scene = "arena", ObjectPath = "boss", Key = 3,
                            PartCount = 25, Amounts = [90], TargetId = target
                        });
                    }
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
        Deliver(loseFirst);
        Require(!loseFirst || !room.Players.ContainsKey(a.Id),
            $"UDP disconnect blocked behind a lost first frame: {steps}.");
        var first = ReadPeer(b);
        var second = ReadPeer(c);
        Require(first == expected && second == expected,
            $"UDP={udp}, direct={limit}, {steps}: expected {expected}, B={first}, C={second}.");

        void Deliver(bool stop = false) {
            if (stop) {
                var sent = up.Frames.Count;
                SetField(sender, "_isUpdating", true);
                sender.StopUpdates();
                Require(Read<ServerUpdatePacket, ServerUpdatePacketId>(up.Frames[0]).Single().ReliableNumber == 1,
                    "Expected to lose the first numbered frame.");
                for (var i = 1; i < sent; i++) {
                    room.Deliver(a, up.Frames[i], () => throw new InvalidOperationException("Bypassed the missing frame."));
                }
                up.Frames.RemoveRange(0, Math.Max(1, sent));
            } else {
                Flush(sender);
            }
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
            packets.RegisterClientUpdatePacketHandler<CoopSaveUpdate>(ClientUpdatePacketId.CoopSaveUpdate, save => {
                Require(save.PlayerId == a.Id && save.TargetId == peer.Id &&
                        save is { Kind: CoopSaveUpdateKind.OwnCreature, Key: 3 }, "Incorrect health route or life.");
                seen.Add(save switch {
                    { PartCount: 24, Amounts: [3] } => "loss",
                    { PartCount: 25, Amounts: [90], FsmName: "Control", StateName: "Refill" } => "set",
                    { PartCount: 25, Amounts: [90], FsmName: "", StateName: "" } => "snapshot",
                    { PartCount: 26, Amounts: [2] } => "heal",
                    _ => "?"
                });
            });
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

    private enum ExitRetry { Fresh, Expired, DetailTimeout, AckBeforeDisconnect, AckAfterDisconnect }

    private static void CheckUdpFinalHitReplay() {
        const int DisconnectFrameBytes = 28;
        var failures = new List<string>();
        Check([60065, 60065, 60065], [1, 3]);
        Check([60065, 60065, 60065, 165], [1, 2, 4]);
        Check([65535, 65535, 165], [1, 3]);
        Check([60065, 60065, 60065, 165], [1, 2, 4], ExitRetry.Expired);
        Check([60065, 60065, 60065, 165, 165], [1, 2, 4, 5]);
        Check([65535, 65535], [1, 2], ExitRetry.DetailTimeout, 40000, 40000);
        Check([65535, 65535], [1, 2], ExitRetry.DetailTimeout, 1000);
        Check([45500, 45500, 165], [1, 2, 3], ExitRetry.AckAfterDisconnect, 40000, 40000);
        Check([45500, 45500, 165], [1, 2, 3], ExitRetry.AckBeforeDisconnect, 40000, 40000);
        Require(failures.Count == 0, string.Join(Environment.NewLine, failures));

        void Check(int[] sizes, int[] replay, ExitRetry retry = ExitRetry.Fresh, params int[] details) {
            var wire = new CapturingTransport(true) { HandlesFragmentation = true };
            var sender = new ClientUpdateManager { Transport = wire };
            var receiver = new ServerUpdateManager { TransportClient = new CapturingTransport(true) };
            foreach (var size in details) {
                sender.SetCoopCheckUpdate(new CoopCheckUpdate { Kind = CoopCheckKind.Detail, Data = new byte[size] });
                Flush(sender);
            }
            Require(wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>)
                .All(p => (p.Numbering & NumberingFlags.Numbered) == 0), "Detail should use ordinary UDP reliability.");
            for (var i = 0; i < sizes.Length; i++) {
                if (i == sizes.Length - 1 && retry is ExitRetry.AckBeforeDisconnect or ExitRetry.AckAfterDisconnect) {
                    Flush(sender);
                    Flush(sender);
                }
                sender.SetCoopHitUpdate(new CoopHitUpdate { Strike = (uint) i + 1, Hit = new byte[sizes[i] - 65] });
                if (i + 1 < sizes.Length) Flush(sender);
            }
            Require(wire.Frames.Skip(details.Length).Take(sizes.Length - 1).Select(frame => frame.Length)
                .SequenceEqual(sizes.SkipLast(1)), "Unexpected size before the final hit.");
            if (retry == ExitRetry.Expired) {
                var kept = (System.Collections.IEnumerable) FindField(sender, "_keptToSendAgain").GetValue(sender)!;
                foreach (var frame in kept) SetField(frame, "_sentAt", DateTime.UtcNow.AddSeconds(-10));
            }
            var start = wire.Frames.Count;
            if (retry != ExitRetry.AckBeforeDisconnect) sender.SetPlayerDisconnect();
            if (details.Length != 0) ExpireDetails(sender, details.Length);
            if (retry is ExitRetry.AckBeforeDisconnect or ExitRetry.AckAfterDisconnect) {
                sender.OnReceivePacket<ClientUpdatePacket, ClientUpdatePacketId>(
                    new ClientUpdatePacket { Ack = 5, AckField = 3 });
            }
            if (retry == ExitRetry.AckBeforeDisconnect) {
                var pending = (ServerUpdatePacket) FindField(sender, "<CurrentUpdatePacket>k__BackingField")
                    .GetValue(sender)!;
                Require(pending.ContainsResentData, "The overtaken details must already be queued with the hit.");
                sender.SetPlayerDisconnect();
            }
            SetField(sender, "_isUpdating", true);
            sender.StopUpdates();
            var sent = new List<int>();
            var received = new List<int>();
            var handlers = new PacketManager();
            handlers.RegisterServerUpdatePacketHandler<CoopHitUpdate>(ServerUpdatePacketId.CoopHitUpdate,
                (_, hit) => received.Add((int) hit.Strike));
            handlers.RegisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerDisconnect,
                _ => received.Add(sizes.Length + 1));
            var dropped = false;
            var hasResends = false;
            foreach (var frame in wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>)) {
                hasResends |= frame.ContainsResentData;
                if ((frame.Numbering & NumberingFlags.Numbered) == 0) continue;
                sent.Add(frame.ReliableNumber);
                if (!dropped && frame.SendingData.GetValueOrDefault(ServerUpdatePacketId.CoopHitUpdate) is
                    PacketDataCollection<CoopHitUpdate> { DataInstances: [CoopHitUpdate hit] } && hit.Strike == sizes.Length) {
                    dropped = true;
                    continue;
                }
                receiver.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(frame);
                foreach (var ready in receiver.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(frame)) {
                    handlers.HandleServerUpdatePacket(Sender, ready, receiver.QuickEpoch);
                }
            }
            var bytes = wire.Frames.Skip(start).Sum(frame => frame.Length);
            var replayBytes = bytes - sizes[^1] - DisconnectFrameBytes;
            if (hasResends || !dropped ||
                !sent.SequenceEqual(Enumerable.Range(1, sizes.Length).Concat(replay).Append(sizes.Length + 1)) ||
                !received.SequenceEqual(Enumerable.Range(1, sizes.Length + 1)) ||
                replayBytes != replay.Sum(n => sizes[n - 1]) || replayBytes > 2 * ServerUpdatePacket.MaxFrameLength) {
                failures.Add($"UDP [{string.Join(",", sizes)}], {retry} [{string.Join(",", details)}]: " +
                             $"sent [{string.Join(",", sent)}], received [{string.Join(",", received)}], " +
                             $"final bytes={bytes}, replay={replayBytes}.");
            }
        }
    }

    private static void CheckUdpLateResend() {
        var wire = new CapturingTransport(true) { HandlesFragmentation = true };
        var sender = new ClientUpdateManager { Transport = wire };
        var detail = new CoopCheckUpdate { Kind = CoopCheckKind.Detail, Data = new byte[1000] };
        sender.SetCoopCheckUpdate(detail);
        Flush(sender);
        var lost = Read<ServerUpdatePacket, ServerUpdatePacketId>(wire.Frames.Single()).Single();
        sender.SetCoopHitUpdate(new CoopHitUpdate { Strike = 1 });
        sender.SetCoopSaveUpdate(new CoopSaveUpdate { Kind = CoopSaveUpdateKind.WorldChange });
        sender.SetPlayerDisconnect();
        SetField(sender, "_isUpdating", true);
        wire.AfterWrite = () => {
            wire.AfterWrite = null;
            sender.ResendReliableData(lost);
        };
        Flush(sender);
        sender.StopUpdates();
        var sent = wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>).ToList();
        Require(sent.All(p => !p.ContainsResentData) &&
                sent.Any(p => p.SendingData.ContainsKey(ServerUpdatePacketId.CoopSaveUpdate)) &&
                sent[^1].SendingData.ContainsKey(ServerUpdatePacketId.PlayerDisconnect),
            "A late ordinary resend escaped or displaced a fresh world change during disconnect.");

        sender.Reset();
        wire.Frames.Clear();
        sender.SetCoopCheckUpdate(detail);
        Flush(sender);
        ExpireDetails(sender, 1);
        SetField(sender, "_isUpdating", true);
        sender.StopUpdates();
        Require(Read<ServerUpdatePacket, ServerUpdatePacketId>(wire.Frames[^1]).Single().ContainsResentData,
            "Stopping a new connection without a disconnect notice should retain ordinary UDP resends.");
    }

    private static void ExpireDetails(ClientUpdateManager sender, int count) {
        var manager = FindField(sender, "_reliabilityManager").GetValue(sender)!;
        var tracked = (System.Collections.IDictionary) FindField(manager, "_sentPackets").GetValue(manager)!;
        for (ushort sequence = 0; sequence < count; sequence++) {
            var entry = tracked[sequence]!;
            SetField(entry, "<Timestamp>k__BackingField", Stopwatch.GetTimestamp() - 10 * Stopwatch.Frequency);
            tracked[sequence] = entry;
        }
    }

    private static void CheckUdpDisconnectReplayReset() {
        var wire = new CapturingTransport(true) { HandlesFragmentation = true };
        var sender = new ClientUpdateManager { Transport = wire };
        SetField(sender, "_isUpdating", true);
        sender.SetCoopHitUpdate(new CoopHitUpdate { Strike = 1 });
        Flush(sender);
        ExpireReliableFrames(sender);
        sender.UpdatePlayerScale(true);
        sender.SetCoopHitUpdate(new CoopHitUpdate { Strike = 2 });
        sender.SetPlayerDisconnect();
        Flush(sender);
        ExpireReliableFrames(sender);
        sender.StopUpdates();
        Require(Numbers().SequenceEqual([1, 2, 1, 2, 3]),
            "Movement or teardown replayed the same frames outside the disconnect budget.");

        sender.Reset();
        wire.Frames.Clear();
        sender.SetCoopHitUpdate(new CoopHitUpdate { Strike = 3 });
        Flush(sender);
        ExpireReliableFrames(sender);
        Flush(sender);
        Require(Numbers().SequenceEqual([1, 1]), "A new UDP session inherited the previous disconnect.");

        IEnumerable<int> Numbers() => wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>)
            .Where(frame => (frame.Numbering & NumberingFlags.Numbered) != 0).Select(frame => (int) frame.ReliableNumber);
    }

    private static void CheckDisconnectDuringWrite() {
        var failures = new List<string>();
        foreach (var replaying in new[] { false, true }) {
            var wire = new CapturingTransport(true) { HandlesFragmentation = true };
            var sender = new ClientUpdateManager { Transport = wire };
            SetField(sender, "_isUpdating", true);
            var count = replaying ? 5 : 2;
            for (uint strike = 1; strike <= count; strike++) {
                sender.SetCoopHitUpdate(new CoopHitUpdate { Strike = strike, Hit = new byte[60000] });
                if (replaying) Flush(sender);
            }
            if (replaying) ExpireReliableFrames(sender);
            else sender.SetSemiPersistentReset();
            wire.Frames.Clear();
            var written = 0;
            wire.AfterWrite = () => {
                if (wire.Frames.Count < (replaying ? 1 : count)) return;
                wire.AfterWrite = null;
                written = wire.Frames.Count;
                sender.SetPlayerDisconnect();
                ExpireReliableFrames(sender);
            };
            Flush(sender);
            sender.StopUpdates();
            var frames = wire.Frames.Skip(written).SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>)
                .Where(frame => (frame.Numbering & NumberingFlags.Numbered) != 0).ToList();
            var sent = frames.Select(frame => (int) frame.ReliableNumber).ToArray();
            int[] expected = replaying ? [1, 5, 6] : [3, 1, 2, 3, 4];
            if (written == 0 || !sent.SequenceEqual(expected) ||
                !frames[^1].GetPacketData().ContainsKey(ServerUpdatePacketId.PlayerDisconnect)) {
                failures.Add($"Disconnect during replay={replaying}, numbered frames after request [{string.Join(",", sent)}].");
            }
        }
        Require(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static void CheckDisconnectWithEncodedResend(bool fail) {
        var wire = new CapturingTransport(true) { HandlesFragmentation = true };
        var sender = new ClientUpdateManager { Transport = wire };
        SetField(sender, "_isUpdating", true);
        sender.SetCoopCheckUpdate(new CoopCheckUpdate { Kind = CoopCheckKind.Detail, Data = new byte[40000] });
        Flush(sender);
        for (uint strike = 1; strike <= 2; strike++) {
            sender.SetCoopHitUpdate(new CoopHitUpdate { Strike = strike, Hit = new byte[60000] });
            Flush(sender);
        }
        sender.SetCoopHitUpdate(new CoopHitUpdate { Strike = 3, Hit = new byte[100] });
        ExpireDetails(sender, 1);
        ExpireReliableFrames(sender);
        wire.Frames.Clear();
        wire.AfterWrite = () => {
            wire.AfterWrite = null;
            sender.SetPlayerDisconnect();
            if (fail) throw new IOException("Interrupted retransmission on disconnect");
        };
        try {
            Flush(sender);
            Require(!fail, "The simulated write failure did not reach the sender.");
        } catch (System.Reflection.TargetInvocationException e) when (fail && e.InnerException is IOException) {
        }
        sender.StopUpdates();
        var frames = wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>).ToList();
        var numbers = frames.Select(frame => (int) frame.ReliableNumber).ToList();
        int[] expected = fail ? [1, 1, 2, 3, 4] : [1, 3, 1, 2, 3, 4];
        Require(numbers.SequenceEqual(expected) && frames.All(frame => !frame.ContainsResentData),
            $"An encoded detail displaced a pending hit on exit: [{string.Join(",", numbers)}].");
        var receiver = new ServerUpdateManager { TransportClient = new CapturingTransport(true) };
        var dispatched = new List<int>();
        var handlers = new PacketManager();
        handlers.RegisterServerUpdatePacketHandler<CoopHitUpdate>(ServerUpdatePacketId.CoopHitUpdate,
            (_, hit) => dispatched.Add((int) hit.Strike));
        handlers.RegisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerDisconnect, _ => dispatched.Add(-1));
        foreach (var frame in frames) {
            receiver.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(frame);
            foreach (var ready in receiver.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(frame)) {
                handlers.HandleServerUpdatePacket(Sender, ready, receiver.QuickEpoch);
            }
        }
        Require(dispatched.SequenceEqual([1, 2, 3, -1]), "The receiver did not release all hits once before disconnect.");
    }

    private static void CheckUdpDisconnectReplayLimit() {
        var wire = new CapturingTransport(true) { HandlesFragmentation = true };
        var sender = new ClientUpdateManager { Transport = wire };
        var replies = new CapturingTransport(true);
        var receiver = new ServerUpdateManager { TransportClient = replies };
        sender.SetCoopHitUpdate(new CoopHitUpdate { Strike = 1 });
        Flush(sender);
        var first = Read<ServerUpdatePacket, ServerUpdatePacketId>(wire.Frames.Single()).Single();
        receiver.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(first);
        receiver.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(first);
        Flush(receiver);
        sender.TakeInOrder<ClientUpdatePacket, ClientUpdatePacketId>(
            Read<ClientUpdatePacket, ClientUpdatePacketId>(replies.Frames.Single()).Single());

        wire.Frames.Clear();
        for (uint strike = 2; strike <= 4; strike++) {
            sender.SetCoopHitUpdate(new CoopHitUpdate { Strike = strike, Hit = new byte[60000] });
            Flush(sender);
        }
        var received = new List<int>();
        foreach (var frame in wire.Frames.Skip(1).SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>)) {
            Deliver(frame);
        }
        Require(received.Count == 0, "Later hits should wait for the lost second frame.");
        wire.Frames.Clear();
        sender.SetPlayerDisconnect();
        SetField(sender, "_isUpdating", true);
        sender.StopUpdates();
        var sent = wire.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>).ToList();
        Require(sent.Select(p => (int) p.ReliableNumber).SequenceEqual([2, 4, 5]) &&
                sent[^1].GetPacketData().ContainsKey(ServerUpdatePacketId.PlayerDisconnect),
            "Disconnect should replay the oldest and latest unacknowledged frames within two maximum frame lengths.");
        foreach (var frame in sent) Deliver(frame);
        Require(received.SequenceEqual([2, 3, 4, 5]), "The bounded replay should release held hits once before disconnect.");

        void Deliver(ServerUpdatePacket frame) {
            receiver.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(frame);
            foreach (var ready in receiver.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(frame)) {
                received.Add(ready.ReliableNumber);
            }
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
