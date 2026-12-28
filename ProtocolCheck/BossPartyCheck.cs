extern alias production;

using System.Collections.Concurrent;
using System.Reflection;
using HutongGames.PlayMaker;
using production::SSMP.Game.Client;
using production::SSMP.Game.Server;
using production::SSMP.Networking;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Connection;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Networking.Packet.Update;
using production::SSMP.Networking.Server;
using production::SSMP.Util;
using MachineKeys = SSMP.Game.Client.Save.MachineKeys;
using TestQuickAction = SSMP.Networking.Packet.Data.QuickAction;
using TestSave = SSMP.Game.Client.Save.CoopSave;
using TestSaveUpdate = SSMP.Networking.Packet.Data.CoopSaveUpdate;
using RematchMode = SSMP.Game.Client.Save.RematchMode;
using RematchPhase = SSMP.Game.Client.Save.RematchPhase;

namespace ProtocolCheck;

internal static partial class CoopEventOrderCheck {
    private static void InitializeBossParty(ServerManager server) {
        SetField(server, "_bossParty", new BossParty());
        var field = FindField(server, "_waitingForBoss");
        field.SetValue(server, Activator.CreateInstance(field.FieldType));
    }

    internal static void RunBossParty() {
        CheckHeartEnd();
        CheckRepeatedSpar();
        CheckFestivalReady();
        CheckTriggerAndIntro();
        foreach (var legacy in new[] { false, true }) {
            CheckRematchLobby(legacy);
            CheckRematchTransport(legacy);
            CheckBossLoad(legacy, LoadExit.NoFightComplete);
            CheckBossLoad(legacy, LoadExit.NoFightPrepareFailed);
            CheckBossLoad(legacy);
            CheckBossLoad(legacy, leaveTogether: true);
            CheckBossLoad(legacy, steel: true);
            CheckBossLoad(legacy, LoadExit.PrepareFailed);
            CheckBossLoad(legacy, LoadExit.HostTimeout);
            CheckBossLoad(legacy, LoadExit.Disconnect);
            CheckBossLoad(legacy, LoadExit.LoadTimeout, leaveTogether: true, steel: true);
            CheckBossLobby(legacy);
            CheckBossLobby(legacy, mixedProgress: true);
            CheckBossLobby(legacy, mixedProgress: true, priorArenaWin: true);
        }
        Console.WriteLine("Boss party passed: memory outro, repeated sparring, trigger roster, deferred login, combat isolation, targeted intro, scene handoff, checkpoint regroup, quick load, rematch admission and three-player rematch packets.");
    }

    private static void CheckHeartEnd() {
        var actor = new UnityEngine.GameObject();
        var control = actor.AddMachine("Control");
        var death = new FsmState("Heart Death Start");
        control.Fsm.ActiveState = death;
        Fsm Child() => new() { Name = "Dialogue", Host = control.Fsm, FsmComponent = control, GameObject = actor };
        var outro = Child();
        var sibling = Child();
        var gate = new BossDialogueGate<Fsm, FsmState>(fsm => fsm.Host?.ActiveState);
        void Begin(Fsm child, string template) =>
            gate.NoteRun(child, death, BossDialogueGate<Fsm, FsmState>.IsHeartEndTemplate(template));

        Begin(outro, "heart_death_outro");
        Begin(sibling, "other_dialogue");
        Require(MachineKeys.Find(actor, MachineKeys.Of(outro)) == null,
            "A nested memory outro cannot receive its own Ready through a PlayMaker component.");
        Require(!gate.CanHoldFight(outro, false) && gate.TakeHeartText(outro) && !gate.TakeHeartText(outro),
            "The local outro must share its words exactly once.");
        Require(!gate.CanHoldFight(outro, false),
            "Coral King End Dialogue -> Return must not wait for Ready after the words were sent.");
        Require(gate.CanHoldFight(control.Fsm, false) && gate.CanHoldFight(sibling, false) &&
                !gate.TakeHeartText(sibling) && !gate.CanHoldFight(sibling, true),
            "The host and an unrelated RunFSM in the same state must keep their normal fight gates.");

        control.Fsm.ActiveState = new FsmState(death.Name);
        Require(gate.CanHoldFight(outro, false), "A different host state cannot inherit a memory outro by name.");
        control.Fsm.ActiveState = death;
        Begin(outro, "heart_death_outro");
        Require(gate.TakeHeartText(outro), "A new run of the same outro must share its words again.");
        Begin(outro, "other_dialogue");
        Require(gate.CanHoldFight(outro, false), "A reused child must follow the new template.");
        Begin(outro, "heart_death_outro");
        gate.Clear();
        Require(gate.CanHoldFight(outro, false) && !gate.TakeHeartText(outro),
            "Changing rooms must clear both the outro identity and its pending words.");
    }

