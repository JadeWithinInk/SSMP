extern alias production;

using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using Newtonsoft.Json.Linq;
using SSMP.Game.Client.Save;
using SSMP.Networking.Packet.Data;
using UnityEngine;
using Kind = production::SSMP.Networking.Packet.Data.CoopSaveUpdateKind;
using Traffic = production::SSMP.Game.Client.Save.RematchTraffic;
using BossKind = production::SSMP.Networking.Packet.Data.BossRoomUpdateKind;

namespace ProtocolCheck;

internal static class RematchSessionCheck {
    private static readonly RematchPlan Duel = new(RematchMode.Single, ["lace"], 20, 15);

    public static void Run() {
        var previous = Application.persistentDataPath;
        var clock = Time.realtimeSinceStartup;
        Application.persistentDataPath = Directory.CreateTempSubdirectory("ssmp-rematch-").FullName;
        try {
            CheckIsolation();
            CheckRewards();
            CheckSnapshot();
            var squad = new Squad();
            var (host, second, third) = (squad.Host, squad.B, squad.C);
            host.InviteRematch(Duel with { Bosses = ["hidden"] });
            host.InviteRematch(Duel with { Damage = 0 });
            host.InviteRematch(Duel with { Mode = RematchMode.Rush });
            host.InviteRematch(Duel with { Mode = RematchMode.Series });
            third.InviteRematch(Duel);
            Expect(!squad.Held && squad.Players.All(p => !p.RematchBusy), "Invalid challenge was accepted.");
            host.InviteRematch(Duel);
            var invite = host.Sent.Single();
            squad.Pump();
            second.AcceptRematch();
            host.AcceptRematch();
            squad.Pump();
            Expect(squad.Held && second.Frozen && third.RematchCount == 2 && !third.Frozen &&
                host.RematchPlan?.Health == 20 && third.RematchPlan?.Damage == 15, "Ready status or difficulty disagreed.");
            host.QuickSaveNow();
            second.QuickLoadNow();
            squad.Pump();
            Expect(host.Generation == 0 && host.RematchState == RematchPhase.Inviting, "F5 or F9 crossed an invitation.");
            third.AcceptRematch();
            squad.Pump();
            var firstEpoch = host.Epoch;
            Expect(firstEpoch != 0 && squad.Players.All(p => p.Epoch == firstEpoch && p.RematchProtected &&
                p.RematchState == RematchPhase.Loading && !p.Frozen), "Arena entry was not atomic.");
            host.RematchStarted();
            second.RematchStarted();
            squad.Pump();
            Expect(third.RematchState == RematchPhase.Loading && squad.Held, "A slow teammate lost a seat.");
            third.RematchStarted();
            squad.Pump();
            Expect(second.IncomingDamage(0) == 0 && second.IncomingDamage(1) == 2 && third.IncomingDamage(3) == 5,
                "Damage multiplier was missing or changed a harmless hit.");
            squad.Advance(4);
            squad.Paused = true;
            squad.Advance(20);
            squad.Paused = false;
            squad.Advance(3);
            second.SlowReturn = true;
            host.RematchWon();
            squad.Pump();
            Expect(squad.Held && host.Frozen && second.RematchProtected && host.RematchState == RematchPhase.Returning &&
                !Directory.Exists(Path.Combine(Application.persistentDataPath, "rematch-scores")), "Early result or admission.");
            second.Arrive!();
            squad.Pump();
            second.SlowReturn = false;
            squad.Restored(RematchPhase.Results);
            Expect(host.RematchResult.Contains("00:07.000") && third.RematchResult == host.RematchResult &&
                host.Epoch > firstEpoch && second.IncomingDamage(3) == 3, "Clock, reward or boundary was wrong.");
            squad.Start(Duel);
            third.Receive(host, invite);
            squad.Advance(9);
            host.RematchWon();
            squad.Pump();
            squad.Restored(RematchPhase.Results);
            Expect(host.RematchResult.Contains("00:09.000") && second.RematchResult.Contains("00:07.000"),
                "Second victory replaced the faster time.");
            squad.Start(Duel);
            squad.Advance(1);
            third.TestWipe();
            squad.Pump();
            squad.Restored(RematchPhase.Results);
            Expect(host.RematchResult.Contains("Defeat") && host.RematchResult.Contains("00:07.000"), "Wipe counted as a victory.");
            CheckSeries();
            CheckAdventureAfterResults();
            CheckReleaseOrder();
            CheckFailures();
            Console.WriteLine("Team rematch session checks passed.");
        } finally {
            Directory.Delete(Application.persistentDataPath, true);
            Application.persistentDataPath = previous;
            Time.realtimeSinceStartup = clock;
        }
    }

