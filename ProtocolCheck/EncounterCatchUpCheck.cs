extern alias production;

using SSMP.Game.Client;
using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using SSMP.Networking.Packet.Data;
using Client = production::SSMP.Game.Client;

namespace ProtocolCheck;

internal static class EncounterCatchUpCheck {
    public static void Run() {
        CheckArena();
        CheckArenaGates();
        CheckLavaRoof();
        CheckSeparateEntrances();
        CheckArenaHostTransfer();
        CheckLastWaveHandoff();
        CheckDelayedArenaCallbacks();
        CheckBoss();
        Console.WriteLine(
            "Encounter catch-up passed: gates, host transfer, late victory, stale waves, callbacks, last hit and phase reset."
        );
    }

    private static void CheckLavaRoof() {
        const float bottom = 20.43f;
        static bool CanClose(float? heroTop, bool ended = false, bool active = true) =>
            ArenaCatchUpOrder.CanCloseLavaRoof(heroTop, bottom, ended, active);

        Check(!CanClose(28f), "Bone_East_LavaChallenge: remote start must not seal the roof below a late player");
        Check(!CanClose(null), "The roof must wait for the local player to spawn");
        Check(!CanClose(22f) && !CanClose(bottom), "The roof must not close through a descending player");
        Check(!CanClose(20f, active: false), "The delayed roof must not be armed before the native start resumes");
        Check(!CanClose(20f, ended: true, active: false), "Victory during the start delay must leave the roof open");
        Check(CanClose(20f), "The roof must close once the entire player is below it");
        Check(!CanClose(20f, ended: true), "A late descent after victory must not close the roof");
    }

    private static void CheckSeparateEntrances() {
        static bool Matches(string scene, string owner, string fsm, string state, string message) =>
            ArenaCatchUpOrder.IsEntranceTrigger(ArenaCatchUpOrder.GetEntrance(scene), owner, fsm, state, message);
        static bool Inside(float min, float max, float left, float right) =>
            Client.BossTrigger.BetweenGates(min, max, left, right);
        static bool InRingRoom(float bottom, float top) => Inside(117f, 118f, 103.81f, float.PositiveInfinity) &&
            ArenaCatchUpOrder.AtEntranceHeight(bottom, top, 35.79f - 1.5f, 55.38f + 1.5f);

        Check(!ArenaCatchUpOrder.EntranceFinished(false, null) &&
              !ArenaCatchUpOrder.EntranceFinished(false, BattleSceneStatus.Running) &&
              ArenaCatchUpOrder.EntranceFinished(true, BattleSceneStatus.Running) &&
              ArenaCatchUpOrder.EntranceFinished(false, BattleSceneStatus.Won) &&
              ArenaCatchUpOrder.EntranceFinished(false, BattleSceneStatus.AlreadyWon),
            "A delayed entrance must respect victory even before the native end sequence runs");
        Check(Matches("Cog_10_Destroyed", "Wake Scene", "Control", "Idle", "ENTER") &&
              Matches("Library_02", "Door Closer", "Control", "State 1", "ENTER"),
            "A late arrival must not close the cog roof or library doors after victory");
        foreach (var message in new[] { "ENTER", "DID TAUNT", "NOISE START" }) {
            Check(Matches("Bay_Ship_06", "Start Control", "Control", "Idle", message),
                "A finished mess hall must ignore late starts by walking in, taunting or making noise");
        }
        Check(Matches("Under_18", "Battle Start Sequence", "Start Control", "Idle", "OPEN") &&
              Matches("Under_18", "Battle Start Sequence", "Start Control", "Start Pause", "FINISHED") &&
              Matches("Bay_Ship_06", "Start Control", "Control", "Range Check", "START") &&
              !Matches("Under_18", "Harpoon Ring Pull Switch", "Pull Control", "Idle", "CONNECT"),
            "Only the completed battle must ignore the pull, not the ring itself");
        Check(!Matches("Cog_10_Destroyed", "Wake Scene", "Control", "Idle", "BATTLE COMPLETED") &&
              !Matches("Library_02", "Door Closer", "Control", "State 1", "BG OPEN") &&
              !Matches("Under_10", "Battle Start Sequence", "Start Control", "Idle", "OPEN") &&
              !Matches("Bay_Ship_06", "Other", "Control", "Idle", "ENTER"),
            "Completion, opening, unrelated switches and other rooms must keep their native behaviour");

        Check(!Inside(102f, 103f, 103.81f, float.PositiveInfinity) &&
              !Inside(103.8f, 104.5f, 103.81f, float.PositiveInfinity) &&
              Inside(104f, 105f, 103.81f, float.PositiveInfinity),
            "Under_18 must wait for a late player to clear the door after the shared pull");
        Check(!InRingRoom(13f, 15f) && InRingRoom(33f, 35f) && InRingRoom(40f, 42f),
            "A player in the lower Under_18 passage must not close the gate above them");
        Check(!Inside(274f, 275f, 274.86f, 312.9f) && !Inside(312f, 313f, 274.86f, 312.9f) &&
              Inside(285f, 286f, 274.86f, 312.9f), "Both approaches to the mess hall must stay passable");
        Check(!Inside(7.5f, 8.5f, 18f, 55.99f) && !Inside(61.5f, 62.5f, 18f, 55.99f) &&
              !Inside(17.8f, 18.8f, 18f, 55.99f) && Inside(31.5f, 32.5f, 18f, 55.99f),
            "Clover_19 camera locks extend past both physical gates");
    }