    private static void CheckRepeatedSpar() {
        var a = new FightReadiness(true, 4);
        var b = new FightReadiness(true, 7);

        BossRoomUpdate Ready(FightReadiness sender, ushort id) {
            sender.Local = true;
            var packet = new Packet();
            new BossRoomUpdate {
                Kind = BossRoomUpdateKind.Ready, SceneName = "Greymoor_08_mapper", Path = "Mapper Spar NPC",
                FsmName = "Dialogue", PlayerId = id, FromState = sender.Token
            }.WriteData(packet);
            var message = new BossRoomUpdate();
            message.ReadData(new Packet(packet.ToArray()));
            return message;
        }

        var firstA = Ready(a, 1);
        var firstB = Ready(b, 2);
        b.Receive(firstA);
        a.Receive(firstB);
        Require(a.Remote.Contains(2) && b.Remote.Contains(1), "The first spar needs both players.");
        a.Start();
        b.Start();
        Require(!a.Local && !b.Local && a.Remote.Count == 0 && b.Remote.Count == 0 && !b.Receive(firstA),
            "A started spar must no longer advertise or accept its previous Ready.");
        Require(a.BeginTalk() && !a.Receive(firstB) && a.Remote.Count == 0,
            "A delayed Ready from the first spar cannot start the rematch.");
        var secondA = Ready(a, 1);
        b.Receive(secondA);
        b.Start();
        Require(b.Remote.Contains(1), "Repeating the previous start cannot consume the next spar's Ready.");
        Require(b.Started && !b.Local && b.BeginTalk() && !b.BeginTalk() && !b.Local,
            "Opening, declining and reopening the question must not count as accepting another spar.");
        Require(!b.Receive(firstA) && !b.Receive(secondA) && !b.Receive(new BossRoomUpdate { PlayerId = 1 }),
            "Old, repeated or unnumbered messages must not replace a numbered invitation.");
        var secondB = Ready(b, 2);
        a.Receive(secondB);
        Require(a.Remote.Contains(2) && b.Remote.Contains(1),
            "The second Mapper spar lost A's Ready when B began talking after A had already accepted.");
        a.Start();
        b.Start();

        b.BeginTalk();
        var thirdB = Ready(b, 2);
        var c = new FightReadiness(true, 1);
        a.Receive(thirdB);
        c.Receive(Ready(b, 2));
        Require(a.BeginTalk() && !a.Receive(secondB) && !c.Receive(thirdB) &&
                a.Remote.SetEquals([2]) && c.Remote.SetEquals([2]) && !b.Remote.Contains(1),
            "A different first reader and a newcomer need the same pending Ready even on different visit counts.");
        var thirdA = Ready(a, 1);
        c.Receive(thirdA);
        b.Receive(thirdA);
        Require(b.Remote.SetEquals([1]) && !c.Local, "The third player is still reading.");
        var firstC = Ready(c, 3);
        a.Receive(firstC);
        b.Receive(firstC);
        Require(a.Remote.SetEquals([2, 3]) && b.Remote.SetEquals([1, 3]) && c.Remote.SetEquals([1, 2]),
            "A first-time participant must not be required to match the others' round numbers.");

        b.Remote.Remove(1);
        a = new FightReadiness(true, 6);
        Require(!b.Receive(thirdA) && !b.Remote.Contains(1) && !a.Local && !a.Started && a.Remote.Count == 0,
            "Leaving the room must retire the pending acceptance and reset the returning player's fight.");
        Require(a.Receive(Ready(b, 2)) && b.Receive(Ready(a, 1)) && !b.Receive(thirdA),
            "A re-entry must accept a pending resend and distinguish the returning player's new first spar.");

        var legacy = new BossRoomUpdate { Kind = BossRoomUpdateKind.Ready, PlayerId = 4 };
        Require(a.Receive(legacy) && a.RepeatForLegacy(legacy) && !a.Receive(legacy) && !a.RepeatForLegacy(thirdB),
            "A slower legacy peer that reset its list on opening dialogue needs a single resend.");
        var story = new FightReadiness(false, 6) { Local = true };
        story.Receive(legacy);
        Require(story.Receive(legacy) && story.Remote.Count == 1,
            "Story resends must recheck reachability without counting the same player twice.");
        story.Start();
        Require(story.Token == "" && !story.BeginTalk() && story.Started && story.Local && story.Remote.Contains(4) &&
                !story.RepeatForLegacy(legacy),
            "One-shot story steps must retain their original unnumbered Ready for newcomers.");

        var slow = new FightReadiness(true, 3) { Local = true };
        slow.Receive(firstA);
        slow.Receive(secondA);
        slow.Receive(firstB);
        slow.Start();
        Require(slow.BeginTalk() && slow.Remote.SetEquals([1]) && !slow.Receive(secondA),
            "A second acceptance sent while the previous spar still waits for B must survive exactly one start.");
        slow.Receive(secondB);
        slow.Start();
        Require(slow.Remote.Count == 0, "An early acceptance cannot carry through two starts.");
    }

