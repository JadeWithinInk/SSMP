extern alias production;

using System.Collections.Concurrent;
using System.Reflection;
using production::SSMP.Game.Client.Entity;
using production::SSMP.Game.Server;
using production::SSMP.Game.Settings;
using production::SSMP.Logging;
using production::SSMP.Networking;
using production::SSMP.Networking.Client;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Networking.Packet.Update;
using production::SSMP.Networking.Server;
using production::SSMP.Ui;
using SessionPlayer = production::SSMP.Game.Client.ClientPlayerData;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static partial class CoopEventOrderCheck {
    public static void RunSceneHandoff() {
        CheckOldConnectionTimeout();
        CheckReopenDuringBroadcast();
        CheckJoinDuringDisconnect();
        CheckRejoinWhileTimeoutDispatches();
        CheckWaitingRoomReplacement();
        CheckOverlappingSaveMembers();
        CheckConcurrentHandoffs();
        CheckRepeatedSceneEntries();
        CheckConnectionAndEntryOrder();
        foreach (var legacy in new[] { false, true }) {
            CheckHealthDelivery(legacy);
            foreach (var included in new[] { false, true }) {
                CheckHealthSources(legacy, included, hitFirst: true);
                CheckHealthSources(legacy, included, hitFirst: false);
            }
            CheckRescueGeneration(legacy, stale: true);
            CheckRescueGeneration(legacy, stale: true, standingPeer: true);
            CheckRescueGeneration(legacy, stale: false);
            CheckRecoveryAfterRoomEnd(legacy, returnFirst: false);
            CheckRecoveryAfterRoomEnd(legacy, returnFirst: true);
            CheckRecoveryAfterRoomEnd(legacy, returnFirst: true, confirmedDeath: true);
            CheckRecoveryAfterRoomEnd(legacy, returnFirst: true, victory: true);
            CheckPendingParty(legacy);
            foreach (var reason in Enum.GetValues<DisconnectCause>()) {
                CheckDisconnect(legacy, reason, host: true);
                CheckDisconnect(legacy, reason, host: false);
            }
        }
        CheckOverlappingVisits();
        CheckSceneHandoff(permanentDeath: false);
        CheckSceneHandoff(permanentDeath: true);
        CheckSplitReentry();
        CheckSceneChangeAcrossLoad();
        CheckPendingRole(transferAfterEntry: false);
        CheckPendingRole(transferAfterEntry: true);
        foreach (var destination in new[] { "empty", "occupied", "arena", "" }) {
            CheckLateSceneResend(destination);
            foreach (var legacy in new[] { true, false }) {
                foreach (var host in new[] { true, false }) {
                    foreach (var split in new[] { false, true }) {
                        CheckSceneChange(legacy, host, split, destination);
                    }
                }
            }
        }
        Console.WriteLine("Scene handoff passed: disconnects, timeouts, reconnects, departures, re-entry, " +
                          "reordered transitions, permanent death, role dispatch and health delivery.");
    }

    private static void CheckOldConnectionTimeout() {
        var room = new HandoffRoom(true);
        NetServerClient.ResetIds();
        using var closing = room.AddLink("closing");
        NetServerClient.ResetIds();
        using (var reopened = room.AddLink("reopened")) {
            closing.Dispose();
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            typeof(NetServerClient).GetField("_lastId", flags)!.SetValue(null, reopened.Id);
            using var additional = room.AddLink("additional");
            Require(additional.Id != reopened.Id, "A closing lobby released a new connection's reserved ID.");
        }
        NetServerClient.ResetIds();
        using var previous = room.Add("previous", "old", true);
        room.Network.OnClientDisconnect(previous.Id);
        room.Players.Clear();
        NetServerClient.ResetIds();
        using var current = room.Add("current", "arena", true);
        Require(current.Id == previous.Id, "Reopening a lobby must reuse the first player ID in this check.");
        Require(!room.Network.OnClientDisconnect(previous.Id, previous.ConnectionToken) && room.Network.IsCurrent(current),
            "A pending close detached the new owner of the ID.");
        var timeouts = 0;
        room.Network.ClientTimeoutEvent += _ => timeouts++;
        var timeout = typeof(NetServer).GetMethod("HandleClientTimeout", BindingFlags.Instance | BindingFlags.NonPublic)!;
        timeout.Invoke(room.Network, [previous]);
        Require(timeouts == 0 && room.Network.GetUpdateManagerForClient(current.Id) == current.UpdateManager &&
                room.Players.TryGetValue(current.Id, out var player) && player.IsSceneHost && player.CurrentScene == "arena",
            "A late timeout from an earlier lobby disconnected the new owner of the ID.");
        typeof(ServerManager).GetMethod("OnClientTimeout", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(room.Server, [previous]);
        Require(room.Players.ContainsKey(current.Id), "A timeout already in dispatch removed the new lobby member.");
        timeout.Invoke(room.Network, [current]);
        timeout.Invoke(room.Network, [current]);
        Require(timeouts == 1 && room.Network.GetUpdateManagerForClient(current.Id) == null &&
                !room.Players.ContainsKey(current.Id), "The current connection should time out exactly once.");
    }

    private static void CheckReopenDuringBroadcast() {
        NetServerClient.ResetIds();
        var room = new HandoffRoom(true);
        using var old = room.Add("previous", "old", true);
        using var one = room.Add("one", "old");
        using var two = room.Add("two", "old");
        var first = room.Players.Keys.First(id => id != old.Id) == one.Id ? one : two;
        NetServerClient? replacement = null;
        try {
            FlushFirstDuringBroadcast(first.UpdateManager, (first == one ? two : one).UpdateManager,
                () => typeof(NetServer).GetMethod("HandleClientTimeout", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(room.Network, [old]),
                () => {
                    room.Players.Clear();
                    NetServerClient.ResetIds();
                    replacement = room.Add("current", "arena", true);
                }).GetAwaiter().GetResult();
            Require(replacement?.Id == old.Id && room.Players.TryGetValue(old.Id, out var player) &&
                    player.IsSceneHost && player.CurrentScene == "arena", "An old broadcast cleared a reopened lobby.");
        } finally {
            replacement?.Dispose();
        }
    }

    private static void CheckPendingParty(bool legacy) {
        var errors = new List<string>();
        foreach (var outcome in new[] { "leave", "death", "victory" }) {
            const string scene = "arena";
            var room = new HandoffRoom(legacy);
            using var a = room.Add("first", scene, true);
            using var b = room.Add("second", scene);
            using var c = room.Add("third", scene);
            var party = (BossParty) FindField(room.Server, "_bossParty").GetValue(room.Server)!;
            var original = new BossParty.Seat(a.Id, 1, scene);
            var fight = party.Request(original, "Boss Scene", [b.Id, c.Id], [original, new(b.Id, 1, scene), new(c.Id, 1, scene)]);
            var wires = new[] { a, b, c }.ToDictionary(link => link.Id, _ => new CapturingTransport(legacy));
            var senders = wires.ToDictionary(pair => pair.Key, pair => new ClientUpdateManager { Transport = pair.Value });
            Send(b, client => client.SetCoopSaveUpdate(new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.RescueOffer, Key = 7, Scene = scene, TargetId = a.Id
            }));
            Send(c, client => client.SetCoopSaveUpdate(new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.RescueOffer, Key = 107, Scene = scene, TargetId = a.Id
            }));
            Send(a, client => client.SetCoopSaveUpdate(new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.RescueLost, Sequence = 1, Scene = scene, Part = 1,
                Amounts = [b.Id, c.Id], Names = ["7", "107"], TargetId = CoopTargets.Everyone
            }));
            Send(a, client => {
                client.SetLeftScene(scene);
                client.SetEnterSceneData(scene, new(1, 0), false, 0, 2);
            });
            if (outcome == "victory") {
                Send(b, client => client.SetBossRoomUpdate(new BossRoomUpdate {
                    Kind = BossRoomUpdateKind.PartyFinished, SceneName = scene, Visit = 1,
                    Fight = fight, Path = "Boss Scene", VariableName = "victory"
                }));
                var dispatch = new PendingDispatcher();
                var packets = new PacketManager(dispatch);
                var wins = new List<BossRoomUpdate>();
                packets.RegisterClientUpdatePacketHandler<BossRoomUpdate>(ClientUpdatePacketId.BossRoomUpdate, wins.Add);
                Flush(c.UpdateManager);
                room.DispatchReplies(c, packets, dispatch);
                if (wins is not [{ Kind: BossRoomUpdateKind.PartyFinished, SceneName: scene, Visit: 1, VariableName: "victory" }])
                    errors.Add("missing victory");
                Send(b, client => client.SetCoopSaveUpdate(new CoopSaveUpdate {
                    Kind = CoopSaveUpdateKind.RescueStoodUp, Key = 7, TargetId = a.Id
                }));
                Send(c, client => client.SetCoopSaveUpdate(new CoopSaveUpdate {
                    Kind = CoopSaveUpdateKind.RescueStoodUp, Key = 107, TargetId = a.Id
                }));
                wins.Clear();
                Flush(a.UpdateManager);
                room.DispatchReplies(a, packets, dispatch);
                Require(wins is [
                        { Kind: BossRoomUpdateKind.PartyStarted, SceneName: scene, Visit: 2, Path: "Boss Scene" },
                        { Kind: BossRoomUpdateKind.PartyFinished, SceneName: scene, Visit: 2, Path: "Boss Scene", VariableName: "victory" }
                    ] && wins.All(word => word.Fight == fight),
                    $"A returning participant missed the prior victory: {string.Join(",", wins.Select(word => word.Kind))}.");
                Require(production::SSMP.Game.Client.BossPartyCompletion.Confirm(2, fight, ["victory"],
                    wins[1].Visit, wins[1].Fight, wins[1].VariableName, false) ==
                    production::SSMP.Game.Client.BossWinConfirmation.Finish, "A recorded victory could not be confirmed.");
                Send(c, client => client.SetBossRoomUpdate(new BossRoomUpdate {
                    Kind = BossRoomUpdateKind.PartyFinished, SceneName = scene, Visit = 1, Fight = fight, Path = "Boss Scene"
                }));
                Require(party.Waiting, "The returning player was credited before acknowledging victory.");
                Send(a, client => client.SetBossRoomUpdate(new BossRoomUpdate {
                    Kind = BossRoomUpdateKind.PartyFinished, SceneName = scene, Visit = 2, Fight = fight, Path = "Boss Scene"
                }));
                Require(!party.Waiting, "The returning party finished but the lobby remained closed.");
                continue;
            }
            Send(b, client => client.SetCoopSaveUpdate(new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.RescueStoodUp, Key = 7, TargetId = a.Id
            }));
            var returned = new BossParty.Seat(a.Id, 2, scene);
            Require(!party.Includes(fight, returned), "A pending cocoon resumed the old fight early.");
            if (outcome == "leave") Send(c, client => client.SetLeftScene(scene));
            else Send(c, client => client.SetCoopSaveUpdate(new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.RescueLost, Sequence = 1, Scene = scene, TargetId = a.Id
            }));
            if (!party.Includes(fight, returned)) errors.Add($"missing seat after {outcome}");

            void Send(NetServerClient link, Action<ClientUpdateManager> write) {
                var sender = senders[link.Id];
                write(sender);
                Flush(sender);
                room.Deliver(link, wires[link.Id].Frames[^1]);
            }
        }
        Require(errors.Count == 0, string.Join(", ", errors));
    }

    private static void CheckRescueGeneration(bool legacy, bool stale, bool standingPeer = false) {
        const string scene = "arena";
        var room = new HandoffRoom(legacy);
        using var last = room.Add("last", scene, true);
        using var waiting = room.Add("waiting", scene);
        using var peer = standingPeer ? room.Add("standing", scene) : null;
        var a = room.Players[last.Id];
        var b = room.Players[waiting.Id];
        var first = new CapturingTransport(legacy);
        var second = new CapturingTransport(legacy);
        var sender = new ClientUpdateManager { Transport = first };
        var victim = new ClientUpdateManager { Transport = second };
        SendRescue(CoopSaveUpdateKind.RescueOffer, 7);
        SendRescue(CoopSaveUpdateKind.RescueEnd, 7);
        SendRescue(CoopSaveUpdateKind.RescueOffer, 8);
        Require(b.Down && b.RescueKey == 8, "The new cocoon was not registered.");
        sender.SetCoopSaveUpdate(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.RescueLost, Sequence = 1, Scene = scene, TargetId = CoopTargets.Everyone,
            Part = 1, Amounts = [waiting.Id], Names = [stale ? "7" : "8"]
        });
        Flush(sender);
        room.Deliver(last, first.Frames[^1]);
        Require(a.DiedForGood, "The sender's own death still counts.");
        if (!stale) {
            Require(a.CurrentScene != scene && a.CurrentScene == b.CurrentScene, "A current wipe left the room open.");
            return;
        }
        var successor = peer == null ? b : room.Players[peer.Id];
        Require(successor.IsSceneHost && !a.IsSceneHost && b.IsSceneHost == (peer == null) &&
                a.CurrentScene == scene && b.CurrentScene == scene,
            $"An earlier rescue ended the current room: {a.CurrentScene}, {b.CurrentScene}, UDP={legacy}.");
        sender.SetLeftScene(scene);
        sender.SetEnterSceneData(scene, new(1, 0), false, 0, 2);
        Flush(sender);
        room.Deliver(last, first.Frames[^1]);
        SendRescue(CoopSaveUpdateKind.RescueEnd, 8);
        SendRescue(CoopSaveUpdateKind.RescueStoodUp, 8);
        Require(!b.Down && !a.DiedForGood && a.CurrentScene == scene && b.CurrentScene == scene &&
                room.Players.Values.Count(p => p.IsSceneHost) == 1,
            "The player who returned and the rescued player were left in separate visits.");

        void SendRescue(CoopSaveUpdateKind kind, ulong key) {
            victim.SetCoopSaveUpdate(new CoopSaveUpdate { Kind = kind, Scene = scene, Key = key, TargetId = last.Id });
            Flush(victim);
            room.Deliver(waiting, second.Frames[^1]);
        }
    }

    private static void CheckRecoveryAfterRoomEnd(bool legacy, bool returnFirst, bool confirmedDeath = false,
        bool victory = false) {
        const string scene = "arena";
        var room = new HandoffRoom(legacy);
        using var last = room.Add("last", scene, true);
        using var waiting = room.Add("waiting", scene);
        var a = room.Players[last.Id];
        var b = room.Players[waiting.Id];
        var party = (BossParty) FindField(room.Server, "_bossParty").GetValue(room.Server)!;
        var seat = new BossParty.Seat(last.Id, 1, scene);
        var fight = party.Request(seat, "Boss Scene", [waiting.Id], [seat, new(waiting.Id, 1, scene)]);
        var uplink = new CapturingTransport(legacy);
        var victimLink = new CapturingTransport(legacy);
        var sender = new ClientUpdateManager { Transport = uplink };
        var victim = new ClientUpdateManager { Transport = victimLink };
        Send(CoopSaveUpdateKind.RescueOffer, 7);
        sender.SetCoopSaveUpdate(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.RescueLost, Sequence = 1, Scene = scene, TargetId = waiting.Id,
            Part = 1, Amounts = [waiting.Id], Names = ["7"]
        });
        Flush(sender);
        room.Deliver(last, uplink.Frames[^1]);
        Require(fight != 0 && a.DiedForGood && a.CurrentScene != scene && b.CurrentScene == a.CurrentScene,
            "The return journey must be isolated from a potential wipe.");
        var retained = party.Waiting;
        if (returnFirst) Return();
        if (confirmedDeath) {
            Send(CoopSaveUpdateKind.RescueLost, 0);
            Send(CoopSaveUpdateKind.RescueEnd, 7);
            Require(!party.Waiting && b.DiedForGood && b.CurrentScene != scene && a.IsSceneHost,
                "A real wipe kept its old lobby or resumed the old instance.");
            return;
        }
        Send(CoopSaveUpdateKind.RescueEnd, 7);
        Send(CoopSaveUpdateKind.RescueStoodUp, 6);
        Require(b.CurrentScene != scene, "Ending a cocoon or an earlier revival is not proof of standing.");
        if (victory) {
            victim.SetBossRoomUpdate(new BossRoomUpdate {
                Kind = BossRoomUpdateKind.PartyFinished, SceneName = scene, Visit = 1, Fight = fight, Path = "Boss Scene"
            });
            Flush(victim);
            room.Deliver(waiting, victimLink.Frames[^1]);
        }
        Send(CoopSaveUpdateKind.RescueStoodUp, 7);
        if (victory) {
            Require(retained && !party.Waiting && b.CurrentScene == scene,
                "A victory received before standing left the lobby blocked.");
            return;
        }
        if (!returnFirst) Return();
        Send(CoopSaveUpdateKind.RescueOffer, 8);
        Send(CoopSaveUpdateKind.RescueEnd, 8);
        Send(CoopSaveUpdateKind.RescueStoodUp, 8);
        Require(retained && a.CurrentScene == scene && b.CurrentScene == scene &&
                !b.Down && !b.DiedForGood && a.IsSceneHost == returnFirst && b.IsSceneHost != returnFirst &&
                party.Includes(fight, new(waiting.Id, 1, scene)),
            $"Revival after a delayed report split the party: {a.CurrentScene}/{b.CurrentScene}, retained={retained}.");

        void Return() {
            sender.SetLeftScene(scene);
            sender.SetEnterSceneData(scene, new(1, 0), false, 0, 2);
            Flush(sender);
            room.Deliver(last, uplink.Frames[^1]);
            if (returnFirst) {
                Require(a.IsSceneHost && !party.Includes(fight, new(last.Id, 2, scene)),
                    "Re-entry before confirmation resumed the possibly lost fight.");
            }
        }

        void Send(CoopSaveUpdateKind kind, ulong key) {
            victim.SetCoopSaveUpdate(new CoopSaveUpdate {
                Kind = kind, Key = key, Sequence = kind == CoopSaveUpdateKind.RescueLost ? 1UL : 0UL,
                Scene = kind == CoopSaveUpdateKind.RescueStoodUp ? "" : scene, TargetId = last.Id
            });
            Flush(victim);
            room.Deliver(waiting, victimLink.Frames[^1]);
        }
    }

    private enum DisconnectCause { Disconnect, Timeout, Reconnect }

    private static void CheckConcurrentHandoffs() {
        var failures = new List<string>();
        foreach (var udp in new[] { false, true }) {
            foreach (var split in new[] { false, true }) CheckDoubleTimeout(udp, split, failures);
            foreach (var died in new[] { false, true }) CheckDisconnectingSuccessor(udp, died, failures);
            foreach (var hostTimesOut in new[] { false, true }) CheckEntryDuringTimeout(udp, hostTimesOut, failures);
        }
        Require(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static void CheckDoubleTimeout(bool udp, bool split, List<string> failures) {
        var room = new HandoffRoom(udp);
        using var old = room.Add("old", "arena", true);
        using var one = room.Add("one", "arena");
        using var two = room.Add("two", "arena");
        using var outside = room.Add("outside", "other", true);
        using var log = new TransferLog(old.Id);
        var departing = Task.Run(() => room.Disconnect(old, timeout: true));
        NetServerClient survivor;
        try {
            Require(log.Assigned.Wait(TimeSpan.FromSeconds(5)), "The first timeout did not choose a successor.");
            var interim = room.Players[one.Id].IsSceneHost ? one : two;
            survivor = interim == one ? two : one;
            if (split) Flush(survivor.UpdateManager);
            room.Disconnect(interim, timeout: true);
            if (split) Flush(survivor.UpdateManager);
        } finally {
            log.Resume.Set();
            departing.GetAwaiter().GetResult();
        }
        var authority = new SceneAuthority();
        authority.Set(false, -1, false);
        var dispatcher = new PendingDispatcher();
        var packets = new PacketManager(dispatcher);
        var takeovers = 0;
        packets.RegisterClientUpdatePacketHandler<HostTransfer>(ClientUpdatePacketId.SceneHostTransfer, role => {
            Require(role.SceneName == "arena", "The handoff targeted another scene.");
            if (authority.CanApply(role.OriginalOrder, true) &&
                authority.Set(!role.Demote, role.OriginalOrder, true)) takeovers++;
        });
        Flush(survivor.UpdateManager);
        room.DispatchReplies(survivor, packets, dispatcher);
        if (room.Players.Count != 2 || !room.Players[survivor.Id].IsSceneHost || !room.Players[outside.Id].IsSceneHost ||
            authority.Role != true || takeovers != 1) {
            failures.Add($"Double timeout UDP={udp} split={split} server={room.Players[survivor.Id].IsSceneHost} " +
                         $"client={authority.Role} takeovers={takeovers}");
        }
    }

    private static void CheckDisconnectingSuccessor(bool udp, bool died, List<string> failures) {
        var room = new HandoffRoom(udp);
        using var old = room.Add("old", "arena", true);
        using var one = room.Add("one", "arena");
        using var two = room.Add("two", "arena");
        var interim = room.Players.Keys.First(id => id != old.Id) == one.Id ? one : two;
        var survivor = interim == one ? two : one;
        var first = room.Players.Keys.First(id => id != interim.Id) == old.Id ? old : survivor;
        var second = first == old ? survivor : old;
        var selected = false;
        FlushFirstDuringBroadcast(first.UpdateManager, second.UpdateManager,
            () => room.Disconnect(interim, timeout: true), () => {
                var wire = new CapturingTransport(udp);
                var sender = new ClientUpdateManager { Transport = wire };
                if (died) {
                    sender.SetCoopSaveUpdate(new CoopSaveUpdate {
                        Kind = CoopSaveUpdateKind.RescueLost, Sequence = 1, Scene = "arena",
                        TargetId = CoopTargets.Everyone
                    });
                } else {
                    sender.SetLeftScene("arena");
                }
                Flush(sender);
                room.Deliver(old, wire.Frames.Single());
                selected = room.Players[survivor.Id].IsSceneHost && !room.Players[interim.Id].IsSceneHost;
            }).GetAwaiter().GetResult();
        if (!selected) failures.Add($"Selected a disconnecting successor UDP={udp} permanentDeath={died}");
    }

    private static void CheckEntryDuringTimeout(bool udp, bool hostTimesOut, List<string> failures) {
        var room = new HandoffRoom(udp);
        using var leaving = room.Add("leaving", "arena", hostTimesOut);
        using var one = room.Add("one", "");
        using var two = room.Add("two", "");
        var first = room.Players.Keys.First(id => id != leaving.Id) == one.Id ? one : two;
        var second = first == one ? two : one;
        if (!hostTimesOut) {
            room.Players[first.Id].CurrentScene = "arena";
            room.Players[first.Id].IsSceneHost = true;
        }
        FlushFirstDuringBroadcast(first.UpdateManager, second.UpdateManager,
            () => room.Disconnect(leaving, timeout: true), () => {
                if (!hostTimesOut) Move(first, enter: false);
                Move(second, enter: true);
                Flush(second.UpdateManager);
                if (hostTimesOut) Move(first, enter: true);
            }).GetAwaiter().GetResult();
        var dispatcher = new PendingDispatcher();
        var packets = new PacketManager(dispatcher);
        var rosters = new List<ClientPlayerAlreadyInScene>();
        var transfers = new List<HostTransfer>();
        packets.RegisterClientUpdatePacketHandler<ClientPlayerAlreadyInScene>(
            ClientUpdatePacketId.PlayerAlreadyInScene, rosters.Add);
        packets.RegisterClientUpdatePacketHandler<HostTransfer>(ClientUpdatePacketId.SceneHostTransfer, transfers.Add);
        Flush(second.UpdateManager);
        room.DispatchReplies(second, packets, dispatcher);
        if (rosters is not [{ SceneHost: true, PlayerEnterSceneList.Count: 0 }] || transfers.Count > 0 ||
            !room.Players[second.Id].IsSceneHost || room.Players[first.Id].IsSceneHost) {
            failures.Add($"Entry during timeout UDP={udp} hostLeft={hostTimesOut} " +
                         $"entry={rosters.SingleOrDefault()?.SceneHost} notifications={transfers.Count} " +
                         $"server={room.Players[second.Id].IsSceneHost}/{room.Players[first.Id].IsSceneHost}");
        }

        void Move(NetServerClient player, bool enter) {
            var wire = new CapturingTransport(udp);
            var sender = new ClientUpdateManager { Transport = wire };
            if (enter) sender.SetEnterSceneData("arena", new(1, 0), false, 0, 2);
            else sender.SetLeftScene("arena");
            Flush(sender);
            room.Deliver(player, wire.Frames.Single());
        }
    }

    private sealed class TransferLog : ILogger, IDisposable {
        private readonly string _prefix;
        internal readonly ManualResetEventSlim Assigned = new();
        internal readonly ManualResetEventSlim Resume = new();

        internal TransferLog(ushort old) {
            _prefix = $"Player {old} left scene. Host transferred to ";
            Logger.AddLogger(this);
        }

        public void Info(string message) {
            if (!message.StartsWith(_prefix, StringComparison.Ordinal)) return;
            Assigned.Set();
            Require(Resume.Wait(TimeSpan.FromSeconds(5)), "A transfer held up its successor.");
        }

        public void Dispose() {
            ((List<ILogger>) typeof(Logger).GetField("Loggers", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!)
                .Remove(this);
            Assigned.Dispose();
            Resume.Dispose();
        }

        public void Message(string message) { }
        public void Debug(string message) { }
        public void Warn(string message) { }
        public void Error(string message) { }
    }

    private static void CheckOverlappingSaveMembers() {
        var failures = new List<string>();
        foreach (var (name, key) in new[] { ("peer", "key"), ("renamed", "key"), ("peer", "different") }) {
            foreach (var oldId in new ushort[] { 1, 65534 }) {
                var group = new Dictionary<ushort, SessionPlayer>();
                var host = new SessionPlayer { Id = 0, Username = "host", SaveKey = "other" };
                var old = new SessionPlayer { Id = oldId, Username = "peer", SaveKey = "key" };
                var next = new SessionPlayer { Id = 2, Username = name, SaveKey = key };
                host.Join(group);
                old.Join(group);
                next.Join(group);
                var members = SessionPlayer.InSession(group);
                if (!members.SequenceEqual([host, next]) || !ReferenceEquals(group[oldId], old)) {
                    failures.Add($"{oldId} to {next.Id} ({name}/{key}) gave {members.Count} seats");
                }
                group.Remove(oldId);
                Require(SessionPlayer.InSession(group).SequenceEqual([host, next]), "Cleanup removed the replacement.");
            }
        }
        Require(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static void CheckWaitingRoomReplacement() {
        var errors = new List<string>();
        foreach (var legacy in new[] { false, true }) {
            foreach (var order in new[] { "together", "join-first", "leave-first" }) {
                var room = new HandoffRoom(legacy);
                using var observer = room.Add("host", "arena", true);
                var roster = new WaitingRoomRoster();
                roster.Open("host");
                roster.Join(1, "peer");
                roster.Ready(1, true);
                var resend = 0;
                var dispatcher = new PendingDispatcher();
                var packets = new PacketManager(dispatcher);
                packets.RegisterClientUpdatePacketHandler<PlayerConnect>(ClientUpdatePacketId.PlayerConnect, joined => {
                    if (roster.Join(joined.Id, joined.Username)) resend++;
                });
                packets.RegisterClientUpdatePacketHandler<ClientPlayerDisconnect>(ClientUpdatePacketId.PlayerDisconnect,
                    gone => roster.Leave(gone.Id));
                var sender = observer.UpdateManager;
                if (order == "leave-first") {
                    sender.AddPlayerDisconnectData(1, "peer");
                    Flush(sender);
                }
                sender.AddPlayerConnectData(2, "peer", "save");
                if (order == "join-first") Flush(sender);
                if (order != "leave-first") sender.AddPlayerDisconnectData(1, "peer");
                Flush(sender);
                room.DispatchReplies(observer, packets, dispatcher);
                roster.Ready(1, true);
                roster.Leave(9);
                if (resend != 1 || roster.Members(true) is not [{ Name: "host", Ready: true }, { Name: "peer", Ready: false }]) {
                    errors.Add($"UDP={legacy}, {order}: ready responses={resend}, names={string.Join(",", roster.Members(true).Select(m => m.Name))}");
                }
                roster.Ready(2, true);
                if (roster.Members(true) is not [_, { Ready: true }]) errors.Add("New readiness was lost.");
            }
        }
        Require(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    private static void CheckRejoinWhileTimeoutDispatches() {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        foreach (var legacy in new[] { false, true }) {
            var room = new HandoffRoom(legacy);
            using var old = room.Add("runner", "arena", true);
            using var observer = room.Add("peer", "arena");
            using var replacement = room.AddLink("runner");
            Require(typeof(NetServer).GetMethod("DetachClient", Flags)!.Invoke(room.Network, [old]) is true,
                "Timeout did not detach the previous connection.");
            var wire = new CapturingTransport(legacy);
            var sender = new ClientUpdateManager { Transport = wire };
            sender.SetEnterSceneData("other", new(1, 0), false, 0, 2);
            Flush(sender);
            room.Deliver(old, wire.Frames.Single());
            Require(room.Players[old.Id].CurrentScene == "arena" && !room.Players[observer.Id].IsSceneHost,
                "An update from the detached connection started a handoff before timeout cleanup.");
            var joined = room.Join(replacement);
            Require(joined.ConnectionResult == ServerConnectionResult.Accepted &&
                    joined.PlayerInfos.All(player => player.Id != old.Id), "The stale connection blocked a rejoin.");
            typeof(ServerManager).GetMethod("OnClientTimeout", Flags)!.Invoke(room.Server, [old]);
            Require(!room.Players.ContainsKey(old.Id) && room.Players[observer.Id].IsSceneHost &&
                    room.Network.IsCurrent(replacement), "Timeout cleanup lost the successor or new connection.");
            foreach (var link in new[] { observer, replacement }) {
                var dispatcher = new PendingDispatcher();
                var packets = new PacketManager(dispatcher);
                var left = new List<ClientPlayerDisconnect>();
                packets.RegisterClientUpdatePacketHandler<ClientPlayerDisconnect>(ClientUpdatePacketId.PlayerDisconnect, left.Add);
                Flush(link.UpdateManager);
                room.DispatchReplies(link, packets, dispatcher);
                Require(link == observer ? left is [{ TimedOut: true } gone] && gone.Id == old.Id : left.Count == 0,
                    $"Unexpected previous departure count {left.Count} for {link.Id}, new={replacement.Id}, UDP={legacy}.");
            }
        }
    }

    private static void CheckJoinDuringDisconnect() {
        var errors = new List<string>();
        foreach (var legacy in new[] { false, true }) {
            foreach (var timeout in new[] { false, true }) {
                var context = $"UDP={legacy}, timeout={timeout}";
                var room = new HandoffRoom(legacy);
                using var leaving = room.Add("old", "arena", true);
                using var peer = room.Add("peer", "arena");
                using var before = room.AddLink("before");
                var early = room.Join(before);
                var old = room.Players[leaving.Id];
                old.HasMapIcon = true;
                room.Players[peer.Id].HasMapIcon = true;
                var first = room.Players.Keys.First(id => id != leaving.Id) == peer.Id ? peer : before;
                var second = first == peer ? before : peer;
                var party = (BossParty) FindField(room.Server, "_bossParty").GetValue(room.Server)!;
                using var fresh = room.AddLink("fresh");
                using var returning = room.AddLink("old");
                ServerInfo joined, rejoined;
                var broadcast = FlushFirstDuringBroadcast(first.UpdateManager, second.UpdateManager,
                    () => room.Disconnect(leaving, timeout), () =>
                        Require(Monitor.TryEnter(party, TimeSpan.FromSeconds(3)), $"Broadcast held the party lock ({context})."));
                try {
                    Require(SpinWait.SpinUntil(() => !old.IsSceneHost, TimeSpan.FromSeconds(3)) &&
                            room.Players.ContainsKey(old.Id), $"Missed the interval before removal ({context}).");
                    joined = room.Join(fresh);
                    rejoined = room.Join(returning);
                } finally {
                    Monitor.Exit(party);
                    broadcast.GetAwaiter().GetResult();
                }

                var dispatcher = new PendingDispatcher();
                var packets = new PacketManager(dispatcher);
                var left = new List<ClientPlayerDisconnect>();
                packets.RegisterClientUpdatePacketHandler<ClientPlayerDisconnect>(ClientUpdatePacketId.PlayerDisconnect, left.Add);
                Flush(before.UpdateManager);
                room.DispatchReplies(before, packets, dispatcher);
                Require(early.PlayerInfos.Any(p => p.Id == old.Id) && left is [{ IsReliable: true } gone] &&
                        gone.Id == old.Id && gone.TimedOut == timeout, $"Early join lost the departure ({context}).");
                Require(!room.Players.ContainsKey(old.Id) && room.Players[peer.Id].IsSceneHost,
                    $"The remaining scene member did not take over ({context}).");
                using var after = room.AddLink("after");
                var late = room.Join(after);
                var roster = joined.PlayerInfos.Select(p => p.Id).ToHashSet();
                if (joined.PlayerInfos.Count != 2 || !roster.SetEquals([peer.Id, before.Id])) {
                    errors.Add($"Fresh roster [{string.Join(",", joined.PlayerInfos.Select(p => p.Username))}] ({context})");
                }
                if (rejoined.ConnectionResult != ServerConnectionResult.Accepted) {
                    errors.Add($"Rejoin rejected: {rejoined.ConnectionRejectedMessage} ({context})");
                } else {
                    Require(rejoined.PlayerInfos.Count == 3 && rejoined.PlayerInfos.All(p => p.Id != old.Id) &&
                            rejoined.PlayerInfos.Any(p => p.Id == fresh.Id), $"Bad rejoin roster ({context}).");
                    Require(late.PlayerInfos.Count == 4 && late.PlayerInfos.Single(p => p.Username == "old").Id == returning.Id,
                        $"The new connection was lost after cleanup ({context}).");
                }

                var icons = new List<PlayerMapUpdate>();
                var freshPackets = new PacketManager(dispatcher);
                freshPackets.RegisterClientUpdatePacketHandler<PlayerMapUpdate>(ClientUpdatePacketId.PlayerMapUpdate, icons.Add);
                freshPackets.RegisterClientUpdatePacketHandler<PlayerConnect>(ClientUpdatePacketId.PlayerConnect,
                    p => roster.Add(p.Id));
                freshPackets.RegisterClientUpdatePacketHandler<ClientPlayerDisconnect>(ClientUpdatePacketId.PlayerDisconnect,
                    p => roster.Remove(p.Id));
                Flush(fresh.UpdateManager);
                room.DispatchReplies(fresh, freshPackets, dispatcher);
                if (icons is not [{ HasIcon: true } icon] || icon.Id != peer.Id) errors.Add($"Wrong map icons ({context})");

                foreach (var link in new[] { before, returning, after, fresh }) {
                    if (!room.Players.ContainsKey(link.Id)) continue;
                    var wire = new CapturingTransport(legacy);
                    var sender = new ClientUpdateManager { Transport = wire };
                    sender.SetEnterSceneData("arena", new(1, 0), false, 0, 1);
                    Flush(sender);
                    room.Deliver(link, wire.Frames.Single());
                    if (link != fresh) continue;
                    sender.SetBossRoomUpdate(new BossRoomUpdate {
                        Kind = BossRoomUpdateKind.RequestParty, SceneName = "arena", Visit = 1, Path = "Boss Scene",
                        Peers = roster.ToArray()
                    });
                    Flush(sender);
                    room.Deliver(link, wire.Frames[^1]);
                }
                if (!party.Waiting) {
                    errors.Add($"Boss request failed for {fresh.Id}, peers [{string.Join(",", roster)}], " +
                               $"players [{string.Join(",", room.Players.Keys)}] ({context})");
                    continue;
                }
                using var waiting = room.AddLink("waiting");
                Require(room.Join(waiting).WaitingForBoss && !room.Players.ContainsKey(waiting.Id),
                    $"The next player bypassed the fight ({context}).");
            }
        }
        Require(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    private static void CheckDisconnect(bool legacy, DisconnectCause reason, bool host) {
        var room = new HandoffRoom(legacy);
        using var departing = room.Add("guest", "arena", host);
        using var peer = room.Add("peer", "arena", !host);
        using var observer = room.Add("observer", "arena");
        using var elsewhere = room.Add("elsewhere", "bench", true);
        using var replacement = reason == DisconnectCause.Reconnect ? room.AddLink("guest") : null;
        var players = room.Players;
        var old = players[departing.Id];
        var held = (ConcurrentDictionary<ushort, byte>) FindField(room.Server, "_heldUpTold").GetValue(room.Server)!;
        held[departing.Id] = 0;
        var context = $"{reason}, UDP={legacy}, host={host}";

        var first = players.First(p => p.Key == peer.Id || p.Key == observer.Id).Key == peer.Id ? peer : observer;
        var second = first == peer ? observer : peer;
        FlushFirstDuringBroadcast(first.UpdateManager, second.UpdateManager, Disconnect,
            reason == DisconnectCause.Timeout ? () => typeof(ServerManager)
                .GetMethod("OnPlayerDisconnect", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(room.Server, [departing.Id]) : null).GetAwaiter().GetResult();

        Require(!players.ContainsKey(departing.Id) && !held.ContainsKey(departing.Id) &&
                room.Network.GetUpdateManagerForClient(departing.Id) == null && !old.IsSceneHost && old.CurrentScene == "",
            $"Stale player or link after {context}.");
        Require(players[peer.Id].IsSceneHost != players[observer.Id].IsSceneHost &&
                (host || players[peer.Id].IsSceneHost) && players[elsewhere.Id].IsSceneHost,
            $"Incorrect scene ownership after {context}.");
        CheckRecipient(first);
        CheckRecipient(second);
        CheckRecipient(elsewhere);

        void Disconnect() {
            if (replacement != null) {
                var result = room.Join(replacement);
                Require(result.ConnectionResult == ServerConnectionResult.Accepted && players.ContainsKey(replacement.Id),
                    $"Reconnect failed to replace the old player ({context}).");
            } else {
                room.Disconnect(departing, reason == DisconnectCause.Timeout);
            }
        }

        void CheckRecipient(NetServerClient target) {
            var dispatcher = new PendingDispatcher();
            var packets = new PacketManager(dispatcher);
            var left = new List<ClientPlayerDisconnect>();
            var joined = new List<PlayerConnect>();
            var rooms = new List<ClientPlayerRoom>();
            var roles = new List<HostTransfer>();
            var departures = 0;
            packets.RegisterClientUpdatePacketHandler<ClientPlayerDisconnect>(ClientUpdatePacketId.PlayerDisconnect, left.Add);
            packets.RegisterClientUpdatePacketHandler<PlayerConnect>(ClientUpdatePacketId.PlayerConnect, joined.Add);
            packets.RegisterClientUpdatePacketHandler<ClientPlayerRoom>(ClientUpdatePacketId.PlayerRoom, rooms.Add);
            packets.RegisterClientUpdatePacketHandler<HostTransfer>(ClientUpdatePacketId.SceneHostTransfer, roles.Add);
            packets.RegisterClientUpdatePacketHandler(ClientUpdatePacketId.PlayerLeaveScene, () => departures++);
            Flush(target.UpdateManager);
            room.DispatchReplies(target, packets, dispatcher);
            var recipient = players[target.Id];
            Require(left is [{ Username: "guest" } one] && one.Id == departing.Id &&
                    one.TimedOut == (reason == DisconnectCause.Timeout),
                $"{recipient.Username} received {left.Count} disconnects ({context}), expected one with the correct reason.");
            Require(departures == 0 && rooms is [{ SceneName: "" } roomUpdate] && roomUpdate.Id == departing.Id,
                $"Incorrect room clearing for {recipient.Username} ({context}).");
            Require(replacement == null ? joined.Count == 0 : joined is [{ Username: "guest" } join] && join.Id == replacement.Id,
                $"Incorrect replacement notification for {recipient.Username} ({context}).");
            Require(host && target != elsewhere
                    ? roles is [{ SceneName: "arena" } role] && role.Demote != recipient.IsSceneHost
                    : roles.Count == 0,
                $"Incorrect handoff for {recipient.Username} ({context}).");
        }
    }

    private static Task FlushFirstDuringBroadcast(ServerUpdateManager first, ServerUpdateManager second, Action disconnect,
        Action? simultaneousLeave = null) {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(ServerUpdateManager).BaseType!;
        var gate = type.GetProperty("Lock", Flags)!;
        var firstLock = gate.GetValue(first)!;
        var pending = (ClientUpdatePacket) type.GetProperty("CurrentUpdatePacket", Flags)!.GetValue(first)!;
        Task broadcast;
        bool queued;
        lock (gate.GetValue(second)!) {
            broadcast = Task.Run(disconnect);
            queued = SpinWait.SpinUntil(() => {
                lock (firstLock) {
                    return pending.SendingData.ContainsKey(ClientUpdatePacketId.PlayerDisconnect);
                }
            }, TimeSpan.FromSeconds(3));
            if (queued) {
                Flush(first);
                simultaneousLeave?.Invoke();
            }
        }
        if (!queued) broadcast.GetAwaiter().GetResult();
        Require(queued, "The first peer did not get a disconnect before the second peer was released.");
        return broadcast;
    }

    private static void CheckOverlappingVisits() {
        var room = new HandoffRoom(true);
        using var first = room.Add("first", "arena", true);
        using var other = room.Add("other", "");
        var a = new CapturingTransport(true);
        var b = new CapturingTransport(true);
        var firstClient = new ClientUpdateManager { Transport = a };
        var otherClient = new ClientUpdateManager { Transport = b };
        otherClient.SetEnterSceneData("arena", new(1, 2), false, 0, 2);
        Flush(otherClient);
        room.Deliver(other, b.Frames[^1]);
        firstClient.SetLeftScene("arena");
        Flush(firstClient);
        room.Deliver(first, a.Frames[^1]);
        otherClient.SetLeftScene("arena");
        Flush(otherClient);
        room.Deliver(other, b.Frames[^1]);
        firstClient.SetEnterSceneData("arena", new(2, 1), false, 0, 2);
        Flush(firstClient);
        room.Deliver(first, a.Frames[^1]);
        Flush(first.UpdateManager);
        var dispatcher = new PendingDispatcher();
        var packets = new PacketManager(dispatcher);
        var seen = new List<string>();
        packets.RegisterClientUpdatePacketHandler<ClientPlayerEnterScene>(ClientUpdatePacketId.PlayerEnterScene,
            _ => seen.Add("stale entry"));
        packets.RegisterClientUpdatePacketHandler<ClientPlayerAlreadyInScene>(ClientUpdatePacketId.PlayerAlreadyInScene,
            roster => seen.Add($"roster {roster.PlayerEnterSceneList.Count}"));
        packets.RegisterClientUpdatePacketHandler<ClientPlayerRoom>(ClientUpdatePacketId.PlayerRoom,
            update => seen.Add($"room '{update.SceneName}'"));
        room.DispatchReplies(first, packets, dispatcher);
        Require(seen.SequenceEqual(["roster 0", "room ''"]),
            $"The previous visit leaked into re-entry: {string.Join(", ", seen)}.");
    }

    private static void CheckConnectionAndEntryOrder() {
        foreach (var legacy in new[] { false, true }) {
            var wire = new CapturingTransport(legacy);
            var server = new ServerUpdateManager { Transport = wire };
            var client = new ClientUpdateManager { Transport = new CapturingTransport(legacy) };
            var dispatcher = new PendingDispatcher();
            var packets = new PacketManager(dispatcher);
            var seen = new List<string>();
            packets.RegisterClientUpdatePacketHandler<PlayerConnect>(ClientUpdatePacketId.PlayerConnect,
                player => seen.Add($"connect {player.Id}"));
            packets.RegisterClientUpdatePacketHandler<ClientPlayerEnterScene>(ClientUpdatePacketId.PlayerEnterScene,
                entry => seen.Add($"enter {entry.Id}"));
            packets.RegisterClientUpdatePacketHandler<ClientPlayerDisconnect>(ClientUpdatePacketId.PlayerDisconnect,
                player => seen.Add($"disconnect {player.Id}"));
            server.AddPlayerConnectData(12, "peer", "key");
            Flush(server);
            server.AddPlayerEnterSceneData(12, "arena", new(1, 2), false, 0);
            Flush(server);
            server.AddPlayerDisconnectData(12, "peer");
            Flush(server);
            foreach (var frame in OvertakeAndDuplicate(wire.Frames)) Receive(client, packets, frame);
            dispatcher.Drain();
            Require(seen.SequenceEqual(["connect 12", "enter 12", "disconnect 12"]),
                $"Room membership out of order (UDP={legacy}): {string.Join(", ", seen)}.");
        }
    }

    private static void CheckPendingRole(bool transferAfterEntry) {
        var room = new HandoffRoom(true);
        using var oldHost = room.Add("host", "arena", true);
        using var first = room.Add("first", "arena");
        using var second = room.Add("second", "arena");
        Leave(oldHost);
        var successor = room.Players[first.Id].IsSceneHost ? first : second;
        var peer = successor == first ? second : first;
        Leave(successor, returnToArena: true);
        if (transferAfterEntry) Leave(peer);

        var dispatcher = new PendingDispatcher();
        var packets = new PacketManager(dispatcher);
        var authority = new SceneAuthority();
        packets.RegisterClientUpdatePacketHandler<ClientPlayerAlreadyInScene>(ClientUpdatePacketId.PlayerAlreadyInScene,
            roster => Apply(roster.SceneHost, roster.OriginalOrder, false));
        packets.RegisterClientUpdatePacketHandler<HostTransfer>(ClientUpdatePacketId.SceneHostTransfer,
            role => Apply(!role.Demote, role.OriginalOrder, true));
        Flush(successor.UpdateManager);
        room.DispatchReplies(successor, packets, dispatcher);
        Require(room.Players[successor.Id].IsSceneHost == transferAfterEntry && authority.Role == transferAfterEntry,
            $"Same-frame re-entry expected host={transferAfterEntry}, received host={authority.Role}.");

        void Apply(bool host, long order, bool transfer) {
            if (authority.CanApply(order, transfer)) authority.Set(host, order, transfer);
        }

        void Leave(NetServerClient link, bool returnToArena = false) {
            var wire = new CapturingTransport(true);
            var sender = new ClientUpdateManager { Transport = wire };
            sender.SetLeftScene("arena");
            if (returnToArena) sender.SetEnterSceneData("arena", new(3, 0), true, 0, 2);
            Flush(sender);
            room.Deliver(link, wire.Frames.Single());
        }
    }

    private static void CheckRepeatedSceneEntries() {
        var earlier = new ClientPlayerEnterScene { Id = 1, SceneName = "hall" };
        var otherScene = new ClientPlayerEnterScene { Id = 1, SceneName = "cave" };
        var reentry = new ClientPlayerEnterScene { Id = 1, SceneName = "hall" };
        var otherPlayer = new ClientPlayerEnterScene { Id = 2, SceneName = "hall" };
        var firstLeave = new ClientPlayerLeaveScene { Id = 1, SceneName = "hall" };
        var lastLeave = new ClientPlayerLeaveScene { Id = 1, SceneName = "hall" };
        var unrelatedLeave = new ClientPlayerLeaveScene { Id = 1, SceneName = "cave" };
        var otherLeave = new ClientPlayerLeaveScene { Id = 2, SceneName = "hall" };
        var packet = new ClientUpdatePacket();
        packet.SetSendingPacketData(ClientUpdatePacketId.PlayerEnterScene, new PacketDataCollection<ClientPlayerEnterScene> {
            DataInstances = { earlier, reentry, otherScene, otherPlayer }
        });
        packet.SetSendingPacketData(ClientUpdatePacketId.PlayerLeaveScene, new PacketDataCollection<ClientPlayerLeaveScene> {
            DataInstances = { firstLeave, lastLeave, unrelatedLeave, otherLeave }
        });
        packet.SetSendingPacketData(ClientUpdatePacketId.PlayerRoom, new PacketDataCollection<ClientPlayerRoom> {
            DataInstances = {
                new ClientPlayerRoom { Id = 1, SceneName = "cave" }, new ClientPlayerRoom { Id = 2, SceneName = "hall" },
                new ClientPlayerRoom { Id = 1, SceneName = "hall" }, new ClientPlayerRoom { Id = 2, SceneName = "" }
            }
        });
        var dispatcher = new PendingDispatcher();
        var packets = new PacketManager(dispatcher);
        var seen = new List<GenericClientData>();
        packets.RegisterClientUpdatePacketHandler<ClientPlayerEnterScene>(ClientUpdatePacketId.PlayerEnterScene, seen.Add);
        packets.RegisterClientUpdatePacketHandler<ClientPlayerLeaveScene>(ClientUpdatePacketId.PlayerLeaveScene, seen.Add);
        packets.HandleClientUpdatePacket(packet, new QuickEpochFence());
        dispatcher.Drain();
        Require(seen.SequenceEqual([earlier, otherScene, otherPlayer, firstLeave, lastLeave, reentry, unrelatedLeave, otherLeave]),
            "Only the latest matching entry should move after the latest matching departure in the declared room.");
    }

    private sealed class HandoffServer(NetServer network, PacketManager packets)
        : ServerManager(network, packets, new ServerSettings()) {
        protected override bool IsRoomHost(ServerPlayerData player) => player.Username == "save-owner";
    }

    private sealed class HandoffRoom {
        private readonly PacketManager _packets = new();
        private readonly ConcurrentDictionary<ushort, NetServerClient> _links;
        private readonly bool _legacy;
        internal readonly ConcurrentDictionary<ushort, ServerPlayerData> Players;
        internal readonly HandoffServer Server;
        internal readonly NetServer Network;

        internal HandoffRoom(bool legacy) {
            _legacy = legacy;
            Network = new NetServer(_packets);
            _links = (ConcurrentDictionary<ushort, NetServerClient>) FindField(Network, "_clientsById").GetValue(Network)!;
            Server = new HandoffServer(Network, _packets);
            Server.Initialize();
            Players = (ConcurrentDictionary<ushort, ServerPlayerData>) FindField(Server, "_playerData").GetValue(Server)!;
            typeof(ServerManager).GetMethod("RegisterPacketHandlers", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(Server, null);
        }

        internal NetServerClient AddLink(string name) {
            var link = new NetServerClient(new CapturingTransport(_legacy) { Identity = name }, _packets);
            _links[link.Id] = link;
            return link;
        }

        internal ServerInfo Join(NetServerClient link) {
            var name = link.TransportClient.GetUniqueIdentifier();
            var info = new ClientInfo { Username = name, AuthKey = name, HandshakeVersion = ModVersion.HandshakeVersion };
            var result = new ServerInfo();
            typeof(ServerManager).GetMethod("OnConnectionRequest", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(Server, [link, info, result]);
            return result;
        }

        internal void Disconnect(NetServerClient link, bool timeout) {
            if (timeout) {
                typeof(NetServer).GetMethod("HandleClientTimeout", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(Network, [link]);
                return;
            }
            var wire = new CapturingTransport(_legacy);
            var sender = new ClientUpdateManager { Transport = wire };
            sender.SetPlayerDisconnect();
            Flush(sender);
            Deliver(link, wire.Frames.Single());
        }

        internal NetServerClient Add(string name, string scene, bool host = false) {
            var link = AddLink(name);
            link.IsRegistered = true;
            Players[link.Id] = new ServerPlayerData(link.Id, name, name, name) {
                CurrentScene = scene, RoomsEntered = 1, IsSceneHost = host, ConnectionToken = link.ConnectionToken
            };
            return link;
        }

        internal void Deliver(NetServerClient sender, byte[] bytes, Action? afterDispatch = null) {
            var ingress = sender.UpdateManager;
            foreach (var frame in Read<ServerUpdatePacket, ServerUpdatePacketId>(bytes)) {
                ingress.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(frame);
                foreach (var ready in ingress.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(frame)) {
                    Network.DispatchUpdate(sender, ready);
                    afterDispatch?.Invoke();
                }
            }
        }

        internal void DispatchReplies(NetServerClient target, PacketManager packets, PendingDispatcher dispatcher) {
            var recipient = new ClientUpdateManager { Transport = new CapturingTransport(_legacy) };
            foreach (var frame in OvertakeAndDuplicate(((CapturingTransport) target.TransportClient).Frames)) {
                Receive(recipient, packets, frame);
            }
            dispatcher.Drain();
        }
    }

    private static void CheckSceneChange(bool legacy, bool host, bool split, string destination) {
        var room = new HandoffRoom(legacy);
        using var mover = room.Add("mover", "arena", host);
        using var peer = room.Add("peer", "arena", !host);
        using var resident = room.Add("resident", "occupied", true);
        var player = room.Players[mover.Id];
        var upload = new CapturingTransport(legacy);
        var sender = new ClientUpdateManager { Transport = upload };
        SetField(sender, "_localSequence", ushort.MaxValue);
        sender.SetLeftScene("arena");
        if (split) Flush(sender);
        if (destination == "") {
            sender.SetEnterSceneData("passing", new(1, 0), false, 0, 2);
            sender.SetLeftScene("passing");
        } else {
            sender.SetEnterSceneData(destination, new(2, 0), true, 0, 2);
        }
        Flush(sender);

        var context = $"UDP={legacy}, host={host}, split={split}, target='{destination}'";
        if (split) {
            room.Deliver(mover, upload.Frames[1]);
            Require(player.CurrentScene == "arena" && player.IsSceneHost == host && player.RoomsEntered == 1,
                $"The second packet bypassed the missing departure ({context}).");
        }
        foreach (var wire in OvertakeAndDuplicate(upload.Frames)) {
            room.Deliver(mover, wire, () => Flush(peer.UpdateManager));
        }
        var expectedHost = destination == "empty";
        Require(player.CurrentScene == destination && player.IsSceneHost == expectedHost &&
                player.RoomsEntered == (destination == "" ? 1 : 2) &&
                room.Players[peer.Id].IsSceneHost && room.Players[resident.Id].IsSceneHost,
            $"Wrong handoff ({context}): scene='{player.CurrentScene}', host={player.IsSceneHost}, " +
            $"visit={player.RoomsEntered}, peerHost={room.Players[peer.Id].IsSceneHost}.");

        var dispatcher = new PendingDispatcher();
        var handlers = new PacketManager(dispatcher);
        var seen = new List<string>();
        handlers.RegisterClientUpdatePacketHandler<ClientPlayerLeaveScene>(ClientUpdatePacketId.PlayerLeaveScene,
            leave => seen.Add($"left {leave.SceneName}"));
        handlers.RegisterClientUpdatePacketHandler<ClientPlayerEnterScene>(ClientUpdatePacketId.PlayerEnterScene,
            entry => seen.Add($"entered {entry.SceneName}"));
        var transfers = new List<HostTransfer>();
        handlers.RegisterClientUpdatePacketHandler<HostTransfer>(ClientUpdatePacketId.SceneHostTransfer, transfers.Add);
        room.DispatchReplies(peer, handlers, dispatcher);
        Require(seen.SequenceEqual(destination == "arena" ? ["left arena", "entered arena"] : ["left arena"]) &&
                (host ? transfers is [{ SceneName: "arena", Demote: false }] : transfers.Count == 0),
            $"Wrong peer dispatch ({context}): {string.Join(", ", seen)}, transfers={transfers.Count}.");

        var roles = new List<ClientPlayerAlreadyInScene>();
        var responses = new PacketManager(dispatcher);
        responses.RegisterClientUpdatePacketHandler<ClientPlayerAlreadyInScene>(ClientUpdatePacketId.PlayerAlreadyInScene,
            roles.Add);
        Flush(mover.UpdateManager);
        room.DispatchReplies(mover, responses, dispatcher);
        Require(destination == "" ? roles.Count == 0 :
                roles.Count == 1 && roles[0].SceneName == destination && roles[0].SceneHost == expectedHost,
            $"Wrong role for the entering player ({context}).");
    }

    private static void CheckSceneChangeAcrossLoad() {
        var room = new HandoffRoom(true);
        using var mover = room.Add("mover", "arena", true);
        using var peer = room.Add("peer", "arena");
        var player = room.Players[mover.Id];
        var upload = new CapturingTransport(true);
        var sender = new ClientUpdateManager { Transport = upload };
        sender.SetLeftScene("arena");
        sender.SetEnterSceneData("passing", new(1, 0), false, 0, 2);
        sender.SetLeftScene("passing");
        sender.SetEnterSceneData("next", new(2, 0), false, 0, 3);
        Flush(sender);
        var pending = Read<ServerUpdatePacket, ServerUpdatePacketId>(upload.Frames.Single()).Single().GetPacketData();
        Require(pending[ServerUpdatePacketId.PlayerLeaveScene] is ServerPlayerLeaveScene { SceneName: "arena" } &&
                pending[ServerUpdatePacketId.PlayerEnterScene] is ServerPlayerEnterScene { NewSceneName: "next", Visit: 3 },
            "Rapid room changes must retain the first departure and last arrival.");

        sender.SetLeftScene("next");
        sender.BeginQuickEpoch(7);
        mover.UpdateManager.BeginQuickEpoch(7);
        player.ResetSpatialState();
        room.Deliver(mover, upload.Frames[0]);
        Require(player.CurrentScene == "arena" && player.IsSceneHost && !room.Players[peer.Id].IsSceneHost,
            "The previous world handed off a room after quick-load.");
        sender.SetEnterSceneData("restored", new(3, 0), true, 0, 4);
        Flush(sender);
        room.Deliver(mover, upload.Frames[^1]);
        Require(player.CurrentScene == "restored" && player.IsSceneHost && room.Players[peer.Id].IsSceneHost,
            "A fresh visit after quick-load did not hand off the old room.");
    }

    private static void CheckLateSceneResend(string destination) {
        var room = new HandoffRoom(true);
        using var mover = room.Add("mover", "arena", true);
        using var peer = room.Add("peer", "arena");
        using var resident = room.Add("resident", "occupied", true);
        var player = room.Players[mover.Id];
        var upload = new CapturingTransport(true);
        var sender = new ClientUpdateManager { Transport = upload };
        SetField(sender, "_localSequence", (ushort) 1);
        var lost = new ServerUpdatePacket { Sequence = 0 };
        if (destination != "") {
            lost.SetSendingPacketData(ServerUpdatePacketId.PlayerLeaveScene,
                new ServerPlayerLeaveScene { SceneName = "arena" });
            sender.SetEnterSceneData(destination, new(3, 0), true, 0, 3);
        } else {
            lost.SetSendingPacketData(ServerUpdatePacketId.PlayerEnterScene, new ServerPlayerEnterScene {
                NewSceneName = "arena", Position = new(2, 0), Visit = 2
            });
            sender.SetLeftScene("arena");
        }
        Flush(sender);
        room.Deliver(mover, upload.Frames.Single());
        sender.ResendReliableData(lost);
        Flush(sender);
        room.Deliver(mover, upload.Frames[^1]);
        Require(player.CurrentScene == destination && player.IsSceneHost == (destination == "empty") &&
                room.Players[peer.Id].IsSceneHost && room.Players[resident.Id].IsSceneHost,
            $"Late UDP resend ({destination}): scene='{player.CurrentScene}', host={player.IsSceneHost}, " +
            $"peerHost={room.Players[peer.Id].IsSceneHost}.");
    }

    private static void CheckSplitReentry() {
        var wire = new CapturingTransport(true);
        var server = new ServerUpdateManager { Transport = wire };
        server.AddPlayerLeaveSceneData(1, "arena");
        Flush(server);
        server.AddPlayerEnterSceneData(1, "arena", new(1, 0), true, 0);
        Flush(server);
        var dispatcher = new PendingDispatcher();
        var packets = new PacketManager(dispatcher);
        var recipient = new ClientUpdateManager { Transport = new CapturingTransport(true) };
        var seen = new List<string>();
        packets.RegisterClientUpdatePacketHandler<ClientPlayerLeaveScene>(ClientUpdatePacketId.PlayerLeaveScene,
            _ => seen.Add("leave"));
        packets.RegisterClientUpdatePacketHandler<ClientPlayerEnterScene>(ClientUpdatePacketId.PlayerEnterScene,
            _ => seen.Add("enter"));
        foreach (var frame in OvertakeAndDuplicate(wire.Frames)) Receive(recipient, packets, frame);
        dispatcher.Drain();
        Require(seen.SequenceEqual(["leave", "enter"]), $"Wrong peer re-entry order: {string.Join(", ", seen)}.");
    }

    private static void CheckSceneHandoff(bool permanentDeath) {
        const string room = "arena";
        var session = new HandoffRoom(false);
        var players = session.Players;
        using var departing = session.Add("departing", room, true);
        using var firstPeer = session.Add("peer1", room);
        using var secondPeer = session.Add("peer2", room);
        using var elsewhere = session.Add("elsewhere", "bench", true);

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

        foreach (var bytes in upload.Frames) {
            session.Deliver(departing, bytes);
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
