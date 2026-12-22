extern alias production;

using production::SSMP.Animation;
using production::SSMP.Animation.Effects;
using production::SSMP.Game.Client;
using production::SSMP.Game.Server;
using production::SSMP.Math;
using production::SSMP.Internals;
using production::SSMP.Networking.Client;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Networking.Packet.Update;
using production::SSMP.Networking.Server;
using static ProtocolCheck.CoopEventOrderCheck;

namespace ProtocolCheck;

internal static class PlayerRelayCheck {
    public static void Run() {
        foreach (var legacy in new[] { true, false }) {
            CheckPlayerSettings(legacy);
            CheckReentryRoster(legacy);
            foreach (var start in new ushort[] { 100, ushort.MaxValue }) {
                CheckMovement(legacy, start);
            }
        }
        CheckBayActions();
        CheckDashSlashes();
        CheckSceneAndEpoch();
        CheckConnectionAndIcon();
        CheckDownlink();
        Console.WriteLine("Player relay passed: reordered and wrapped frames, independent fields, mixed events, " +
                          "scene entry resends, quick-load epochs and queued client-bound movement.");
    }

    private const PlayerUpdateType Both = PlayerUpdateType.Position | PlayerUpdateType.Scale;

    private static void CheckDownlink() {
        foreach (var legacy in new[] { true, false }) {
            foreach (var start in new ushort[] { 99, ushort.MaxValue }) {
                var link = new Downlink(legacy, start);
                var gap = link.Send(server => server.AddCoopHitUpdateData(new CoopHitUpdate { Path = "first" }));
                var held = link.Send(server => {
                    var attack = new PlayerUpdate { Position = new(1, 0), Velocity = new(-7, 0), MapPosition = new(3, 0) };
                    var clip = (ushort) AnimationClip.DownstabTear;
                    attack.AnimationInfos.Add(new AnimationInfo { ClipId = clip, EffectInfo = [16] });
                    attack.SetClipState(1, clip, 0, null);
                    server.QueuePlayerUpdate(12, attack,
                        Both | PlayerUpdateType.MapPosition | PlayerUpdateType.Animation | PlayerUpdateType.ClipState);
                    server.AddCoopHitUpdateData(new CoopHitUpdate { PlayerId = 12, Path = "second" });
                });
                var latest = link.Send(server => server.QueuePlayerUpdate(12,
                    new PlayerUpdate { Position = new(2, 0), Velocity = new(7, 0), Scale = true }, Both));
                link.Receive(held);
                Require(link.Hits.Count == 0 && link.Last == null, "Missing reliable data did not delay the attack.");
                link.Receive(latest);
                Require(link.Last?.Velocity.X == 7 && link.Accepted == Both && link.Last.ReceivedOrder == start + 2L,
                    "Fresh movement waited for a hit or lost its unwrapped order.");
                link.Receive(gap);
                link.Receive(held);
                Require(link.Hits.SequenceEqual(["first", "second"]) && link.Last!.ReceivedOrder == start + 1L &&
                    link.Last.HasUpdate(PlayerUpdateType.MapPosition) && link.Last.MapPosition.X == 3 &&
                    link.Last.HasUpdate(PlayerUpdateType.Animation) && link.Last.HasUpdate(PlayerUpdateType.ClipState) &&
                    link.Last.AnimationInfos.Single().ClipId == (ushort) AnimationClip.DownstabTear,
                    "Rejecting movement lost the map sample or changed the queued attack.");
                Require(link.Accepted == PlayerUpdateType.None && link.Player.Position.X == 2 && link.Player.Scale,
                    $"legacy={legacy}, start={start}: accepted {link.Accepted} after release, " +
                    $"x={link.Player.Position.X}, scale={link.Player.Scale}.");
            }
        }
        CheckIndependentMovement();
        CheckEntryMovement(false);
        CheckEntryMovement(true);
    }

