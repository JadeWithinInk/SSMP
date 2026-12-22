extern alias production;

using System.Runtime.CompilerServices;
using production::SSMP.Game.Client;
using production::SSMP.Game.Client.Save;
using production::SSMP.Math;
using production::SSMP.Networking.Client;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Networking.Packet.Update;
using production::SSMP.Networking.Server;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static partial class CoopEventOrderCheck {
    private sealed class TestBench(OutOfRoomUpdates held, Action<ushort> reset)
        : BenchCoop(null!, [], () => false, () => "", held.ForgetCreatureDeaths) {
        protected override void ResetOutsideRoom(ushort playerId) => reset(playerId);
    }

    private static void CheckSemiPersistentReset() {
        var main = (ThreadUtil) RuntimeHelpers.GetUninitializedObject(typeof(ThreadUtil));
        foreach (var (legacy, limit) in new[] { (true, 0), (false, 0), (false, DirectLimit) }) {
            foreach (var sequence in new[] { "R", "Ra", "aR", "aRbRc" }) {
                ForwardResets(main, legacy, limit, sequence);
            }
            ForwardResets(main, legacy, limit, "Ra", loseFirst: true);
            ForwardResets(main, legacy, limit, "aRb", bulk: true);
            CheckMovementAtReset(legacy, limit);
        }
        CheckMovementAtReset(false, DirectLimit, 0);
        CheckMovementAtReset(false, 0, DirectLimit);
        CheckEntryAtReset();
        CheckLegacyReset();
        CheckResetEpoch(main);
        Console.WriteLine("Bench and death resets passed: same-tick order, loss, duplicates, movement, " +
                          "main-thread dispatch, held deaths and quick loads.");
    }

    private static void ForwardResets(ThreadUtil main, bool legacy, int limit, string sequence,
        bool loseFirst = false, bool bulk = false) {
        const ushort total = 68;
        var room = new HandoffRoom(legacy);
        using var source = room.Add(bulk ? "save-owner" : "source", "arena", true);
        using var target = room.Add("target", "other");
        var up = new CapturingTransport(legacy) { ActiveDatagramLimit = limit };
        var down = (CapturingTransport) target.TransportClient;
        down.ActiveDatagramLimit = limit;
        var sender = new ClientUpdateManager { Transport = up };
        var recipient = new ClientUpdateManager { Transport = new CapturingTransport(legacy) };
        var packets = new PacketManager();
        var seen = "";
        var parts = new List<int>();
        var travel = new CoopSaveUpdate { Kind = CoopSaveUpdateKind.WorldChange };
        var held = new OutOfRoomUpdates { travel };
        var bench = new TestBench(held, id => seen += id == source.Id ? "R" : "?");
        packets.RegisterClientUpdatePacketHandler<GenericClientData>(ClientUpdatePacketId.SemiPersistentReset,
            bench.OnSemiPersistentReset);
        packets.RegisterClientUpdatePacketHandler<CoopSaveUpdate>(ClientUpdatePacketId.CoopSaveUpdate, save => {
            if (save.Kind == CoopSaveUpdateKind.HostSave) {
                Require(bulk && seen == "a", $"Host save part {save.Part} crossed a reset or the first death ({seen}).");
                Require(save.PlayerId == source.Id && save.PartCount == total && save.Bytes.Length == 900 &&
                        save.Bytes.All(value => value == save.Part), "A host save fragment was corrupted.");
                parts.Add(save.Part);
                return;
            }
            held.Add(save);
            seen += save.PlayerId == source.Id && save.Kind == CoopSaveUpdateKind.CreatureDeath &&
                    save.ItemScenes.Single() == "arena" ? save.ItemIds.Single() : "?";
        });

        foreach (var step in sequence) {
            if (step == 'R') {
                if (bulk) {
                    for (var i = 0; i < total; i++) {
                        var part = HostPart(i, total);
                        part.TargetId = target.Id;
                        sender.SetCoopSaveUpdate(part);
                    }
                }
                sender.SetSemiPersistentReset();
            } else {
                sender.SetCoopSaveUpdate(new CoopSaveUpdate {
                    Kind = CoopSaveUpdateKind.CreatureDeath, TargetId = target.Id,
                    ItemScenes = { "arena" }, ItemIds = { step.ToString() }
                });
            }
        }
        Deliver(sender, up, bytes => room.Deliver(source, bytes));
        Deliver(target.UpdateManager, down, bytes => Receive(recipient, packets, bytes));
        Require(seen.Length == 0, "Client resets should wait for the main thread.");
        main.Update();
        var context = $"UDP={legacy}, direct={limit}, lost={loseFirst}, {sequence} => {seen}";
        Require(seen == sequence, $"Reset and death order changed on the first main-thread frame: {context}.");
        if (bulk) {
            Require(parts.SequenceEqual(Enumerable.Range(0, total)),
                $"Expected all {total} host save fragments once in order, got {parts.Count} ({context}).");
        }
        Require(held.First() == travel && string.Concat(held.Skip(1).Select(s => s.ItemIds.Single())) ==
            sequence[(sequence.LastIndexOf('R') + 1)..], $"Wrong deaths retained during travel: {context}.");

        void Deliver(object manager, CapturingTransport wire, Action<byte[]> receive) {
            var turns = bulk && limit > 0 ? 1 + (total + sequence.Length) / 8 : 1;
            for (var i = 0; i < turns; i++) Flush(manager);
            if (!bulk) {
                Require(wire.ReliableWrites.Count(r => r) == sequence.Length,
                    $"Each alternating death and reset must have its own reliable frame ({sequence}, UDP={legacy}).");
            }
            if (loseFirst) {
                receive(wire.Frames[1]);
                ExpireReliableFrames(manager);
                if (!legacy) {
                    SetField(manager, "_sendAgainAsked", true);
                }
                wire.Frames.Clear();
                Flush(manager);
            }
            foreach (var bytes in OvertakeAndDuplicate(wire.Frames)) {
                receive(bytes);
            }
        }
    }

    private static void CheckEntryAtReset() {
        var up = new CapturingTransport(false);
        var down = new CapturingTransport(false);
        var sender = new ClientUpdateManager { Transport = up };
        var server = new ServerUpdateManager { Transport = down };
        sender.SetEnterSceneData("arena", new(1, 0), false, 1, 1);
        server.AddPlayerEnterSceneData(Sender, "arena", new(1, 0), false, 1);
        sender.SetSemiPersistentReset();
        server.AddSemiPersistentResetData(Sender);
        up.ActiveDatagramLimit = down.ActiveDatagramLimit = DirectLimit;
        sender.UpdatePlayerPosition(new(2, 0), Vector2.Zero);
        server.QueuePlayerUpdate(Sender, new PlayerUpdate { Position = new(2, 0) }, PlayerUpdateType.Position);
        Flush(sender);
        Flush(server);
        var sent = up.Frames.SelectMany(Read<ServerUpdatePacket, ServerUpdatePacketId>).ToList();
        var relayed = down.Frames.SelectMany(Read<ClientUpdatePacket, ClientUpdatePacketId>).ToList();
        Require(sent.Count == 3 && relayed.Count == 3 &&
                sent[0].GetPacketData().ContainsKey(ServerUpdatePacketId.PlayerEnterScene) &&
                relayed[0].GetPacketData().ContainsKey(ClientUpdatePacketId.PlayerEnterScene) &&
                sent[^1].GetPacketData().ContainsKey(ServerUpdatePacketId.PlayerUpdate) &&
                relayed[^1].GetPacketData().ContainsKey(ClientUpdatePacketId.PlayerUpdate),
            "Direct movement overtook the preceding room entry while resetting.");
    }

    private static void CheckMovementAtReset(bool legacy, int limit, int? next = null) {
        var up = new CapturingTransport(legacy) { ActiveDatagramLimit = limit };
        var down = new CapturingTransport(legacy) { ActiveDatagramLimit = limit };
        var sender = new ClientUpdateManager { Transport = up };
        var server = new ServerUpdateManager { Transport = down };
        sender.UpdatePlayerPosition(Vector2.Zero, Vector2.Zero);
        server.QueuePlayerUpdate(Sender, new PlayerUpdate(), PlayerUpdateType.Position);
        sender.SetSemiPersistentReset();
        server.AddSemiPersistentResetData(Sender);
        up.ActiveDatagramLimit = down.ActiveDatagramLimit = next ?? limit;
        sender.UpdatePlayerPosition(new Vector2(1, 0), Vector2.Zero);
        server.QueuePlayerUpdate(Sender, new PlayerUpdate { Position = new Vector2(1, 0) }, PlayerUpdateType.Position);
        Flush(sender);
        Flush(server);
        Check<ServerUpdatePacket, ServerUpdatePacketId>(up,
            ServerUpdatePacketId.SemiPersistentReset, ServerUpdatePacketId.PlayerUpdate);
        Check<ClientUpdatePacket, ClientUpdatePacketId>(down,
            ClientUpdatePacketId.SemiPersistentReset, ClientUpdatePacketId.PlayerUpdate);

        static void Check<TPacket, TId>(CapturingTransport wire, TId reset, TId player)
            where TPacket : UpdatePacket<TId>, new() where TId : Enum {
            var frames = wire.Frames.SelectMany(Read<TPacket, TId>).ToList();
            var positions = frames.Select(frame => frame.GetPacketData().GetValueOrDefault(player))
                .OfType<IPacketData>().Select(data => data is PacketDataCollection<PlayerUpdate> group
                    ? (PlayerUpdate) group.DataInstances.Single() : (PlayerUpdate) data)
                .Select(update => update.Position.X).ToArray();
            Require(positions.SequenceEqual([0f, 1f]),
                $"{typeof(TId).Name} sent the wrong movement order around reset: {string.Join(",", positions)}.");
            Require(frames.Count(f => f.GetPacketData().ContainsKey(reset)) == 1 &&
                    frames.Any(f => f.GetPacketData().ContainsKey(player)) &&
                    frames.All(f => f.GetPacketData().Count == 1 &&
                        f.GetPacketData().ContainsKey(reset) == f.Numbering.HasFlag(NumberingFlags.Numbered)),
                "Only the reset should be numbered when movement is queued on either side.");
        }
    }

    private static void CheckLegacyReset() {
        var request = new ServerUpdatePacket();
        request.SetSendingPacketData(ServerUpdatePacketId.SemiPersistentReset, new ReliableEmptyData());
        var reply = new ClientUpdatePacket();
        reply.SetSendingPacketData(ClientUpdatePacketId.SemiPersistentReset,
            new PacketDataCollection<GenericClientData> { DataInstances = { new GenericClientData { Id = Sender } } });
        Check<ServerUpdatePacket, ServerUpdatePacketId>(request);
        Check<ClientUpdatePacket, ClientUpdatePacketId>(reply);

        static void Check<TPacket, TId>(TPacket original) where TPacket : UpdatePacket<TId>, new() where TId : Enum {
            var raw = new Packet();
            original.CreatePacket(raw);
            var decoded = Read<TPacket, TId>(raw.ToArray()).Single();
            var encoded = new Packet();
            decoded.CreatePacket(encoded);
            Require(raw.ToArray().SequenceEqual(encoded.ToArray()), "Reset payload changed on the wire.");
            var delivered = new production::SSMP.Networking.SequenceHistory();
            decoded.DropDeliveredData(delivered);
            Require(decoded.HasPayload, "A legacy UDP reset should be accepted once.");
            decoded.DropDeliveredData(delivered);
            Require(!decoded.HasPayload, "A legacy UDP reset was received twice.");
        }
    }

    private static void CheckResetEpoch(ThreadUtil main) {
        var wire = new CapturingTransport(true);
        var server = new ServerUpdateManager { Transport = wire };
        var receiver = new ClientUpdateManager { Transport = new CapturingTransport(true) };
        var packets = new PacketManager();
        var held = new OutOfRoomUpdates { new() { Kind = CoopSaveUpdateKind.CreatureDeath } };
        var resets = 0;
        var bench = new TestBench(held, _ => resets++);
        packets.RegisterClientUpdatePacketHandler<GenericClientData>(ClientUpdatePacketId.SemiPersistentReset,
            bench.OnSemiPersistentReset);
        server.AddSemiPersistentResetData(Sender);
        Flush(server);
        Receive(receiver, packets, wire.Frames.Single());
        receiver.BeginQuickEpoch(1);
        main.Update();
        Require(resets == 0 && held.Count == 1, "A queued reset must not cross a quick load.");

        wire.Frames.Clear();
        server.AddSemiPersistentResetData(Sender);
        server.BeginQuickEpoch(1);
        server.AddSemiPersistentResetData(Sender);
        Flush(server);
        foreach (var frame in wire.Frames) {
            Receive(receiver, packets, frame);
        }
        main.Update();
        Require(resets == 1 && held.Count == 0, "Only the new world's reset should take effect.");
    }
}