    private static void CheckIsolation() {
        Kind[] allowed = [Kind.QuickSession, Kind.RescueOffer, Kind.RescueEnd, Kind.SilkCombo, Kind.OwnCreature];
        Kind[] blocked = [Kind.WorldChange, Kind.WishChange, Kind.WishTurnIn, Kind.RosaryGift, Kind.BossFight,
            Kind.JournalKill, Kind.HostSave, Kind.BossWishDrops, Kind.StoryItem, Kind.RescueLost, (Kind) 255];
        Expect(allowed.All(Traffic.Allows) && !blocked.Any(Traffic.Allows), "Unsafe rematch traffic policy.");
        Expect(!Traffic.Blocks(BossKind.ChallengeUsed) && !Traffic.Blocks(BossKind.ChallengeTold) &&
            Traffic.Blocks(BossKind.RecordSet) && Traffic.Blocks(BossKind.TalkStoryPlayed),
            "The challenge intro was blocked with adventure records.");
    }

    private static void CheckSnapshot() {
        var game = new GameManager { PlayTime = 345.25f };
        game.playerData["CurrentCrestID"] = "temporary";
        game.playerData["PreviousCrestID"] = "Hunter";
        game.playerData["IsCurrentCrestTemp"] = true;
        game.playerData["playTime"] = 300f;
        game.playerData["geo"] = 89;
        game.playerData["defeatedPhantom"] = true;
        game.sceneData["persistentBools"] = new JObject { ["door"] = true };
        var before = game.playerData.DeepClone();
        var snapshot = RematchSnapshot.Capture(game);
        Expect(JToken.DeepEquals(before, game.playerData), "Preparing a rematch changed the live crest or save time.");
        game.playerData["geo"] = 0;
        game.playerData["defeatedPhantom"] = false;
        game.sceneData["persistentBools"]!["door"] = false;
        before["playTime"] = 345.25f;
        Expect(JToken.DeepEquals(before, snapshot["playerData"]) && (bool) snapshot["sceneData"]!["persistentBools"]!["door"]!,
            "The adventure snapshot lost session time, gear, currency, boss or scene state.");
        game.CreateSaveGameData(game.profileID);
        Expect((string?) game.playerData["CurrentCrestID"] == "Hunter", "The native save control did not switch crests.");
    }

    private static void CheckRewards() {
        var hooks = new Dictionary<Type, Delegate>();
        var protectedRun = false;
        RematchRewards.Register(() => protectedRun, (method, hook) => hooks.Add(method!.DeclaringType!, hook));
        Check<AutoEquipTool>();
        Check<SpawnSkillGetMsg>();
        Check<SpawnPowerUpGetMsg>();

        void Check<T>() where T : FsmStateAction, new() {
            var given = 0;
            void Enter(T action) {
                if (hooks.TryGetValue(typeof(T), out var hook)) ((Action<Action<T>, T>) hook)(_ => given++, action);
                else given++;
            }
            protectedRun = true;
            var reward = new T();
            Enter(reward);
            Expect(given == 0 && reward.Finished, $"Rematch repeated or stalled {typeof(T).Name}.");
            protectedRun = false;
            Enter(new T());
            Expect(given == 1, $"Adventure lost {typeof(T).Name}.");
        }
    }

    private static void CheckAdventureAfterResults() {
        var s = new Squad();
        s.Host.QuickSaveNow();
        QuickSaveSessionCheck.Pump(s.Players);
        var generation = s.B.Generation;
        Expect(generation != 0 && s.Host.QuickSlotLabel() != "", "Could not make the adventure checkpoint.");
        s.Start(Duel);
        s.Advance(2);
        s.Host.RematchWon();
        s.Pump();
        s.Host.ExitRematch();
        s.Host.State = "after";
        s.Host.QuickLoadNow();
        QuickSaveSessionCheck.Pump(s.Players);
        Expect(s.B.Generation == generation, "A rematch overwrote the adventure checkpoint.");
        s.Restored(RematchPhase.Idle);
        s.Start(Duel);
        s.Host.RematchWon();
        s.Pump();
        s.B.ExitRematch();
        s.B.QuickLoadNow();
        s.Pump();
        Expect(s.Host.RematchState == RematchPhase.Idle && s.Host.QuickRequester != "",
            "The results blocked a teammate's reload request.");
    }