    private static void CheckIndependentMovement() {
        var link = new Downlink(false, 80);
        var earlier = link.Send(server => {
            server.QueuePlayerUpdate(12, new PlayerUpdate { Position = new(1, 0), Scale = true }, Both);
            server.QueuePlayerUpdate(13, new PlayerUpdate { Position = new(4, 0), Scale = true }, Both);
        });
        link.Receive(link.Send(server => server.QueuePlayerUpdate(12,
            new PlayerUpdate { Position = new(2, 0) }, PlayerUpdateType.Position)));
        link.Receive(earlier);
        Require(link.Player.Position.X == 2 && link.Player.Scale && link.Other.Position.X == 4 && link.Other.Scale,
            "New movement suppressed an independent turn or a different player.");

        var beforeTurn = link.Send(server => server.QueuePlayerUpdate(12,
            new PlayerUpdate { Position = new(3, 0), Scale = true }, Both));
        link.Receive(link.Send(server => server.QueuePlayerUpdate(12, new PlayerUpdate(), PlayerUpdateType.Scale)));
        link.Receive(beforeTurn);
        Require(link.Player.Position.X == 3 && !link.Player.Scale && link.Accepted == PlayerUpdateType.Position,
            "A turn suppressed an independent position or was reversed by the earlier movement.");

        var unstamped = new PlayerUpdate { Position = new(5, 0), Scale = true };
        unstamped.AddUpdate(Both);
        Require(link.Player.Apply(unstamped) == Both && link.Player.Apply(link.Last!) == PlayerUpdateType.None,
            "An unstamped update was rejected or cleared the last observed order.");
        var reconnected = new Downlink(false, 0);
        var first = reconnected.Send(server => server.QueuePlayerUpdate(12,
            new PlayerUpdate { Position = new(6, 0) }, Both));
        reconnected.Receive(first);
        Require(reconnected.Player.Position.X == 6 && reconnected.Accepted == Both, "Reconnection rejected frame zero.");
        reconnected.Receive(first);
        Require(reconnected.Accepted == PlayerUpdateType.None, "A repeated frame zero was taken as unstamped.");
    }

    private static void CheckReentryRoster(bool legacy) {
        var link = new Downlink(legacy, 90);
        var previous = link.Send(server => server.AddPlayerAlreadyInSceneData([
            new ClientPlayerEnterScene { Id = 12, SceneName = "arena", Position = new(1, 0) }
        ], false, "arena"));
        var away = link.Send(server => server.AddPlayerRoomData(12, "", PlayerUpdateType.None));
        var current = link.Send(server => server.AddPlayerAlreadyInSceneData([], true, "arena"));
        link.Receive(previous);
        Require(link.Present, "The original roster did not place the peer.");
        link.Receive(away);
        link.Receive(current);
        Require(!link.Present, "The new roster kept a peer that left during our absence.");
        link.Receive(link.Send(server => {
            server.AddPlayerAlreadyInSceneData([], true, "arena");
            server.AddPlayerEnterSceneData(12, "arena", new(2, 0), true, 1);
        }));
        Require(link.Present && link.Player.Position.X == 2, "A same-frame arrival was removed by the roster.");
        link.Receive(link.Send(server => {
            server.AddPlayerLeaveSceneData(12, "arena");
            server.AddPlayerAlreadyInSceneData([], true, "arena");
        }));
        Require(!link.Present && link.Departures == 2,
            $"The roster and an explicit leave counted a departure twice ({link.Departures}).");
        link.Receive(link.Send(server => {
            server.AddPlayerEnterSceneData(12, "arena", new(3, 0), true, 1);
            server.AddPlayerAlreadyInSceneData([
                new ClientPlayerEnterScene { Id = 12, SceneName = "arena", Position = new(3, 0), Scale = true }
            ], true, "arena");
        }));
        Require(link.Arrivals == 3, "A same-frame entry and roster spawned the same peer twice.");
        link.Receive(link.Send(server => {
            server.AddPlayerAlreadyInSceneData([
                new ClientPlayerEnterScene { Id = 12, SceneName = "arena", Position = new(3, 0) }
            ], true, "arena");
            server.AddPlayerLeaveSceneData(12, "arena");
            server.AddPlayerEnterSceneData(12, "arena", new(4, 0), false, 1);
            server.AddPlayerRoomData(12, "arena", PlayerUpdateType.None);
        }));
        Require(link.Present && link.Player.Position.X == 4 && link.Arrivals == 4 && link.Departures == 3,
            $"A stale roster produced {link.Arrivals} arrivals and {link.Departures} departures during re-entry.");
        var full = new ClientPlayerAlreadyInScene { OriginalOrder = 100 };
        for (var i = 0; i < byte.MaxValue; i++) full.PlayerEnterSceneList.Add(new ClientPlayerEnterScene { Id = 13 });
        Require(!link.Player.MissingFrom(12, full), "A truncated roster cannot prove that a peer left.");
    }