    private static void CheckFestivalReady() {
        const string room = "Aqueduct_05";
        const string festival = "Aqueduct_05_festival";
        const string path = "Caravan_States";
        const string machine = "Conditions";
        const string host = "Caravan_States/Flea Festival/Flea Game - Juggling/Flea Games Host NPC";

        foreach (var scenes in new[] { new[] { room, festival }, new[] { festival, room } }) {
            var arrivals = new HashSet<int> { 0 };
            foreach (var sender in new[] { 2, 2, 1 }) {
                var scope = SharedStep.ReadyScene(room, path, machine);
                var target = scenes.FirstOrDefault(scene => scope == null || scene == scope);
                if (target == festival) {
                    arrivals.Add(sender);
                }
            }
            if (arrivals.Count != 3) {
                throw new Exception($"Festival Outro Finish has {arrivals.Count}/3 arrivals with {scenes[0]} loaded first.");
            }
        }

        if (SharedStep.ReadyScene(room, host, "Control") != festival ||
            SharedStep.ReadyScene("Aqueduct_04", path, machine) != null ||
            SharedStep.ReadyScene(room, path, "Control") != null ||
            SharedStep.ReadyScene(room, "Other", machine) != null) {
            throw new Exception("Only the festival host and reward steps in Aqueduct_05 should use the festival scene.");
        }
    }

    private static void CheckRematchTransport(bool legacy) {
        var packets = new PacketManager();
        var network = new NetServer(packets);
        var players = new ConcurrentDictionary<ushort, ServerPlayerData>();
        var server = CreateTestServer(network, packets, players);
        server.Initialize();
        var links = (ConcurrentDictionary<ushort, NetServerClient>) FindField(network, "_clientsById").GetValue(network)!;
        using var host = new PausePeer(legacy, packets, "host");
        using var guest = new PausePeer(legacy, packets, "guest");
        using var slow = new PausePeer(legacy, packets, "slow");
        var peers = new[] { host, guest, slow };
        var saves = peers.ToDictionary(p => p.Link.Id, p => new TestSave(p.Link.Id) {
            State = "origin" + p.Link.Id, IsHosting = () => p == host
        });
        var leader = saves[host.Link.Id];
        var last = saves[slow.Link.Id];
        leader.HoldRematchLobby = server.HoldBossLobbyForRematch;
        var sending = false;
        foreach (var peer in peers) {
            var id = peer.Link.Id;
            var save = saves[id];
            var name = peer == host ? "host" : "guest" + id;
            links[id] = peer.Link;
            peer.Link.IsRegistered = true;
            players[id] = new ServerPlayerData(id, name, name, name) {
                CurrentScene = "BossGate", RoomsEntered = 1, ConnectionToken = peer.Link.ConnectionToken
            };
            foreach (var other in saves.Values.Where(other => other != save)) save.Connect(other);
            save.EnterRematchArena = boss => {
                save.State = boss;
                return true;
            };
            save.EpochChanged = (epoch, members) => {
                if (peer == host) server.BeginQuickEpoch(epoch, members);
                peer.Client.BeginQuickEpoch(epoch);
            };
            save.Transmit = update => {
                sending = true;
                peer.Client.SetCoopSaveUpdate(new CoopSaveUpdate {
                    Kind = CoopSaveUpdateKind.QuickSession, Part = update.Part, PartCount = update.PartCount,
                    Key = update.Key, Sequence = update.Sequence, TargetId = update.TargetId, Scene = update.Scene,
                    Names = update.Names, Amounts = update.Amounts, StateName = update.StateName
                });
            };
            peer.OnSave = update => save.Receive(saves[update.PlayerId], new TestSaveUpdate {
                Part = update.Part, PartCount = update.PartCount, Key = update.Key, Sequence = update.Sequence,
                TargetId = update.TargetId, Scene = update.Scene, Names = update.Names, Amounts = update.Amounts,
                StateName = update.StateName
            });
        }
        void Deliver() {
            var budget = 30;
            while (sending) {
                Require(--budget > 0, "A rematch packet kept triggering another reply.");
                sending = false;
                foreach (var peer in peers) SendBossPackets(network, peer);
                foreach (var peer in peers) peer.ReceiveState();
            }
        }
        var previous = UnityEngine.Application.persistentDataPath;
        var clock = UnityEngine.Time.realtimeSinceStartup;
        var directory = Directory.CreateTempSubdirectory("ssmp-rematch-wire-");
        try {
            UnityEngine.Application.persistentDataPath = directory.FullName;
            void StartRun() {
                var previousEpoch = leader.Epoch;
                leader.InviteRematch(new(RematchMode.Series, ["lace", "phantom"], 25, 15));
                Deliver();
                Require(saves.Values.All(p => p.RematchState == RematchPhase.Inviting &&
                    p.RematchPlan is { Bosses: ["lace", "phantom"], Health: 25, Damage: 15 }),
                    "The real wire lost the invitation, route or difficulty.");
                foreach (var player in saves.Values) player.AcceptRematch();
                Deliver();
                Require(saves.Values.All(p => p.State == "lace" && p.Epoch == leader.Epoch && p.Epoch > previousEpoch &&
                    p.RematchProtected), "The entry packet did not survive its own world change.");
            }
            StartRun();
            foreach (var player in saves.Values.Where(p => p != last)) player.RematchStarted();
            Deliver();
            UnityEngine.Time.realtimeSinceStartup += 2;
            leader.RematchWon();
            Deliver();
            Require(last.RematchState == RematchPhase.Loading && leader.Restores == 0, "A slow participant lost their seat.");
            last.RematchStarted();
            Deliver();
            Require(saves.Values.All(p => p.State == "phantom" && p.RematchIndex == 1 && p.Restores == 1),
                "The second fight did not cross the return and entry packets.");
            foreach (var player in saves.Values) player.RematchStarted();
            Deliver();
            UnityEngine.Time.realtimeSinceStartup += 4;
            last.SlowReturn = true;
            leader.RematchWon();
            Deliver();
            Require(last.Arrive != null && leader.RematchState == RematchPhase.Returning && leader.Frozen,
                "The host released a teammate before the last return.");
            last.Arrive!();
            Deliver();
            Require(saves.Values.All(p => p.RematchState == RematchPhase.Results && !p.RematchProtected &&
                p.RematchResult == leader.RematchResult && p.RematchResult.Contains("00:06.000") &&
                p.State == "origin" + p.Self.Id), "The result or return position differed across the real wire.");
            last.SlowReturn = false;
            StartRun();
            foreach (var player in saves.Values) player.RematchStarted();
            Deliver();
            UnityEngine.Time.realtimeSinceStartup += 3;
            saves[guest.Link.Id].TestWipe();
            Deliver();
            Require(saves.Values.All(p => p.RematchState == RematchPhase.Results && p.RematchResult.Contains("Defeat") &&
                p.RematchResult.Contains("00:03.000") && p.RematchResult.Contains("00:06.000") &&
                p.State == "origin" + p.Self.Id && !p.RematchProtected), "A guest wipe replaced the best or skipped the return.");
            var score = directory.GetFiles("*.json", SearchOption.AllDirectories).Single();
            var previousScore = File.ReadAllText(score.FullName);
            StartRun();
            last.ExitRematch();
            Deliver();
            Require(saves.Values.All(p => p.RematchState == RematchPhase.Idle && !p.RematchProtected && !p.Frozen &&
                p.State == "origin" + p.Self.Id) && File.ReadAllText(score.FullName) == previousScore,
                "Leaving during entry stranded a participant or changed the score.");
        } finally {
            UnityEngine.Application.persistentDataPath = previous;
            UnityEngine.Time.realtimeSinceStartup = clock;
            directory.Delete(true);
        }
    }

