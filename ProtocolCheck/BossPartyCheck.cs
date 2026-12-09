extern alias production;

using System.Collections.Concurrent;
using System.Reflection;
using production::SSMP.Game.Client;
using production::SSMP.Game.Server;
using production::SSMP.Game.Server.Auth;
using production::SSMP.Networking;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Connection;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Networking.Packet.Update;
using production::SSMP.Networking.Server;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static partial class CoopEventOrderCheck {
    private static void InitializeBossParty(ServerManager server) {
        SetField(server, "_bossParty", new BossParty());
        var field = FindField(server, "_waitingForBoss");
        field.SetValue(server, Activator.CreateInstance(field.FieldType));
    }

    internal static void RunBossParty() {
        CheckTriggerAndIntro();
        foreach (var legacy in new[] { false, true }) {
            CheckBossLobby(legacy);
            CheckBossLobby(legacy, mixedProgress: true);
            CheckBossLobby(legacy, mixedProgress: true, priorArenaWin: true);
        }
        Console.WriteLine("Boss party passed: three players, trigger roster, deferred login, combat isolation, targeted intro, scene handoff and checkpoint regroup.");
    }

    private static void CheckTriggerAndIntro() {
        static bool Inside(float? position) => position is >= 10 and <= 20;
        float?[] teammates = [14, null, 19];
        Require(!BossTrigger.AllReady(false, true, teammates, Inside), "A loading teammate has no trigger position.");
        teammates[1] = 9;
        Require(!BossTrigger.AllReady(false, true, teammates, Inside), "Entering the scene stops short of entering the trigger.");
        teammates[1] = 10;
        Require(BossTrigger.AllReady(false, true, teammates, Inside) && !BossTrigger.AllReady(true, true, teammates, Inside)
            && !BossTrigger.AllReady(false, false, teammates, Inside), "The trigger must wait for the entire present party.");

        var replay = new BossIntroReplay();
        var snapshot = new BossRoomUpdate { PlayerId = 2, Path = "door", FsmName = "control", Visit = 7, EventName = "camera" };
        var applied = new List<string>();
        var loaded = false;
        bool Apply(BossRoomUpdate update) {
            if (!loaded) {
                return false;
            }
            applied.Add(update.EventName);
            return true;
        }
        replay.Receive(snapshot, 7, Apply);
        snapshot.EventName = "camera\ngate";
        replay.Receive(snapshot, 7, Apply);
        replay.Retry(7, 0, Apply);
        loaded = true;
        replay.Retry(7, 1, Apply);
        replay.Retry(7, 2, Apply);
        Require(applied.SequenceEqual(["camera\ngate"]), "The original participant needs one cumulative opening after their FSM loads.");
        loaded = false;
        replay.Receive(snapshot, 7, Apply);
        loaded = true;
        replay.Retry(8, 3, Apply);
        replay.Receive(snapshot, 8, Apply);
        Require(!replay.HasPending && applied.Count == 1, "An earlier visit replayed its camera into a new fight.");
    }

    private static void CheckBossLobby(bool legacy, bool mixedProgress = false, bool priorArenaWin = false) {
        const string scene = "arena";
        var path = priorArenaWin ? "BattleScene:Boss Arena" : "Boss Scene";
        var packets = new PacketManager();
        var network = new NetServer(packets);
        var players = new ConcurrentDictionary<ushort, ServerPlayerData>();
        var whitelist = new WhiteList();
        var server = CreateTestServer(network, packets, players, whitelist);
        server.Initialize();
        var links = (ConcurrentDictionary<ushort, NetServerClient>) FindField(network, "_clientsById").GetValue(network)!;
        using var a = Add("host", scene);
        using var b = Add("guest", scene);
        using var c = Add("slow", "hall");
        using var late = Add("late", null);
        players[a.Link.Id].IsSceneHost = true;

        a.Client.SetBattleSceneUpdate(new BattleSceneUpdate { SceneName = scene, Path = "ordinary", Status = BattleSceneStatus.Running });
        Send(a);
        Require(!((BossParty) FindField(server, "_bossParty").GetValue(server)!).Waiting, "An ordinary encounter closed the lobby.");
        var request = new BossRoomUpdate {
            Kind = BossRoomUpdateKind.RequestParty, SceneName = scene, Visit = 1, Path = path, Peers = [b.Link.Id, c.Link.Id]
        };
        Boss(a, request);
        Require(a.Boss.Count == 0, "A teammate in another room cannot start the boss.");
        c.Client.SetEnterSceneData("between", new(1, 2), false, 0, 2);
        c.Client.SetEnterSceneData(scene, new(2, 3), false, 0, 3);
        Send(c);
        request.Peers = [b.Link.Id];
        Boss(a, request);
        Require(a.Boss.Count == 0, "A start decided before the last join must wait for the full roster.");
        request.Peers = [b.Link.Id, c.Link.Id];
        Boss(a, request);
        b.ReceiveState();
        c.ReceiveState();
        var number = a.Boss.Single().Fight;
        Require(number != 0 && b.Boss.Single().Fight == number && c.Boss.Single().Visit == 3,
            "Every original participant needs their own visit-stamped start, including the slow player.");
        Boss(a, request);
        Require(a.Boss.Last().Fight == number, "A duplicate start changed the fight.");

        var info = Login(late);
        Require(info.WaitingForBoss && info.ConnectionResult == ServerConnectionResult.Accepted &&
            !players.ContainsKey(late.Link.Id) && network.GetUpdateManagerForClient(late.Link.Id) == null,
            "A late connection must be accepted without a gameplay seat.");
        var outgoing = new ClientConnectionPacket();
        outgoing.SetServerInfo(info);
        var bytes = new Packet();
        outgoing.CreatePacket(bytes);
        var decoded = new ClientConnectionPacket();
        Require(decoded.ReadPacket(new Packet(bytes.ToArray())) &&
            ((ServerInfo) decoded.GetPacketData()[ClientConnectionPacketId.ServerInfo]).WaitingForBoss,
            "The accepted lobby handshake lost the wait flag.");

        late.Client.SetEnterSceneData(scene, new(2, 3), false, 0, 1);
        late.Client.SetBattleSceneUpdate(new BattleSceneUpdate { SceneName = scene, Path = path, Status = BattleSceneStatus.Won });
        late.Client.SetCoopHitUpdate(new CoopHitUpdate { TargetId = a.Link.Id });
        late.Client.SetCoopSaveUpdate(new CoopSaveUpdate { TargetId = a.Link.Id, Kind = CoopSaveUpdateKind.BossFight });
        late.Client.SetBossRoomUpdate(new BossRoomUpdate { Kind = BossRoomUpdateKind.LobbyReady });
        Send(late);
        a.ReceiveState();
        Require(a.CombatMessages == 0 && a.Victories == 0 && !players.ContainsKey(late.Link.Id), "Scene, hit or save traffic escaped the waiting lobby.");
        if (mixedProgress) {
            var defeat = priorArenaWin ? BossPartyCompletion.ArenaWin : "defeatedBoss";
            Boss(a, new BossRoomUpdate {
                Kind = BossRoomUpdateKind.PartyFinished, SceneName = scene, Visit = 1, Fight = number,
                Path = path, VariableName = defeat
            });
            c.ReceiveState();
            var witness = c.Boss.Last();
            var expected = priorArenaWin ? BossWinConfirmation.CheckArena : BossWinConfirmation.Finish;
            BossWinConfirmation Result(uint visit, ulong fight, HashSet<string> recorded) =>
                BossPartyCompletion.Confirm(visit, fight, recorded, witness.Visit, witness.Fight, witness.VariableName, priorArenaWin);
            Require(witness.Kind == BossRoomUpdateKind.PartyFinished && witness.Path == path &&
                Result(3, number, priorArenaWin ? [] : [defeat]) == expected,
                "A teammate who already defeated this boss must be able to acknowledge this fight.");
            Require(Result(4, number, [defeat]) == BossWinConfirmation.Ignore &&
                Result(3, number + 1, [defeat]) == BossWinConfirmation.Ignore &&
                (priorArenaWin || Result(3, number, []) == BossWinConfirmation.Ignore),
                "Another visit, another fight or an unfinished teammate cannot reuse the victory.");
            if (priorArenaWin) {
                Require(ArenaCatchUpOrder.IsCompletedOnArrival(BattleSceneStatus.Won, false, false) &&
                    BossPartyCompletion.SkippedArena(true, false) && !BossPartyCompletion.SkippedArena(false, false) &&
                    !BossPartyCompletion.SkippedArena(true, true), "Only a locally completed arena skipped at start may acknowledge early.");
            }
            witness.VariableName = "";
            Boss(c, witness);
            Require(!players.ContainsKey(late.Link.Id), "A teammate is still finishing the fight.");
            Boss(b, new BossRoomUpdate {
                Kind = BossRoomUpdateKind.PartyFinished, SceneName = scene, Visit = 1, Fight = number, Path = path
            });
            Require(players.ContainsKey(late.Link.Id), "The next player should be admitted without anyone leaving.");
            return;
        }
        a.Client.SetBattleSceneUpdate(new BattleSceneUpdate { SceneName = scene, Path = path, Status = BattleSceneStatus.Won });
        a.Client.SetCoopHitUpdate(new CoopHitUpdate { TargetId = late.Link.Id });
        a.Client.SetCoopSaveUpdate(new CoopSaveUpdate { TargetId = late.Link.Id, Kind = CoopSaveUpdateKind.BossFight });
        Send(a);
        var intro = new BossRoomUpdate {
            Kind = BossRoomUpdateKind.BossEvents, SceneName = scene, Path = "controller", FsmName = "Control",
            EventName = "CAMERA\nGATES", Visit = 1, Fight = number, TargetId = late.Link.Id
        };
        Boss(a, intro);
        late.ReceiveState();
        Require(late.CombatMessages == 0 && late.Victories == 0 && late.Boss.Count == 0, "A waiting game received combat, records or the intro.");
        intro.TargetId = c.Link.Id;
        Boss(a, intro);
        c.ReceiveState();
        var replay = c.Boss.Last();
        Require(replay.Kind == BossRoomUpdateKind.BossEvents && replay.Visit == 3 && replay.EventName == intro.EventName,
            "An original slow arrival must receive the camera and gate replay for their visit.");
        a.Client.SetLeftScene(scene);
        Send(a);
        Require(players.Values.Any(p => p.CurrentScene == scene && p.IsSceneHost) && !players.ContainsKey(late.Link.Id),
            "Scene host transfer must retain the fight roster.");

        Invoke("OnClientTimeout", b.Link.Id);
        using var reconnect = Add("rejoin", null);
        var rejoin = Login(reconnect, "guest");
        Require(rejoin.WaitingForBoss, "The same identity returning through last-room login bypassed the live fight.");
        Boss(reconnect, new BossRoomUpdate { Kind = BossRoomUpdateKind.LobbyReady });
        Boss(c, new BossRoomUpdate { Kind = BossRoomUpdateKind.PartyFinished, SceneName = scene, Visit = 1, Fight = number });
        Require(!players.ContainsKey(late.Link.Id), "A previous visit ended the fight.");
        c.Client.SetEnterSceneData(scene, new(0, 0), false, 0, 4);
        Send(c);
        Require(players.ContainsKey(late.Link.Id) && players.ContainsKey(reconnect.Link.Id) && !rejoin.WaitingForBoss &&
            rejoin.PlayerInfos.Any(p => p.Id == c.Link.Id), "Checkpoint exit must release the waiting connections with a fresh roster.");

        var party = new BossParty();
        BossParty.Seat first = new(1, 3, scene), second = new(2, 4, scene);
        BossParty.Seat[] seats = [first, second];
        var win = party.Request(first, path, [second.Id], seats);
        party.Finish(second, win, seats);
        party.Finish(second, win, seats);
        Require(party.Waiting, "Victory on a fast client must not admit newcomers while a peer is still in the fight.");
        party.Finish(first, win, seats);
        Require(!party.Waiting && party.Request(first, path, [second.Id], seats) == win && !party.Waiting &&
            party.CanReplay(win, second) && !party.CanReplay(win, new(3, 1, scene)), "Duplicate victory or start reopened the fight or leaked its intro.");
        party.Clear();
        Require(!party.Waiting && !party.CanReplay(win, second), "A new lobby retained the old fight.");

        PausePeer Add(string name, string? room) {
            var peer = new PausePeer(legacy, packets, name);
            links[peer.Link.Id] = peer.Link;
            peer.Link.IsRegistered = true;
            if (room != null) {
                players[peer.Link.Id] = new ServerPlayerData(peer.Link.Id, name, name, name, whitelist) { CurrentScene = room, RoomsEntered = 1 };
            }
            return peer;
        }

        ServerInfo Login(PausePeer peer, string name = "newcomer") {
            var result = new ServerInfo();
            Invoke("OnConnectionRequest", peer.Link, new ClientInfo { Username = name, AuthKey = name, AddonData = [ModVersion.AsAddon()] }, result);
            return result;
        }

        void Boss(PausePeer peer, BossRoomUpdate update) {
            peer.Client.SetBossRoomUpdate(update);
            Send(peer);
            peer.ReceiveState();
        }

        void Send(PausePeer peer) {
            Flush(peer.Client);
            foreach (var frame in OvertakeAndDuplicate(peer.Uplink.Frames)) {
                byte[]? leftover = null;
                var raw = PacketManager.HandleReceivedData(frame, frame.Length, ref leftover);
                typeof(NetServer).GetMethod("HandleClientPackets", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(network, [peer.Link, raw]);
            }
            peer.Uplink.Frames.Clear();
        }

        void Invoke(string method, params object[] args) => typeof(ServerManager)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(server, args);
    }
}