    private static void CheckEntryMovement(bool roster) {
        var link = new Downlink(true, 50);
        void Enter(ServerUpdateManager server) {
            if (roster) {
                server.AddPlayerAlreadyInSceneData([
                    new ClientPlayerEnterScene { Id = 12, SceneName = "B", Position = new(8, 0), Scale = true }
                ], false, "B");
            } else {
                server.AddPlayerEnterSceneData(12, "B", new(8, 0), true, 1);
            }
        }

        var old = link.Send(server => server.QueuePlayerUpdate(12, new PlayerUpdate { Position = new(1, 0) }, Both));
        link.Receive(link.Send(Enter));
        link.Receive(old);
        Require(link.Player.Position.X == 8 && link.Player.Scale && link.Accepted == PlayerUpdateType.None,
            $"Movement from the previous room crossed the entry baseline (roster={roster}).");

        var original = link.Send(Enter);
        var missing = Read<ClientUpdatePacket, ClientUpdatePacketId>(original).Single();
        var ahead = link.Send(server => server.QueuePlayerUpdate(12,
            new PlayerUpdate { Position = new(9, 0) }, PlayerUpdateType.Position));
        link.Receive(link.Send(server => server.ResendReliableData(missing)));
        link.Receive(ahead);
        Require(link.Player.Position.X == 9 && link.Player.Scale,
            "A resent entry took its carrier's order and suppressed a later position.");
        link.Receive(original);
        Require(link.Player.Position.X == 9 && link.Player.Scale,
            "The late numbered entry undid movement already accepted after its resend.");

        var delayed = link.Send(Enter);
        link.Receive(link.Send(server => server.QueuePlayerUpdate(12, new PlayerUpdate(), PlayerUpdateType.Scale)));
        link.Receive(delayed);
        Require(link.Player.Position.X == 8 && !link.Player.Scale,
            "An entry overwrote a newer turn or failed to seed position.");
        link.Receive(link.Send(server => {
            Enter(server);
            server.QueuePlayerUpdate(12, new PlayerUpdate { Position = new(10, 0) }, Both);
        }));
        Require(link.Player.Position.X == 10 && !link.Player.Scale && link.Accepted == Both,
            "Movement queued after entry in the same packet was discarded.");
    }

    private sealed class Downlink {
        private readonly CapturingTransport _wire;
        private readonly ServerUpdateManager _server;
        private readonly ClientUpdateManager _client;
        private readonly PacketManager _packets = new(ServerPacketHandlerRegistryDispatcher.Instance);
        internal RemoteMovement Player { get; } = new();
        internal RemoteMovement Other { get; } = new();
        internal bool Present { get; private set; }
        internal int Departures { get; private set; }
        internal int Arrivals { get; private set; }
        internal PlayerUpdate? Last { get; private set; }
        internal PlayerUpdateType Accepted { get; private set; }
        internal List<string> Hits { get; } = [];