    private enum StartState { Default, StartOpen }

    private sealed class TestGate {
        public StartState startState = StartState.StartOpen;
        public bool activated;
        public bool isClosed;
        public int Opens;

        public void ForceClose() => isClosed = true;

        public void Open() {
            if (startState == StartState.StartOpen && !isClosed || activated) return;
            activated = true;
            isClosed = false;
            Opens++;
        }
    }

    private static void CheckArenaGates() {
        static void Close(TestGate door) => Client.ArenaGate<TestGate>.ForceClose(door, g => g.ForceClose());
        static bool NeedsOpen(TestGate door) => Client.ArenaGate<TestGate>.NeedsOpen(door);

        var gate = new TestGate();
        Close(gate);
        gate.Open();
        Check(!gate.isClosed && gate.Opens == 1, "The initial release opens the gate");
        Close(gate);
        Check(gate.isClosed, "Locking in again must close the gate until the battle ends");
        gate.Open();
        gate.Open();
        Check(!gate.isClosed && gate.Opens == 2 && !NeedsOpen(gate),
            "Greymoor_04 must reopen once after release, relock and victory");

        Client.ArenaGate<TestGate>.ForceClose(gate, _ => { });
        Check(gate.activated && !gate.isClosed, "A held close must leave the opened gate untouched");
        Close(gate);
        Close(gate);
        Check(NeedsOpen(gate), "A missed victory event must allow a single retry");
        gate.Open();
        Check(gate.Opens == 3 && !NeedsOpen(gate), "The retry must not repeat");

        var delayed = new TestGate { isClosed = true, activated = true };
        Close(delayed);
        Check(delayed.activated && !NeedsOpen(delayed),
            "An opening already in progress must not start a second time");
        var other = new TestGate { startState = StartState.Default, activated = true };
        Close(other);
        Check(other.activated && !NeedsOpen(other), "Leave other gate types alone");
        var unknown = new object();
        var closes = 0;
        Client.ArenaGate<object>.ForceClose(unknown, _ => closes++);
        Check(closes == 1 && !Client.ArenaGate<object>.NeedsOpen(unknown), "Missing fields must preserve vanilla closing");
    }

    private static void CheckArenaHostTransfer() {
        const string arenaRoom = "arena room";
        const string nextRoom = "next room";
        const long transferOrder = 2;
        const float requestedAt = 10f;
        const float transferAt = 14f;
        const float deadline = 15f;

        var formerHost = new SceneAuthority();
        var waitingPlayer = new SceneAuthority();
        var newHost = new SceneAuthority();
        formerHost.Set(host: true, order: 1, transfer: false);
        waitingPlayer.Set(host: false, order: 1, transfer: false);
        newHost.Set(host: false, order: 1, transfer: false);

        var request = new ArenaStartRequest();
        request.Begin(requestedAt);
        Check(!CanAnswer(nextRoom, formerHost) && !CanAnswer(arenaRoom, newHost),
            "The original request reaches neither the departed host nor the next host before promotion");

        Check(waitingPlayer.CanApply(transferOrder, transfer: true) &&
              !waitingPlayer.Set(host: false, order: transferOrder, transfer: true),
            "An accepted transfer to another player keeps the waiting player a follower");
        Check(newHost.Set(host: true, order: transferOrder, transfer: true),
            "The remaining player outside the gates takes over before handling the retry");
        Check(request.CanRetry(transferAt) && CanAnswer(arenaRoom, newHost),
            "The follower's pending request reaches the scene host after the handover");
        Check(!waitingPlayer.CanApply(transferOrder, transfer: true) &&
              !waitingPlayer.CanApply(1, transfer: true),
            "Duplicate and older transfers cannot retry the request");

        var unanswered = request;
        request = default;
        Check(!request.Pending && !request.CanRetry(transferAt) && !request.Expire(deadline),
            "An answered or cleared request can neither retry nor release the gates on timeout");
        Check(!unanswered.Expire(transferAt) && unanswered.CanRetry(transferAt) &&
              !unanswered.CanRetry(deadline) && unanswered.Expire(deadline) && !unanswered.Expire(deadline),
            "A silent new host leaves the original deadline in place and releases the waiting player once");

        static bool CanAnswer(string scene, SceneAuthority authority) => scene == arenaRoom && authority.Role == true;
    }