    private static void CheckRematchLobby(bool legacy) {
        const string scene = "arena";
        var packets = new PacketManager();
        var network = new NetServer(packets);
        var players = new ConcurrentDictionary<ushort, ServerPlayerData>();
        var server = CreateTestServer(network, packets, players);
        server.Initialize();
        var links = (ConcurrentDictionary<ushort, NetServerClient>) FindField(network, "_clientsById").GetValue(network)!;
        using var host = Add("host");
        using var peer = Add("guest");
        using var slow = Add("slow");
        using var late = Add("late", true);
        ushort[] guests = [slow.Link.Id, peer.Link.Id];
        Action? Hold(ushort[] list) => server.HoldBossLobbyForRematch(list);
        Require(Hold([]) == null && Hold([peer.Link.Id]) == null && Hold([peer.Link.Id, peer.Link.Id]) == null &&
                Hold([host.Link.Id, peer.Link.Id]) == null && Hold([peer.Link.Id, late.Link.Id]) == null,
            "A rematch must match the entire admitted guest roster exactly.");
        var load = server.HoldBossLobbyForLoad();
        Require(load != null && Hold(guests) == null, "A rematch interrupted a quick load.");
        load!();
        var cancelled = Hold(guests);
        Require(cancelled != null, "The full roster could not reserve a rematch after the load ended.");
        cancelled!();
        Start();
        Require(Hold(guests) == null, "An ordinary fight was replaced by a rematch.");
        NewEpoch(1);
        var release = Hold(guests);
        Require(release != null && server.HoldBossLobbyForLoad() == null && Hold(guests) == null,
            "A running rematch must reject overlapping loads and invitations.");
        cancelled();
        var waiting = Login(late, "late");
        Require(waiting.WaitingForBoss && players.Count == 3, "A stale cancellation admitted a late player.");
        QuickAction[] commands = [
            QuickAction.RematchInvite, QuickAction.RematchReady, QuickAction.RematchStatus, QuickAction.RematchEnter,
            QuickAction.RematchStarted, QuickAction.RematchWipe, QuickAction.RematchCancel, QuickAction.RematchReturn,
            QuickAction.RematchReturned, QuickAction.RematchRelease, QuickAction.RequestLoad, QuickAction.LoadPart,
            QuickAction.Commit
        ];
        foreach (var action in commands) {
            var toHost = action is QuickAction.RematchReady or QuickAction.RematchStarted or QuickAction.RematchWipe or
                QuickAction.RematchCancel or QuickAction.RematchReturned;
            var toGuests = action >= QuickAction.RematchInvite && !toHost;
            SendControl(host);
            SendControl(peer);
            host.ReceiveState();
            peer.ReceiveState();
            slow.ReceiveState();
            late.ReceiveState();
            Require(host.CombatMessages == (toHost ? 1 : 0) && peer.CombatMessages == (toGuests ? 1 : 0) &&
                    slow.CombatMessages == (toGuests ? 1 : 0) && late.CombatMessages == 0,
                $"{action} reached the wrong players during a rematch.");
            host.CombatMessages = peer.CombatMessages = slow.CombatMessages = 0;

            void SendControl(PausePeer from) {
                from.Client.SetCoopSaveUpdate(new CoopSaveUpdate {
                    Kind = CoopSaveUpdateKind.QuickSession, Part = (ushort) action, TargetId = CoopTargets.Everyone
                });
                SendBossPackets(network, from);
            }
        }

        var first = Start();
        NewEpoch(2);
        Require(waiting.WaitingForBoss && players.Count == 3 && Start() > first,
            "Changing bosses must start a fresh native fight with the original seats.");
        NewEpoch(3);
        Require(waiting.WaitingForBoss, "Returning to the adventure opened the lobby before all players arrived.");
        release!();
        release();
        Require(!waiting.WaitingForBoss && waiting.PlayerInfos.Count == 3 && players.Count == 4,
            "The restored team should admit its waiting player exactly once.");
        Require(Hold([.. guests, late.Link.Id]) != null, "The next rematch must include the new teammate.");
        using var waitingAgain = Add("waiting", true);
        var waitingInfo = Login(waitingAgain, "waiting");
        late.Client.SetEnterSceneData(scene, new(2, 3), false, 0, 1);
        SendBossPackets(network, late);
        guests = [.. guests, late.Link.Id];
        Start();
        Invoke("OnClientTimeout", peer.Link);
        Require(waitingInfo.WaitingForBoss, "A disconnected guest cannot release the room host's rematch hold.");
        Invoke("OnClientTimeout", host.Link);
        Require(!waitingInfo.WaitingForBoss && players.ContainsKey(waitingAgain.Link.Id),
            "Losing the host must release the rematch lobby.");

        PausePeer Add(string name, bool pending = false) {
            var member = new PausePeer(legacy, packets, name);
            links[member.Link.Id] = member.Link;
            member.Link.IsRegistered = true;
            if (!pending) {
                players[member.Link.Id] = new ServerPlayerData(member.Link.Id, name, name, name) {
                    CurrentScene = scene, RoomsEntered = 1, ConnectionToken = member.Link.ConnectionToken
                };
            }
            return member;
        }

        void Invoke(string name, params object[] args) => typeof(ServerManager)
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(server, args);

        ServerInfo Login(PausePeer joining, string name) {
            var info = new ServerInfo();
            Invoke("OnConnectionRequest", joining.Link, new ClientInfo {
                Username = name, AuthKey = name, HandshakeVersion = ModVersion.HandshakeVersion
            }, info);
            joining.Client.SetBossRoomUpdate(new BossRoomUpdate { Kind = BossRoomUpdateKind.LobbyReady });
            SendBossPackets(network, joining);
            return info;
        }

        void NewEpoch(ulong epoch) {
            server.BeginQuickEpoch(epoch, guests);
            foreach (var member in new[] { host, peer, slow }) member.Client.BeginQuickEpoch(epoch);
        }

        ulong Start() {
            host.Client.SetBossRoomUpdate(new BossRoomUpdate {
                Kind = BossRoomUpdateKind.RequestParty, SceneName = scene, Visit = 1, Path = "Boss Scene", Peers = guests
            });
            SendBossPackets(network, host);
            var members = new[] { host, peer, slow, late }.Where(p => players.ContainsKey(p.Link.Id)).ToArray();
            foreach (var member in members) member.ReceiveState();
            Require(host.Boss.Count > 0 && members.All(p => p.Boss.Last().Fight == host.Boss.Last().Fight),
                "The native fight must reach every participant.");
            return host.Boss.Last().Fight;
        }
    }