        internal Downlink(bool legacy, ushort sequence) {
            _wire = new CapturingTransport(legacy);
            _server = new ServerUpdateManager { Transport = _wire };
            _client = new ClientUpdateManager { Transport = new CapturingTransport(legacy) };
            if (sequence == ushort.MaxValue) {
                foreach (var step in new ushort[] { 32767, 65534 }) {
                    SetField(_server, "_localSequence", step);
                    Receive(Send(_ => { }));
                }
            }
            SetField(_server, "_localSequence", sequence);
            _packets.RegisterClientUpdatePacketHandler<PlayerUpdate>(ClientUpdatePacketId.PlayerUpdate, update => {
                Last = update;
                Accepted = (update.Id == 12 ? Player : Other).Apply(update);
            });
            _packets.RegisterClientUpdatePacketHandler<CoopHitUpdate>(ClientUpdatePacketId.CoopHitUpdate,
                hit => Hits.Add(hit.Path));
            _packets.RegisterClientUpdatePacketHandler<ClientPlayerEnterScene>(ClientUpdatePacketId.PlayerEnterScene, Enter);
            _packets.RegisterClientUpdatePacketHandler<ClientPlayerAlreadyInScene>(
                ClientUpdatePacketId.PlayerAlreadyInScene, roster => {
                    foreach (var entry in roster.PlayerEnterSceneList) {
                        if (!roster.Leaves(entry.Id)) Enter(entry);
                    }
                    if (Present && Player.MissingFrom(12, roster)) Leave();
                });
            _packets.RegisterClientUpdatePacketHandler<ClientPlayerLeaveScene>(ClientUpdatePacketId.PlayerLeaveScene,
                _ => Leave());

            void Leave() {
                Present = false;
                Departures++;
            }

            void Enter(ClientPlayerEnterScene entry) {
                if (!Player.Enter(entry, Present)) return;
                Present = true;
                Arrivals++;
            }
        }

        internal byte[] Send(Action<ServerUpdateManager> write) {
            write(_server);
            Flush(_server);
            return _wire.Frames[^1];
        }

        internal void Receive(byte[] wire) {
            var packet = Read<ClientUpdatePacket, ClientUpdatePacketId>(wire).Single();
            _client.OnReceivePacket<ClientUpdatePacket, ClientUpdatePacketId>(packet);
            foreach (var ready in _client.TakeInOrder<ClientUpdatePacket, ClientUpdatePacketId>(packet)) {
                _packets.HandleClientUpdatePacket(ready, _client.QuickEpoch);
            }
        }
    }

    private static void CheckMovement(bool legacy, ushort start) {
        var relay = new Relay(legacy, start);
        var old = relay.Send(sender => {
            sender.UpdatePlayerPosition(new(1, 0), new(1, 0));
            sender.UpdatePlayerScale(true);
            sender.UpdatePlayerMapPosition(new(3, 0));
            sender.UpdatePlayerClipChange(AnimationClip.Idle, 0, null, 1, 0, null);
            sender.SetCoopHitUpdate(new CoopHitUpdate { Path = "hit" });
        });
        var recent = relay.Send(sender => sender.UpdatePlayerPosition(new(2, 0), new(7, 0)));
        relay.Deliver(recent);
        relay.Deliver(old);
        var merged = relay.FlushMovement();
        Require(merged.Position.X == 2 && merged.Velocity.X == 7 && merged.Scale && merged.MapPosition.X == 3,
            "A late frame overwrote pending position or lost its independent facing/map fields.");
        Require(merged.AnimationInfos.Count == 1 && merged.HasUpdate(PlayerUpdateType.ClipState) &&
                relay.ForwardedHits == 1, "An old position suppressed a co-carried animation, clip state or hit.");
        Require(relay.Player.Position!.X == 2 && relay.Player.MapPosition!.X == 3 && relay.Player.Scale,
            "The server's join snapshot diverged from the forwarded state.");

        var late = relay.Send(sender => {
            sender.UpdatePlayerScale(true);
            sender.UpdatePlayerMapPosition(new(8, 0));
            sender.UpdatePlayerPosition(new(5, 0), Vector2.Zero);
        });
        var newer = relay.Send(sender => {
            sender.UpdatePlayerScale(false);
            sender.UpdatePlayerMapPosition(new(9, 0));
        });
        relay.Deliver(newer);
        relay.FlushMovement();
        relay.Deliver(late);
        var partial = relay.FlushMovement();
        Require(partial.HasUpdate(PlayerUpdateType.Position) && partial.Position.X == 5 &&
                !partial.HasUpdate(PlayerUpdateType.Scale | PlayerUpdateType.MapPosition) &&
                !relay.Player.Scale && relay.Player.MapPosition?.X == 9,
            "Already forwarded facing/map fields were reissued or blocked an independent position.");

        var stale = relay.Send(sender => sender.UpdatePlayerPosition(new(6, 0), Vector2.Zero));
        relay.Deliver(relay.Send(sender => sender.UpdatePlayerPosition(new(7, 0), Vector2.Zero)));
        relay.FlushMovement();
        relay.Deliver(stale);
        Require(relay.Accepted == PlayerUpdateType.None && relay.Player.Position?.X == 7,
            "An entirely stale position was offered to the next outgoing frame.");
    }

