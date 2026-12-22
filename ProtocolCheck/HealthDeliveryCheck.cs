extern alias production;

using System.Reflection;
using production::SSMP.Game.Client;
using production::SSMP.Game.Client.Save;
using production::SSMP.Logging;
using production::SSMP.Networking.Client;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Networking.Packet.Update;
using production::SSMP.Networking.Server;

namespace ProtocolCheck;

internal static partial class CoopEventOrderCheck {
    private static void CheckHealthDelivery(bool legacy) {
        var room = new HandoffRoom(legacy);
        using var a = room.Add("private-a", "arena", true);
        using var b = room.Add("private-b", "arena");
        using var c = room.Add("private-c", "arena");
        var players = new[] { b.Id, c.Id }.ToDictionary(id => id,
            id => new ClientPlayerData { Id = id, Username = "private-client", IsInLocalScene = true });
        var members = CoopRoomMembers.Snapshot([c.Id, b.Id, c.Id, 60000, CoopTargets.Everyone], players);
        Require(members.SequenceEqual(new[] { b.Id, c.Id }), "Unexpected room snapshot for a wound.");
        var wire = new CapturingTransport(legacy);
        var sender = new ClientUpdateManager { Transport = wire, SupportsRoomTargets = true };
        using var log = new HealthLog(sender);
        sender.SetCoopHitUpdate(Hit(), members);
        players[c.Id].IsInLocalScene = false;
        sender.SetCoopSaveUpdate(Health(24, 4), CoopRoomMembers.Snapshot(members, players));
        sender.SetCoopSaveUpdate(Health(25, 90, c.Id));
        var action = Health(25, 100, b.Id);
        action.FsmName = "Control";
        action.StateName = "Refill";
        sender.SetCoopSaveUpdate(action);
        sender.SetCoopSaveUpdate(Health(26, 6), [a.Id, b.Id, b.Id, 60000, CoopTargets.Everyone]);
        sender.SetCoopHitUpdate(Hit(), [a.Id]);
        sender.SetCoopHitUpdate(Hit(), []);
        sender.RestoringQuickWorld = true;
        sender.SetCoopHitUpdate(Hit(), members);
        sender.RestoringQuickWorld = false;
        Upload();

        c.WaitingForBoss = true;
        sender.SupportsRoomTargets = false;
        sender.SetCoopHitUpdate(Hit(), members);
        sender.SetCoopSaveUpdate(Health(26, 2, c.Id));
        Upload();
        c.WaitingForBoss = false;
        sender.SupportsRoomTargets = true;

        sender.SetCoopHitUpdate(new CoopHitUpdate { Path = "zero", TargetId = c.Id });
        sender.SetCoopSaveUpdate(new CoopSaveUpdate { ObjectPath = "unrelated", PartCount = 24, TargetId = b.Id });
        sender.SetCoopHitUpdate(new CoopHitUpdate {
            Kind = CoopHitKind.Freeze, TargetId = c.Id, Scene = "arena", Path = "boss",
            Took = 40, Strike = 54, Sets = 3, Hit = new byte[12]
        });
        Upload();
        sender.SetCoopHitUpdate(Hit(), members);
        Flush(sender);
        a.UpdateManager.BeginQuickEpoch(9);
        room.Deliver(a, wire.Frames[^1]);

        CheckRecipient(b, 1, 2, 4, 5, 7, 11);
        CheckRecipient(c, 1, 3, 10, 12);
#if SSMP_TRACE_SCENE_HANDOFF
        Require(!log.Lines.Any(line => line.Contains("amount=40 ")), "Clash freeze milliseconds were logged as health loss.");
        Require(!log.LoggedUnderLock, "A health logger ran while the outbound queue was locked.");
        var both = $"[{b.Id},{c.Id}]";
        log.Expect("client-enqueued", 1, "source=local", $"room={both}", "scene='arena'", "object='boss'",
            "amount=7", "sets=3", "strike=54", "extra=True");
        log.Expect("server-route", 1, $"source={a.Id}", $"room={both}", $"resolved={both}", "serverSceneHost=True");
        foreach (var id in members) {
            log.Expect("server-queued", 1, $"recipient={id}");
            log.Expect("client-dispatched", 1, $"source={a.Id}", $"target={id}", "strike=54");
        }
        log.Expect("server-route", 2, "part=24", "amount=4", "sets=3", $"resolved=[{b.Id}]", "serverSceneHost=True");
        log.Expect("server-route", 3, "part=25", "amount=90", "origin=snapshot", $"target={c.Id}");
        log.Expect("server-route", 4, "part=25", "origin=action", "fsm='Control'", "state='Refill'");
        log.Expect("server-route", 5, "part=26", "amount=6", $"room=[{a.Id},{b.Id},{b.Id},60000,65535]",
            $"resolved=[{b.Id}]");
        log.Expect("server-route", 6, "resolved=[]");
        log.Expect("client-enqueued", 7, $"target={b.Id}");
        log.Expect("client-enqueued", 8, $"target={c.Id}");
        log.Expect("server-no-manager", 8, $"recipient={c.Id}");
        log.Expect("server-no-manager", 9, $"recipient={c.Id}");
        log.Expect("client-enqueued", 13, $"room={both}");
        Require(log.Count("client-enqueued") == 10 && log.Count("server-route") == 9 &&
                log.Count("server-queued") == 7 && log.Count("server-no-manager") == 2 &&
                log.Count("client-dispatched") == 7, "Unexpected dispatch, duplicate, stale or unrelated health trace.");
        Require(log.Lines.All(line => !line.Contains("private-") && !line.Contains("zero") &&
                !line.Contains("unrelated")), "Health trace included private or unrelated data.");
#else
        Require(log.Lines.Count == 0, "Health diagnostics ran in the regular build.");
#endif

        static CoopHitUpdate Hit() => new() {
            Scene = "arena", Path = "boss", Sets = 3, Took = 7, Strike = 54, ExtraDamage = true, Tag = "private-tag"
        };

        static CoopSaveUpdate Health(ushort part, int amount, ushort target = 0) => new() {
            Kind = CoopSaveUpdateKind.OwnCreature, PartCount = part, Scene = "arena", ObjectPath = "boss",
            Key = 3, Amounts = [amount], TargetId = target, PartnerKey = "private-key"
        };

        void Upload() {
            Flush(sender);
            foreach (var frame in OvertakeAndDuplicate(wire.Frames)) room.Deliver(a, frame);
            wire.Frames.Clear();
        }

        void CheckRecipient(NetServerClient peer, params uint[] orders) {
            Flush(peer.UpdateManager);
            var dispatcher = new PendingDispatcher();
            var packets = new PacketManager(dispatcher);
            var seen = new List<CoopEvent>();
            packets.RegisterClientUpdatePacketHandler<CoopHitUpdate>(ClientUpdatePacketId.CoopHitUpdate, seen.Add);
            packets.RegisterClientUpdatePacketHandler<CoopSaveUpdate>(ClientUpdatePacketId.CoopSaveUpdate, seen.Add);
            var stale = new ClientUpdateManager { Transport = new CapturingTransport(legacy) };
            foreach (var frame in ((CapturingTransport) peer.TransportClient).Frames) Receive(stale, packets, frame);
            stale.BeginQuickEpoch(9);
            dispatcher.Drain();
            Require(seen.Count == 0, "Queued health events crossed a quick-load.");
            room.DispatchReplies(peer, packets, dispatcher);
            if (peer.Id == c.Id) {
                Require(seen.OfType<CoopHitUpdate>().Any(hit => hit.Kind == CoopHitKind.Freeze && hit.Took == 40),
                    "The clash freeze must still reach its recipient.");
            }
            Require(seen.Select(item => item.Order).SequenceEqual(orders) && seen.All(item =>
                    item.PlayerId == a.Id && item.TargetId == peer.Id && item.RoomTargets == null),
                $"Health delivery to {peer.Id} diverged at orders {string.Join(",", seen.Select(item => item.Order))}.");
        }
    }