    private static void CheckReleaseOrder() {
        var s = new Squad();
        s.Start(Duel);
        s.Advance(2);
        s.Host.RematchWon();
        s.Pump(afterRelease: () => {
            s.B.Connect(new CoopSave(3));
            s.B.Tick();
        });
        s.Restored(RematchPhase.Results);
        s = new Squad();
        s.Start(Duel with { Mode = RematchMode.Series, Bosses = ["lace", "phantom"] });
        s.Host.RematchWon();
        s.Pump(beforeNextLeg: s.B.ExitRematch);
        s.Restored(RematchPhase.Idle);
        s = new Squad();
        s.Start(Duel);
        s.C.RejectCommit = true;
        s.Host.RematchWon();
        s.Pump();
        s.Host.LosePeer(s.C);
        s.B.LosePeer(s.C);
        s.C.LoseConnection();
        s.Advance(1);
        Expect(!s.Held && !s.B.RematchProtected && !s.Host.RematchProtected &&
            s.Host.RematchState == RematchPhase.Idle, "A disconnected failed restore held the team until timeout.");
    }

    private static void CheckSeries() {
        foreach (var mode in new[] { RematchMode.Series, RematchMode.Rush }) {
            var s = new Squad();
            s.Start(Duel with { Mode = mode, Bosses = ["lace", "phantom"] });
            var first = s.Host.Epoch;
            s.Advance(3);
            s.Host.RematchWon();
            var stale = s.Host.Sent.First(p => (QuickAction) p.Part == QuickAction.RematchReturn);
            s.Pump();
            s.C.Receive(s.Host, stale);
            Expect(s.Held && s.Players.All(p => p.RematchIndex == 1 && p.Epoch > first && p.Restores == 1 &&
                p.State == "phantom" && p.RematchState == RematchPhase.Loading), "Series released seats or reused a stale leg.");
            s.Advance(12);
            s.StartClocks();
            s.Advance(5);
            s.Host.RematchWon();
            s.Pump();
            s.Restored(RematchPhase.Results);
            Expect(s.Host.RematchResult.Contains("00:08.000") && s.C.Restores == 2, "Transit time entered the series score.");
            s.Host.ExitRematch();
            Expect(!s.Host.RematchBusy && s.Host.RematchState == RematchPhase.Idle, "Could not dismiss results.");
        }
    }

    private static void CheckFailures() {
        var s = new Squad();
        s.Host.InviteRematch(Duel);
        s.Pump();
        s.B.AcceptRematch();
        s.C.ExitRematch();
        s.Pump();
        s.Restored(RematchPhase.Idle);
        s.Host.InviteRematch(Duel);
        s.Pump();
        s.Host.AcceptRematch();
        s.Advance(91);
        s.Restored(RematchPhase.Idle);
        s.C.CanPlayRematch = false;
        s.Host.InviteRematch(Duel);
        s.Pump();
        s.Restored(RematchPhase.Idle);
        s.C.CanPlayRematch = true;
        s.Start(Duel);
        s.B.ExitRematch();
        s.Pump();
        s.Restored(RematchPhase.Idle);
        s.Start(Duel);
        s.Host.LosePeer(s.C);
        s.B.LosePeer(s.C);
        s.C.LoseConnection();
        s.Advance(1);
        s.Restored(RematchPhase.Idle);
        s = new Squad();
        s.Start(Duel);
        s.B.SlowReturn = true;
        s.Host.RematchWon();
        s.Pump();
        foreach (var member in s.Players) member.LoseConnection();
        s.B.Arrive!();
        s.Restored(RematchPhase.Idle);
        s = new Squad();
        s.Start(Duel);
        foreach (var member in s.Players) member.LoseConnection();
        s.Restored(RematchPhase.Idle);
        s = new Squad();
        s.Start(Duel);
        s.C.RejectCommit = true;
        s.Host.RematchWon();
        s.Pump();
        Expect(s.C.RestoreFailed && s.C.RematchProtected && s.Host.RematchState != RematchPhase.Results,
            "Unsafe write or record after failed restoration.");
        s.Advance(180);
        Expect(!s.Held && !s.Host.RematchProtected && !s.B.RematchProtected &&
            s.Host.RematchState == RematchPhase.Idle, "A failed member held restored teammates forever.");
    }