    private static void CheckPlayerSettings(bool legacy) {
        var uplink = new CapturingTransport(legacy);
        var sender = new ClientUpdateManager { Transport = uplink };
        sender.AddPlayerSettingUpdate(1, "cloak", null);
        Flush(sender);
        var first = Read<ServerUpdatePacket, ServerUpdatePacketId>(uplink.Frames.Single()).Single().GetPacketData();
        Require(first[ServerUpdatePacketId.PlayerSetting] is ServerPlayerSettingUpdate {
            Version: 1, Skin: "cloak", CrestType: null
        }, "A cloak sent before loading a save must not set a crest.");

        var downlink = new CapturingTransport(legacy);
        var server = new ServerUpdateManager { Transport = downlink };
        foreach (var name in new[] { "Seafarer", "Seafarer_v2" }) {
            var crest = CrestTypeExt.FromInternal(name);
            sender.AddPlayerSettingUpdate(2, "cloak", crest);
            Flush(sender);
            var data = Read<ServerUpdatePacket, ServerUpdatePacketId>(uplink.Frames[^1]).Single().GetPacketData();
            Require(data[ServerUpdatePacketId.PlayerSetting] is ServerPlayerSettingUpdate {
                Version: 2, Skin: "cloak", CrestType: { } worn
            } && worn.IsSeafarer() && worn.ToInternal() == name, "Wrong Seafarer settings.");

            server.AddOtherPlayerSettingUpdateData(42, 8, "", CrestType.Hunter);
            server.AddOtherPlayerSettingUpdateData(13, 9, "second", CrestType.Hunter);
            server.AddOtherPlayerSettingUpdateData(42, 10, "cloak", crest);
            Flush(server);
            var updates = Read<ClientUpdatePacket, ClientUpdatePacketId>(downlink.Frames[^1]).Single().GetPacketData();
            var peers = (PacketDataCollection<ClientPlayerSettingUpdate>) updates[ClientUpdatePacketId.PlayerSetting];
            var received = peers.DataInstances.Cast<ClientPlayerSettingUpdate>().ToDictionary(update => update.Id);
            Require(received.Count == 2 && received[42] is { Version: 10, Skin: "cloak" } &&
                received[42].CrestType == crest && received[13] is { Version: 9, Skin: "second", CrestType: CrestType.Hunter },
                "Relayed settings must keep the latest cloak and crest for each player.");
        }
    }

    private static void CheckBayActions() {
        var relay = new Relay(true, 40);
        var line = new byte[43];
        line[0] = 6;
        relay.Deliver(relay.Send(sender => {
            sender.UpdatePlayerClipChange(AnimationClip.DownstabTear, 0, [16], 1, 0, null);
            sender.UpdatePlayerAnimation(AnimationClip.Linecaster, 0, line);
        }));
        var update = relay.FlushMovement();
        Require(update.AnimationInfos.Any(info => info.ClipId == (ushort) AnimationClip.Linecaster &&
                info.EffectInfo != null && info.EffectInfo.SequenceEqual(line)) &&
                update.StateClipId == (ushort) AnimationClip.DownstabTear,
            "The linecaster frame replaced the character pose or lost the lure.");
    }

    private static void CheckDashSlashes() {
        foreach (var crest in new[] { CrestType.Seafarer, CrestType.SeafarerV2 }) {
            Require(SlashBase.DashSlashName(crest, false) == "Dash Stab",
                $"{crest} has no configured DashStab. Dash Attack Slash needs the Dash Stab child.");
        }

        Require(SlashBase.DashSlashName(CrestType.Beast, true) == "DashSlash Rage" &&
                SlashBase.DashSlashName(CrestType.Beast, false) == "DashSlash" &&
                SlashBase.DashSlashName(CrestType.Shaman, false) == "DashSlash" &&
                SlashBase.DashSlashName(CrestType.Reaper, false) == "DashUpper Slash" &&
                SlashBase.DashSlashName(CrestType.Wanderer, false) == null,
            "Dash slash lookup changed for another crest.");
    }