    private static void CheckHealthSources(bool legacy, bool included, bool hitFirst) {
        var room = new HandoffRoom(legacy);
        using var host = room.Add("scene-host", "arena", true);
        using var striker = room.Add("striker", "arena");
        using var guest = room.Add("entrant", "arena");
        using var log = new HealthLog();
        var hitWire = new CapturingTransport(legacy);
        var snapshotWire = new CapturingTransport(legacy);
        var attack = new ClientUpdateManager { Transport = hitWire, SupportsRoomTargets = true };
        var entry = new ClientUpdateManager { Transport = snapshotWire };
        attack.SetCoopHitUpdate(new CoopHitUpdate {
            Scene = "arena", Path = "boss", Index = 2, Strike = 54, Sets = 3, Took = 7
        }, included ? [host.Id, guest.Id] : [host.Id]);
        entry.SetCoopSaveUpdate(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.OwnCreature, TargetId = guest.Id, Scene = "arena", ObjectPath = "boss",
            PartCount = 25, Key = 3, Amounts = [90]
        });
        var state = new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.OwnCreature, TargetId = guest.Id, Scene = "arena", ObjectPath = "boss",
            PartCount = 9, Key = 19, Sequence = 2, FsmName = "Control", StateName = "Idle",
            Values = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 90]
        };
        entry.SetCoopSaveUpdate(state);
        entry.SetCoopSaveUpdate(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.OwnCreature, TargetId = guest.Id, Scene = "arena", ObjectPath = "arm",
            PartCount = 9, Values = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1]
        });
        Flush(attack);
        Flush(entry);
        foreach (var hit in new[] { hitFirst, !hitFirst }) {
            foreach (var bytes in OvertakeAndDuplicate(hit ? hitWire.Frames : snapshotWire.Frames)) {
                room.Deliver(hit ? striker : host, bytes);
            }
            Flush(guest.UpdateManager);
        }
        var dispatcher = new PendingDispatcher();
        var packets = new PacketManager(dispatcher);
        var seen = new List<CoopEvent>();
        packets.RegisterClientUpdatePacketHandler<CoopHitUpdate>(ClientUpdatePacketId.CoopHitUpdate, seen.Add);
        packets.RegisterClientUpdatePacketHandler<CoopSaveUpdate>(ClientUpdatePacketId.CoopSaveUpdate, seen.Add);
        room.DispatchReplies(guest, packets, dispatcher);
        var snapshots = seen.OfType<CoopSaveUpdate>().ToArray();
        Require(seen.All(e => e.TargetId == guest.Id) && snapshots.All(e => e.PlayerId == host.Id) &&
                snapshots.Select(e => e.Order).SequenceEqual([1U, 2U, 3U]) && snapshots[1].Values[11] == 90 &&
                seen.Count == (included ? 4 : 3) && (!included || seen.OfType<CoopHitUpdate>().Single() is { Order: 1 } wound &&
                    wound.PlayerId == striker.Id),
            "Two senders may assign the same order to an entry snapshot and a hit.");
        if (included) {
            Require((seen[0] is CoopHitUpdate) == hitFirst,
                "The two independent transfers must exercise both arrival orders.");
        }