    private static void CheckLastWaveHandoff() {
        var waves = new[] { "Wave 1", "Wave 2", "Wave 4", "Wave 5" };
        var called = new HashSet<string>(waves[..3]);
        var occupied = new HashSet<string> { waves[3] };
        bool Recheck(int wave = 3, int current = 3, BattleSceneStatus? host = BattleSceneStatus.Running) =>
            ArenaCatchUpOrder.ShouldRecheckLastWave(host, wave, current, waves, called, w => !occupied.Contains(w));

        Check(!Recheck(), "A scheduled last wave must not end during its spawn delay.");
        called.Add(waves[3]);
        Check(!Recheck(), "A zero count from the former host cannot bypass a remaining enemy.");
        occupied.Clear();
        Check(Recheck(), "Ant_05b needs a native recount after promotion if the follower cleared the last wave.");
        Check(!Recheck(host: null) && !Recheck(host: BattleSceneStatus.Won) &&
              !Recheck(host: BattleSceneStatus.AlreadyWon) && !Recheck(2, 2) && !Recheck(3, 2) && !Recheck(-1, -1),
            "Do not repeat a completed handoff or end a different, pending or earlier wave.");
        occupied.Add(waves[1]);
        Check(!Recheck(), "An enemy from a previous wave still blocks the final recount.");
        occupied.Clear();
        called.Remove(waves[3]);
        Check(!Recheck(), "An empty wave must actually have started before the handoff.");
    }

    private static void CheckArena() {
        Check(ArenaCatchUpOrder.IsCompletedOnArrival(BattleSceneStatus.Won, started: false, localSceneHost: false),
            "An arena won before the local fight started requires a completed snapshot");
        Check(!ArenaCatchUpOrder.IsCompletedOnArrival(BattleSceneStatus.Won, started: true, localSceneHost: false),
            "A player already fighting must receive the live victory");
        Check(!ArenaCatchUpOrder.IsCompletedOnArrival(BattleSceneStatus.Won, started: false, localSceneHost: true),
            "A following player's result cannot replace the local host's start decision");
        foreach (var terminal in new[] { BattleSceneStatus.Won, BattleSceneStatus.AlreadyWon }) {
            Check(ArenaCatchUpOrder.IsStaleWave(terminal, 1, BattleSceneStatus.Running, 2),
                "An arena's result must survive a later arrival of an old running snapshot");
        }
        Check(ArenaCatchUpOrder.IsStaleWave(BattleSceneStatus.Running, 2, BattleSceneStatus.Running, 1),
            "An older wave snapshot must not restore its enemy count");
        Check(!ArenaCatchUpOrder.IsStaleWave(BattleSceneStatus.Running, 2, BattleSceneStatus.Running, 2) &&
              !ArenaCatchUpOrder.StartsNewWave(2, 2) && ArenaCatchUpOrder.StartsNewWave(2, 3),
            "Same-wave enemy counts can change, but only a later wave starts");
    }

    private static void CheckDelayedArenaCallbacks() {
        const int waveAtDeath = 3;
        const int startedWave = 4;
        var living = new HashSet<string> { "big enemy" };
        var progress = new ArenaWaveProgress<string, string>(living.Contains);
        progress.AddCreature("big enemy");
        progress.AddMachine("spikes", waveAtDeath);
        living.Remove("big enemy");
        living.Add("survivor");
        progress.AddCreature("survivor");
        progress.AddCreature("survivor");
        progress.AddMachine("current machine", startedWave);

        Check(progress.IsStaleWaveEnd("spikes", startedWave),
            "A previous wave's machine must not skip the survivor or win the final wave");
        Check(!progress.IsStaleWaveEnd("current machine", startedWave) &&
              !progress.IsStaleWaveEnd("unknown machine", startedWave),
            "Only a machine known to belong to an earlier wave is stale");

        living.Remove("survivor");
        Check(!progress.IsStaleWaveEnd("spikes", startedWave),
            "The old spikes may deliver the last blow and end the cleared wave");
    }

    private static void CheckBoss() {
        const string boss = "phase boss";
        var phase = new BossPhaseHealth<string>();
        var lastHit = new CreatureBlow(1, 21);
        var other = new CreatureBlow(2, 21);

        Check(!phase.ReportEmpty(boss, 2, lastHit), "A zero-health notice waits for its replay");
        phase.ReportReplay(boss, 0, other);
        Check(!phase.ConsumeAtZero(boss, 0), "Another player's same strike number cannot trigger the phase");
        phase.ReportReplay(boss, 0, lastHit);
        Check(!phase.ConsumeAtZero(boss, 1) && phase.ConsumeAtZero(boss, 0) && !phase.ConsumeAtZero(boss, 0),
            "The matching zero-health compare consumes the phase permission once");

        phase.Clear();
        phase.ReportReplay(boss, 0, lastHit);
        Check(phase.ReportEmpty(boss, 0, lastHit) && phase.IsEmptyAsTold(boss, 0),
            "A last hit already replayed needs no second replay");
        Check(phase.ForgetIfHealed(boss, 50, out _) && !phase.ConsumeAtZero(boss, 0),
            "The next phase's restored health discards the old permission");

        phase.Clear();
        phase.ReportEmpty(boss, 2, lastHit);
        phase.ReportReplay(boss, 0, lastHit with { Number = 22 });
        Check(!phase.ConsumeAtZero(boss, 0), "A newer replay cannot apply a missing older hit's notification");
    }

    private static void Check(bool condition, string message) {
        if (!condition) {
            throw new InvalidOperationException(message);
        }
    }
}