    private static void CheckSceneAndEpoch() {
        var relay = new Relay(true, 90);
        var oldRoom = relay.Send(sender => {
            sender.UpdatePlayerPosition(new(1, 0), Vector2.Zero);
            sender.UpdatePlayerScale(false);
            sender.UpdatePlayerMapPosition(new(3, 0));
        });
        var entry = relay.Send(sender => sender.SetEnterSceneData("B", new(6, 0), true, 1, 1));
        var moved = relay.Send(sender => sender.UpdatePlayerPosition(new(7, 0), Vector2.Zero));
        relay.Deliver(moved);
        relay.FlushMovement();

        var lostEntry = Read<ServerUpdatePacket, ServerUpdatePacketId>(entry).Single();
        relay.Deliver(relay.Send(sender => {
            sender.ResendReliableData(lostEntry);
            sender.UpdatePlayerMapPosition(new(8, 0));
        }));
        relay.Deliver(oldRoom);
        Require(relay.Player.CurrentScene == "B" && relay.Player.RoomsEntered == 1 &&
                relay.Player.Position!.X == 7 && relay.Player.Scale && relay.Player.MapPosition!.X == 8 &&
                relay.Accepted == PlayerUpdateType.None,
            "The entry resend replaced newer movement or admitted data from the previous room.");

        relay.Deliver(entry);
        Require(relay.Player.Position?.X == 7 && relay.Player.MapPosition?.X == 8,
            "The late numbered original of a resent entry replaced newer movement.");

        relay.Deliver(relay.Send(sender => {
            sender.SetEnterSceneData("C", new(9, 0), false, 2, 2);
            sender.UpdatePlayerPosition(new(0, 0), Vector2.Zero);
            sender.UpdatePlayerMapPosition(new(10, 0));
        }));
        Require(relay.Player.Position?.X == 9 && !relay.Player.Scale && relay.Player.MapPosition?.X == 10 &&
                relay.Accepted == PlayerUpdateType.MapPosition,
            "The entry baseline or map sample was lost when movement shared the entry packet.");

        relay.Deliver(relay.Send(sender => {
            sender.UpdatePlayerScale(true);
            sender.UpdatePlayerPosition(new(15, 0), Vector2.Zero);
            sender.UpdatePlayerAnimation(AnimationClip.Idle);
        }));
        relay.Deliver(relay.Send(sender => sender.SetEnterSceneData("D", new(16, 0), false, 3, 3)));
        var atEntry = relay.FlushMovement();
        Require(atEntry.HasUpdate(PlayerUpdateType.Animation) &&
                !atEntry.HasUpdate(PlayerUpdateType.Position | PlayerUpdateType.Scale | PlayerUpdateType.MapPosition),
            "A queued old-room sample was sent alongside the scene entry, or its animation was lost.");

        var beforeLoad = relay.Send(sender => sender.UpdatePlayerPosition(new(11, 0), Vector2.Zero));
        relay.ChangeEpoch(42);
        Require(relay.Player.Position == null && relay.Player.MapPosition == null, "Quick-load kept cached positions.");
        relay.Deliver(beforeLoad);
        Require(relay.Player.Position == null, "The previous epoch repopulated the cleared snapshot.");
        relay.Deliver(relay.Send(sender => sender.UpdatePlayerPosition(new(12, 0), Vector2.Zero)));
        Require(relay.Player.Position?.X == 12, "Fresh movement after quick-load was discarded.");
    }