    private enum LoadExit { Complete, PrepareFailed, HostTimeout, Disconnect, LoadTimeout, NoFightComplete, NoFightPrepareFailed }

    private static void CheckBossLoad(bool legacy, LoadExit exit = LoadExit.Complete, bool leaveTogether = false, bool steel = false) {
        const string scene = "arena";
        var packets = new PacketManager();
        var network = new NetServer(packets);
        var players = new ConcurrentDictionary<ushort, ServerPlayerData>();
        var server = CreateTestServer(network, packets, players);
        server.Initialize();
        var links = (ConcurrentDictionary<ushort, NetServerClient>) FindField(network, "_clientsById").GetValue(network)!;
        using var a = Add("host");
        using var b = Add("guest");
        var host = new TestSave(0) {
            State = "host", HoldBossLobbyForLoad = server.HoldBossLobbyForLoad, SteelProtectionEnabled = () => steel
        };
        var guest = new TestSave(1) { State = "guest", SteelProtectionEnabled = () => steel };
        var team = new[] { host, guest };
        host.Connect(guest);
        guest.Connect(host);
        host.QuickSaveNow();
        QuickSaveSessionCheck.Pump(team);
        Require(host.QuickSlotLabel().Length > 0, "The pre-fight checkpoint must exist.");
        using var late = Add("late", waiting: true);
        if (exit is LoadExit.NoFightComplete or LoadExit.NoFightPrepareFailed) {
            var arrivals = 0;
            var hostPackets = (PacketManager) FindField(a, "_packets").GetValue(a)!;
            hostPackets.RegisterClientUpdatePacketHandler<PlayerConnect>(ClientUpdatePacketId.PlayerConnect, player => {
                Require(player.Id == late.Link.Id, "The host received an unexpected newcomer.");
                arrivals++;
                host.Connect(new TestSave(player.Id), loaded: false);
            });
            guest.RejectPreparation = exit == LoadExit.NoFightPrepareFailed;
            host.QuickLoadNow();
            var acknowledgement = guest.RejectPreparation ? null : WaitForGuest();
            var joining = Login(late, "late");
            using var timedOut = Add("timedout", waiting: true);
            Require(Login(timedOut, "timedout").WaitingForBoss && links.TryRemove(timedOut.Link.Id, out _),
                "A third player's transport must be gone before the lobby releases it.");
            if (exit == LoadExit.NoFightComplete) {
                using var leaving = Add("leaving", waiting: true);
                Require(Login(leaving, "leaving").WaitingForBoss, "A second newcomer bypassed the load.");
                var party = FindField(server, "_bossParty").GetValue(server)!;
                bool? locked = null;
                var transport = (CapturingTransport) leaving.Link.TransportClient;
                transport.AfterWrite = () => locked = Monitor.IsEntered(party);
                SetField(leaving.Link.UpdateManager, "_isUpdating", true);
                leaving.Client.SetPlayerDisconnect();
                SendBossPackets(network, leaving);
                Require(locked == false && !links.ContainsKey(leaving.Link.Id),
                    $"Closing a waiting connection must release the party lock before stopping updates (held={locked}).");
            }
            a.ReceiveState();
            host.Tick();
            Require(host.Connected && host.QuickBusy && joining.WaitingForBoss && players.Count == 2 && arrivals == 0,
                $"A newcomer interrupted ordinary F9 (arrivals: {arrivals}, players: {players.Count}, host connected: {host.Connected}, busy: {host.QuickBusy}).");
            if (acknowledgement != null) host.Receive(guest, acknowledgement);
            QuickSaveSessionCheck.Pump(team);
            Require(!players.ContainsKey(timedOut.Link.Id), "A detached waiting connection was admitted during timeout.");
            Invoke("OnClientTimeout", timedOut.Link);
            a.ReceiveState();
            Require(team.All(p => p.Connected && !p.QuickBusy) && (host.Epoch == 0) == guest.RejectPreparation &&
                arrivals == 1 && !joining.WaitingForBoss && joining.PlayerInfos.Count == 2 && players.ContainsKey(late.Link.Id),
                "Ordinary F9 must release the newcomer once, after completion or preparation failure.");
            return;
        }
        var request = new BossRoomUpdate {
            Kind = BossRoomUpdateKind.RequestParty, SceneName = scene, Visit = 1, Path = "Boss Scene", Peers = [b.Link.Id]
        };
        Request();
        b.ReceiveState();
        var fight = a.Boss.Single().Fight;
        Require(fight != 0 && b.Boss.Single().Fight == fight, "Both players must start the original fight.");
        var info = Login(late, "late");
        Require(info.WaitingForBoss && players.Count == 2, "The late player should be ready in the lobby.");

        guest.RejectPreparation = true;
        host.QuickLoadNow();
        if (exit == LoadExit.PrepareFailed) {
            Leave(a);
            Leave(b);
            Require(host.QuickBusy && info.WaitingForBoss && players.Count == 2, "Clearing the room changed the team during preparation.");
            QuickSaveSessionCheck.Pump(team);
            Require(!host.QuickBusy && host.Epoch == 0 && players.ContainsKey(late.Link.Id),
                "A preparation failure kept the ready player waiting in an empty arena.");
            return;
        }
        QuickSaveSessionCheck.Pump(team);
        guest.RejectPreparation = false;
        Require(!host.QuickBusy && host.Epoch == 0 && info.WaitingForBoss, "A failed preparation interrupted the original fight.");
        Leave(a);
        Enter(a, 2);
        Require(a.Boss.Count == 2 && a.Boss.Last().Fight == fight && a.Boss.Last().Visit == 2,
            "An ordinary re-entry must still resume the fight.");
        a.Boss.Clear();
        b.Boss.Clear();
        if (steel) {
            a.Client.SetBossRoomUpdate(new BossRoomUpdate {
                Kind = BossRoomUpdateKind.PartyFinished, SceneName = scene, Visit = 2, Fight = fight, Path = request.Path
            });
            SendBossPackets(network, a);
            host.ReceiveFatalHit();
            QuickSaveSessionCheck.Pump(team);
            host.SteelLoad(host.SteelCheckpoint());
        } else {
            host.QuickLoadNow();
        }
        var loaded = WaitForGuest();
        Require(!((BossParty) FindField(server, "_bossParty").GetValue(server)!).TracksVisits,
            "A committed load retained a live fight or a completed visit.");
        if (exit is LoadExit.HostTimeout or LoadExit.Disconnect) {
            using var another = Add("another", waiting: true);
            Require(Login(another, "another").WaitingForBoss && players.Count == 2,
                "A connection during restore joined the snapshot after the fight was cleared.");
            if (exit == LoadExit.HostTimeout) {
                Invoke("OnClientTimeout", a.Link);
            } else {
                host.LoseConnection();
            }
            Require(players.ContainsKey(late.Link.Id) && players.ContainsKey(another.Link.Id),
                "The lobby remained locked after losing the host.");
            return;
        }
        Leave(a);
        if (leaveTogether) Leave(b);
        Enter(a, 3);
        if (!leaveTogether) Leave(b);
        Enter(b, 2);
        Require(a.Boss.Count == 0 && b.Boss.Count == 0,
            $"A quick load resumed fight {fight} without a trigger (host: {a.Boss.Count}, guest: {b.Boss.Count}).");
        Require(info.WaitingForBoss && players.Count == 2, "The ready lobby player joined before the team finished loading.");
        request.Visit = 3;
        Request();
        Require(a.Boss.Count == 0, "A start request slipped through while the checkpoint was loading.");
        if (exit == LoadExit.LoadTimeout) {
            UnityEngine.Time.realtimeSinceStartup += 91;
            host.Tick();
            Require(host.SteelPending && !host.QuickBusy && players.ContainsKey(late.Link.Id),
                "An aborted Steel Soul load must release the lobby without resolving the death.");
            return;
        }
        host.Receive(guest, loaded);
        Require(!host.QuickBusy && players.ContainsKey(late.Link.Id) && !info.WaitingForBoss && info.PlayerInfos.Count == 2,
            "The ready player needs a fresh roster once the host has all load acknowledgements.");
        QuickSaveSessionCheck.Pump(team);
        Require(team.All(p => p.Connected && !p.QuickBusy && !p.SteelPending), "The team did not finish restoring.");
        Request();
        Require(a.Boss.Count == 0, "The pre-load roster was accepted without the newly admitted player.");
        Enter(late, 1);
        request.Peers = [b.Link.Id, late.Link.Id];
        Request();
        var next = a.Boss.Single().Fight;
        Require(next != 0 && next != fight, "Regrouping must start a fresh fight.");
        server.BeginQuickEpoch(host.Epoch, [b.Link.Id]);
        Leave(a);
        Enter(a, 4);
        Require(a.Boss.Count == 2 && a.Boss.Last().Fight == next, "Repeating the same epoch erased a newer fight.");

        TestSaveUpdate WaitForGuest() {
            TestSaveUpdate? reply = null;
            QuickSaveSessionCheck.Pump(team, (sender, packet) => {
                if (sender == host && (TestQuickAction) packet.Part == TestQuickAction.Commit) {
                    server.BeginQuickEpoch(packet.Key, [b.Link.Id]);
                    a.Client.BeginQuickEpoch(packet.Key);
                    b.Client.BeginQuickEpoch(packet.Key);
                }
                if (sender == guest && (TestQuickAction) packet.Part == TestQuickAction.Loaded) {
                    reply = packet;
                    return false;
                }
                return true;
            });
            Require(reply != null && host.QuickBusy && host.Epoch != 0 && host.Epoch == guest.Epoch,
                "The load must wait for the last acknowledgement.");
            return reply!;
        }

        void Request() {
            a.Client.SetBossRoomUpdate(request);
            SendBossPackets(network, a);
            a.ReceiveState();
        }

        void Invoke(string method, params object[] args) => typeof(ServerManager)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(server, args);

        ServerInfo Login(PausePeer peer, string name) {
            var result = new ServerInfo();
            Invoke("OnConnectionRequest", peer.Link, new ClientInfo {
                Username = name, AuthKey = name, HandshakeVersion = ModVersion.HandshakeVersion
            }, result);
            peer.Client.SetBossRoomUpdate(new BossRoomUpdate { Kind = BossRoomUpdateKind.LobbyReady });
            SendBossPackets(network, peer);
            return result;
        }

        PausePeer Add(string name, bool waiting = false) {
            var peer = new PausePeer(legacy, packets, name);
            links[peer.Link.Id] = peer.Link;
            peer.Link.IsRegistered = true;
            if (!waiting) {
                players[peer.Link.Id] = new ServerPlayerData(peer.Link.Id, name, name, name) {
                    CurrentScene = scene, RoomsEntered = 1, ConnectionToken = peer.Link.ConnectionToken
                };
            }
            return peer;
        }

        void Leave(PausePeer peer) {
            peer.Client.SetLeftScene(scene);
            SendBossPackets(network, peer);
        }

        void Enter(PausePeer peer, uint visit) {
            peer.Client.SetEnterSceneData(scene, new(2, 3), false, 0, visit);
            SendBossPackets(network, peer);
            peer.ReceiveState();
        }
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

        CheckBossEventReplay("BATTLE START", "JUDGE DEFEATED");
        CheckBossEventReplay("JUDGE DEFEATED", "BATTLE START");
        Require(!BossIntroReplay.CanDeliver(false, false) && !BossIntroReplay.CanDeliver(true, true) &&
                !BossIntroReplay.CanDeliver(false, true) && BossIntroReplay.CanDeliver(true, false),
            "An inactive or transitioning controller must not consume the queued entrance.");
    }