#if SSMP_TRACE_SCENE_HANDOFF
        log.Expect("server-route", 1, $"source={host.Id} ", "serverSceneHost=True", "origin=snapshot");
        log.Expect("server-route", 1, $"source={striker.Id} ", "serverSceneHost=False", "index=2 ", "strike=54 ");
        log.Expect("server-queued", 1, $"source={striker.Id} ", $"recipient={host.Id}");
        log.Expect("client-dispatched", 1, $"source={host.Id} ", $"target={guest.Id} ", "amount=90");
        if (included) {
            log.Expect("server-queued", 1, $"source={striker.Id} ", $"recipient={guest.Id}");
            log.Expect("client-dispatched", 1, $"source={striker.Id} ", $"target={guest.Id} ", "index=2 ", "amount=7");
        }
        log.Expect("server-route", 2, $"source={host.Id} ", "part=9 ", "life=2 ", "reportedHp=90", "origin=state");
        log.Expect("client-dispatched", 2, $"source={host.Id} ", "part=9 ", "reportedHp=90");
        Require(log.Lines.All(line => !line.Contains("object='arm'") && !line.Contains("sets=19")) &&
                log.Count("server-queued") == (included ? 4 : 3) && log.Count("client-dispatched") == seen.Count - 1,
            "Health traces must keep distinct senders and the actual membership snapshot.");
#else
        Require(log.Lines.Count == 0, "Health diagnostics ran in the regular build.");
#endif
    }

    private sealed class HealthLog : ILogger, IDisposable {
        internal readonly List<string> Lines = [];

        private readonly object? _gate;
        internal bool LoggedUnderLock { get; private set; }

        internal HealthLog(ClientUpdateManager? client = null) {
            if (client != null) {
                _gate = typeof(ClientUpdateManager).GetProperty("Lock", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(client)!;
            }
            Logger.AddLogger(this);
        }

        public void Dispose() => ((List<ILogger>) typeof(Logger).GetField("Loggers",
            BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!).Remove(this);

        public void Info(string message) {
            if (!message.StartsWith("[Scene handoff] health ")) return;
            if (_gate != null && Monitor.IsEntered(_gate)) LoggedUnderLock = true;
            Lines.Add(message);
        }

        internal int Count(string stage) => Lines.Count(line => line.Contains($" health {stage} "));

        internal void Expect(string stage, uint order, params string[] fields) {
            Require(Lines.Count(line => line.Contains($" health {stage} ") && line.Contains($" order={order} ") &&
                    fields.All(line.Contains)) == 1, $"Missing or repeated {stage} #{order} {string.Join(" ", fields)}.");
        }

        public void Message(string message) { }
        public void Debug(string message) { }
        public void Warn(string message) { }
        public void Error(string message) { }
    }
}