    private static void CheckConnectionAndIcon() {
        var relay = new Relay(true, 200);
        var hide = relay.Send(sender => sender.UpdatePlayerMapIcon(false));
        relay.Deliver(relay.Send(sender => {
            sender.UpdatePlayerMapIcon(true);
            sender.UpdatePlayerPosition(new(20, 0), Vector2.Zero);
        }));
        var lostHide = Read<ServerUpdatePacket, ServerUpdatePacketId>(hide).Single();
        relay.Deliver(relay.Send(sender => sender.ResendReliableData(lostHide)));
        Require(relay.Player.HasMapIcon, "An older visibility resend hid the current icon.");

        var reconnected = new Relay(true, 0);
        reconnected.Deliver(reconnected.Send(sender => sender.UpdatePlayerPosition(new(1, 0), Vector2.Zero)));
        Require(reconnected.Player.Id == relay.Player.Id && reconnected.Player.Position?.X == 1 &&
                !reconnected.Player.HasMapIcon && relay.Player.Position?.X == 20,
            "A new connection reusing the same player ID inherited the previous connection's state.");
    }

    private sealed class Relay {
        private readonly CapturingTransport _uplink;
        private readonly CapturingTransport _downlink;
        private readonly ClientUpdateManager _sender;
        private readonly ServerUpdateManager _server;
        private readonly PacketManager _packets = new();
        internal ServerPlayerData Player { get; } = new(12, "", "", "");
        internal PlayerUpdateType Accepted { get; private set; }
        internal int ForwardedHits { get; private set; }

        internal Relay(bool legacy, ushort sequence) {
            _uplink = new CapturingTransport(legacy);
            _downlink = new CapturingTransport(legacy);
            _sender = new ClientUpdateManager { Transport = _uplink };
            _server = new ServerUpdateManager { Transport = _downlink };
            SetField(_sender, "_localSequence", sequence);
            _packets.RegisterServerUpdatePacketHandler<PlayerUpdate>(ServerUpdatePacketId.PlayerUpdate, (id, update) => {
                Accepted = Player.ApplyUpdate(update);
                if (Accepted != PlayerUpdateType.None) _server.QueuePlayerUpdate(id, update, Accepted);
            });
            _packets.RegisterServerUpdatePacketHandler<ServerPlayerEnterScene>(ServerUpdatePacketId.PlayerEnterScene,
                (id, entry) => {
                    if (Player.EnterScene(entry, out var superseded)) {
                        _server.AddPlayerRoomData(id, entry.NewSceneName, superseded);
                    }
                });
            _packets.RegisterServerUpdatePacketHandler<PlayerMapUpdate>(ServerUpdatePacketId.PlayerMapUpdate,
                (_, icon) => Player.ApplyMapIcon(icon));
            _packets.RegisterServerUpdatePacketHandler<CoopHitUpdate>(ServerUpdatePacketId.CoopHitUpdate, (id, hit) => {
                hit.PlayerId = id;
                _server.AddCoopHitUpdateData(hit);
            });
        }

        internal byte[] Send(Action<ClientUpdateManager> write) {
            write(_sender);
            Flush(_sender);
            return _uplink.Frames[^1];
        }

        internal void Deliver(byte[] wire) {
            var packet = Read<ServerUpdatePacket, ServerUpdatePacketId>(wire).Single();
            _server.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(packet);
            foreach (var ready in _server.TakeInOrder<ServerUpdatePacket, ServerUpdatePacketId>(packet)) {
                _packets.HandleServerUpdatePacket(Player.Id, ready, _server.QuickEpoch);
            }
        }

        internal PlayerUpdate FlushMovement() {
            Flush(_server);
            var data = Read<ClientUpdatePacket, ClientUpdatePacketId>(_downlink.Frames[^1]).Single().GetPacketData();
            if (data.TryGetValue(ClientUpdatePacketId.CoopHitUpdate, out var hits)) {
                ForwardedHits += ((PacketDataCollection<CoopHitUpdate>) hits).DataInstances.Count;
            }
            return (PlayerUpdate) ((PacketDataCollection<PlayerUpdate>) data[ClientUpdatePacketId.PlayerUpdate])
                .DataInstances.Single();
        }

        internal void ChangeEpoch(ulong epoch) {
            _sender.BeginQuickEpoch(epoch);
            _server.BeginQuickEpoch(epoch);
            Player.ResetSpatialState();
        }
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