    private static void CheckBossEventReplay(string early, string other) {
        var missed = new HashSet<string>();
        var taken = new List<string>();
        Require(BossIntroReplay.RememberMissed(early, null, missed),
            $"The local controller must remember {early} before it can take it.");
        Require(!BossIntroReplay.RememberTaken(early, taken, missed, active: false) &&
                !BossIntroReplay.RememberTaken(early, taken, missed, switching: true) &&
                taken.Count == 0 && missed.SetEquals([early]),
            $"An inactive or transitioning controller discarded {early} before it could handle it.");
        Require(BossIntroReplay.RememberMissed(early, taken, missed) && missed.SetEquals([early]),
            $"A cumulative replay must schedule {early} even when the local boss already sent it.");
        Require(BossIntroReplay.RememberMissed(other, taken, missed) &&
                BossIntroReplay.RememberTaken(early, taken, missed) && missed.SetEquals([other]),
            $"Taking {early} naturally must retire just that event.");
        Require(!BossIntroReplay.RememberMissed(early, taken, missed) &&
                !BossIntroReplay.RememberTaken(early, taken, missed) && missed.SetEquals([other]) &&
                BossIntroReplay.RememberMissed(other, taken, missed),
            "Repeated local and remote events must leave only the outstanding transition eligible.");
        Require(BossIntroReplay.RememberTaken(other, taken, missed) && missed.Count == 0 &&
                taken.SequenceEqual([early, other]), "Only the first consumption of each event should be shared.");
    }