    private sealed class Squad {
        internal readonly CoopSave[] Players = [new(0), new(1), new(2)];
        internal CoopSave Host => Players[0];
        internal CoopSave B => Players[1];
        internal CoopSave C => Players[2];
        internal bool Held;
        internal bool Paused;

        internal Squad() {
            foreach (var player in Players) {
                foreach (var peer in Players.Where(other => other != player)) player.Connect(peer);
                player.State = "adventure" + player.Self.Id;
                var id = player.Self.Id;
                player.Adventure.playerData["CurrentCrestID"] = "crest" + id;
                player.Adventure.playerData["geo"] = 34 + id;
                player.Adventure.playerData["defeatedLace1"] = id == 0;
                player.Adventure.playerData["quest"] = new JObject { ["stage"] = 2 + id };
                player.Adventure.sceneData["checkpoint"] = "gate" + id;
                player.RematchPaused = () => Paused;
                player.EnterRematchArena = boss => {
                    CheckAdventure(player);
                    Expect(player.State == "adventure" + player.Self.Id && player.RematchProtected, "Dirty arena entry.");
                    player.State = boss;
                    player.Adventure.playerData["CurrentCrestID"] = "other";
                    player.Adventure.playerData["geo"] = 0;
                    player.Adventure.playerData["defeatedLace1"] = player.Self.Id != 0;
                    player.Adventure.playerData["quest"]!["stage"] = 10;
                    player.Adventure.sceneData["checkpoint"] = boss;
                    return true;
                };
            }
            Host.HoldRematchLobby = members => {
                Expect(!Held && members.Order().SequenceEqual(new ushort[] { 1, 2 }), "Wrong roster.");
                Held = true;
                return () => Held = false;
            };
        }

        internal void Start(RematchPlan plan) {
            Host.InviteRematch(plan);
            Pump();
            foreach (var p in Players) p.AcceptRematch();
            Pump();
            StartClocks();
        }

        internal void StartClocks() {
            foreach (var p in Players) p.RematchStarted();
            Pump();
            Expect(Held && Players.All(p => p.RematchState == RematchPhase.Fighting), "Fight did not begin.");
        }

        private static void CheckAdventure(CoopSave player) {
            var id = player.Self.Id;
            var data = player.Adventure.playerData;
            Expect((string?) data["CurrentCrestID"] == "crest" + id && (int?) data["geo"] == 34 + id &&
                (bool?) data["defeatedLace1"] == (id == 0) && (int?) data["quest"]?["stage"] == 2 + id &&
                (string?) player.Adventure.sceneData["checkpoint"] == "gate" + id,
                $"The adventure of player {id} changed during the challenge.");
        }

        internal void Restored(RematchPhase state) {
            foreach (var player in Players) CheckAdventure(player);
            Expect(!Held && Players.All(p => !p.RematchProtected && !p.Frozen &&
                p.State == "adventure" + p.Self.Id && p.RematchState == state), "Adventure or invitation did not recover.");
        }

        internal void Advance(float seconds) {
            Time.realtimeSinceStartup += seconds;
            foreach (var p in Players) p.Tick();
            Pump();
        }

        internal void Pump(Action? afterRelease = null, Action? beforeNextLeg = null) {
            var budget = 300;
            while (Players.Any(p => p.Sent.Count != 0)) {
                foreach (var p in Players) {
                    while (p.Sent.TryDequeue(out var message)) {
                        Expect(--budget > 0, "Unbounded message loop.");
                        if ((QuickAction) message.Part == QuickAction.RematchRelease) afterRelease?.Invoke();
                        if ((QuickAction) message.Part == QuickAction.RematchEnter && message.PartCount > 0) {
                            beforeNextLeg?.Invoke();
                        }
                        foreach (var peer in Players.Where(q => p != q && q.Connected &&
                                     (message.TargetId == q.Self.Id || message.TargetId == CoopTargets.Everyone) &&
                                     QuickAuthority.MaySend((QuickAction) message.Part, p.QuickIsHost, q.QuickIsHost))) {
                            peer.Receive(p, message);
                        }
                    }
                }
            }
        }
    }

    private static void Expect(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