    private static void CheckBossLobby(bool legacy, bool mixedProgress = false, bool priorArenaWin = false) {
        const string scene = "arena";
        var path = priorArenaWin ? "BattleScene:Boss Arena" : "Boss Scene";
        var packets = new PacketManager();
        var network = new NetServer(packets);
        var players = new ConcurrentDictionary<ushort, ServerPlayerData>();
        var server = CreateTestServer(network, packets, players);
        server.Initialize();
        var links = (ConcurrentDictionary<ushort, NetServerClient>) FindField(network, "_clientsById").GetValue(network)!;
        using var a = Add("host", scene);
        using var b = Add("guest", scene);
        using var c = Add("slow", "hall");
        using var late = Add("late", null);
        players[a.Link.Id].IsSceneHost = true;

        if (!mixedProgress) {
            var spar = new FightReadiness(true, 1);
            spar.Start();
            spar.BeginTalk();
            Boss(a, new BossRoomUpdate {
                Kind = BossRoomUpdateKind.Ready, SceneName = scene, Path = "Garmond Fighter", FsmName = "Control",
                FromState = spar.Token
            });
            b.ReceiveState();
            var ready = b.Boss.Single();
            Require(ready.Kind == BossRoomUpdateKind.Ready && ready.PlayerId == a.Link.Id &&
                    ready.Path == "Garmond Fighter" && ready.FsmName == "Control" && ready.FromState == spar.Token,
                "The relay must preserve the rematch token on the parent FSM that takes over from Garmond's dialogue.");
            b.Boss.Clear();
        }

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
                Path = path + "/other", VariableName = "unrelated"
            });
            c.ReceiveState();
            Require(!c.Boss.Any(word => word.Kind == BossRoomUpdateKind.PartyFinished),
                "A victory for another controller reached this fight.");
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

        Invoke("OnClientTimeout", b.Link);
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
                players[peer.Link.Id] = new ServerPlayerData(peer.Link.Id, name, name, name) {
                    CurrentScene = room, RoomsEntered = 1, ConnectionToken = peer.Link.ConnectionToken
                };
            }
            return peer;
        }

        ServerInfo Login(PausePeer peer, string name = "newcomer") {
            var result = new ServerInfo();
            Invoke("OnConnectionRequest", peer.Link, new ClientInfo { Username = name, AuthKey = name, HandshakeVersion = ModVersion.HandshakeVersion }, result);
            return result;
        }

        void Boss(PausePeer peer, BossRoomUpdate update) {
            peer.Client.SetBossRoomUpdate(update);
            Send(peer);
            peer.ReceiveState();
        }

        void Send(PausePeer peer) => SendBossPackets(network, peer);

        void Invoke(string method, params object[] args) => typeof(ServerManager)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(server, args);
    }

    private static void SendBossPackets(NetServer network, PausePeer peer) {
        Flush(peer.Client);
        foreach (var frame in OvertakeAndDuplicate(peer.Uplink.Frames)) {
            byte[]? leftover = null;
            var raw = PacketManager.HandleReceivedData(frame, frame.Length, ref leftover);
            typeof(NetServer).GetMethod("HandleClientPackets", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(network, [peer.Link, raw]);
        }
        peer.Uplink.Frames.Clear();
    }
}
