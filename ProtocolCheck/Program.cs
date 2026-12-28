using ProtocolCheck.Explore;
using ProtocolCheck.Models;

namespace ProtocolCheck;

/// <summary>
/// Runs models of SSMP's co-op flows through every order of events and prints what goes wrong.
/// <code>
/// dotnet run -c Release --project ProtocolCheck                    every model of the code as it is
/// dotnet run -c Release --project ProtocolCheck -- --regressions   every deterministic regression
/// dotnet run -c Release --project ProtocolCheck -- save            the models whose name has "save" in it
/// dotnet run -c Release --project ProtocolCheck -- --no-traces     only the summaries
/// dotnet run -c Release --project ProtocolCheck -- --limit 500000  at most this many states per model
/// dotnet run -c Release --project ProtocolCheck -- --deep          also the models too large to finish
/// dotnet run -c Release --project ProtocolCheck -- --before-fixes  also the code before its fixes, to see the finds
/// dotnet run -c Release --project ProtocolCheck -- --walk 20000    random walks instead, also of the models too
///                                                                 large to finish (--steps 400, --seed 1 by default)
/// </code>
/// </summary>
internal static class Program {
    private static readonly (string Option, Action Run)[] RegressionChecks = [
        ("--cloak-colours", CloakColourCheck.Run),
        ("--release-feed", ReleaseFeedCheck.Run),
        ("--version-mismatch", VersionMismatchChecks.Run),
        ("--mod-updates", ModUpdatesCheck.Run),
        ("--room-rejoin", RoomRejoinCheck.Run),
        ("--bay-encounters", BayEncounterCheck.Run),
        ("--fishing", FishingCatchCheck.Run),
        ("--steel-soul-decision", SteelSoulDecisionCheck.Run),
        ("--steel-rescue-team", SteelRescueTeamCheck.Run),
        ("--rescue-view", RescueViewCheck.Run),
        ("--coop-settings", CoopSettingsCheck.Run),
        ("--coop-aid", CoopAidCheck.Run),
        ("--coop-bounce", CoopBounceChecks.Run),
        ("--shared-guard", SharedGuardCheck.Run),
        ("--perfect-parry", PerfectParryCheck.Run),
        ("--carry", CarrySessionCheck.Run),
        ("--cocoon-crawl", CocoonCrawlCheck.Run),
        ("--cocoon-rebirth", CocoonRebirthCheck.Run),
        ("--needle-clash", NeedleClashCheck.Run),
        ("--cross-silk", CrossSilkCheck.Run),
        ("--silk-combo", SilkComboCheck.Run),
        ("--twin-cocoon", TwinCocoonCheck.Run),
        ("--silk-link-fx", SilkLinkTimingCheck.Run),
        ("--silk-snare", SilkSnareCheck.Run),
        ("--tether-session", TetherSessionCheck.Run),
        ("--tether-path", TetherPathCheck.Run),
        ("--tether-motion", TetherMotionCheck.Run),
        ("--teammate-vitals", TeammateVitalsCheck.Run),
        ("--host-sync", HostSyncCheck.Run),
        ("--encounter-dps", EncounterDpsCheck.Run),
        ("--boss-wish-drops", BossWishDropCheck.Run),
        ("--wish-board", WishBoardCheck.Run),
        ("--bay-world", BayWorldCheck.Run),
        ("--slot-continuation", SlotContinuationCheck.Run),
        ("--quick-save-store", QuickSaveStoreCheck.Run),
        ("--bug-report", BugReportCheck.Run),
        ("--session-log", SessionLogCheck.Run),
        ("--combat-survey", CombatSurveyCheck.Run),
        ("--combat-survey-waits", CombatSurveyWaitCheck.Run),
        ("--needle-navigation", NeedleNavigationCheck.Run),
        ("--room-picks", RoomHazardCastCheck.Run),
        ("--shellwood-ambush", ShellwoodAmbushCheck.Run),
        ("--quick-save-session", QuickSaveSessionCheck.Run),
        ("--rematch-session", RematchSessionCheck.Run),
        ("--rematch-scores", RematchScoresCheck.Run),
        ("--rosary-gifts", RosaryGiftCheck.Run),
        ("--needle-layout", NeedleLayoutCheck.Run),
        ("--scene-reentry", SceneReentryCheck.Run),
        ("--scene-handoff", CoopEventOrderCheck.RunSceneHandoff),
        ("--mechanism-holds", MechanismHoldsCheck.Run),
        ("--udp-framing", UdpFramingCheck.Run),
        ("--stun-discovery", StunEndpointDiscoveryCheck.Run),
        ("--steam-receive-poll", SteamReceivePollCheck.Run),
        ("--steam-direct-health", SteamDirectHealthCheck.Run),
        ("--steam-direct-protocol", SteamDirectProtocolCheck.Run),
        ("--steam-direct-candidates", SteamDirectCandidatesCheck.Run),
        ("--room-clocks", RoomClockCheck.Run),
        ("--steam-direct-punch", SteamDirectPunchCheck.Run),
        ("--steam-direct-retry", SteamDirectRetryCheck.Run),
        ("--udp-ack-window", ReceivedSequenceWindowCheck.Run),
        ("--sequence-history", SequenceHistoryCheck.Run),
        ("--retransmit-timing", RetransmitTimingCheck.Run),
        ("--send-pacer", SendPacerCheck.Run),
        ("--direct-scheduling", CoopEventOrderCheck.RunDirectScheduling),
        ("--coop-event-order", CoopEventOrderCheck.Run),
        ("--fsm-roll-counts", FsmRollCountsCheck.Run),
        ("--delayed-spawn", DelayedSpawnCheck.Run),
        ("--creature-blow-order", CreatureBlowOrderCheck.Run),
        ("--creature-lifecycle", CreatureLifecycleCheck.Run),
        ("--creature-first-display", CreatureFirstDisplayCheck.Run),
        ("--patrol-snapshot", PatrolSnapshotCheck.Run),
        ("--creature-recovery", CreatureRecoveryCheck.Run),
        ("--rescue-cocoon", RescueCocoonCheck.Run),
        ("--machine-keys", MachineKeyCheck.Run),
        ("--creature-replay-snapshot", CreatureReplaySnapshotCheck.Run),
        ("--room-choices", RoomChoiceCheck.Run),
        ("--creature-motion", CreatureMotionCheck.Run),
        ("--coral-hazards", CoralHazardCheck.Run),
        ("--creature-step-targets", CreatureStepTargetCheck.Run),
        ("--boss-party", CoopEventOrderCheck.RunBossParty),
        ("--encounter-catchup", EncounterCatchUpCheck.Run),
        ("--combat-health-baseline", CombatHealthBaselineCheck.Run),
        ("--first-hit-source", FirstHitSourceCheck.Run),
        ("--dialogue-tink", DialogueTinkCheck.Run),
        ("--wound-targeting", WoundTargetingCheck.Run),
        ("--teammate-effects", TeammateEffectsCheck.Run),
        ("--player-relay", PlayerRelayCheck.Run),
        ("--position-sync", PositionSyncCheck.Run),
        ("--room-pause", CoopEventOrderCheck.RunRoomPause),
        ("--hitstop-debt", CreatureHitstopCheck.Run),
        ("--enemy-drop-settings", EnemyDropSettingsCheck.Run),
        ("--enemy-drop-amounts", EnemyDropAmountsCheck.Run),
    ];

    private static int Main(string[] args) {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => {
            Console.Error.WriteLine(e.ExceptionObject);
            Environment.Exit(1);
        };

        if (args.Contains("--regressions")) {
            foreach (var (_, run) in RegressionChecks) {
                run();
            }
            return 0;
        }

        foreach (var (option, run) in RegressionChecks) {
            if (args.Contains(option)) {
                run();
                return 0;
            }
        }

        var traces = !args.Contains("--no-traces");
        var deep = args.Contains("--deep");
        var beforeFixes = args.Contains("--before-fixes");
        var limit = 5_000_000;
        var walks = 0;
        var steps = 400;
        var seed = 1;
        var names = new List<string>();
        for (var i = 0; i < args.Length; i++) {
            if (args[i] == "--limit" && i + 1 < args.Length) {
                limit = int.Parse(args[++i]);
            } else if (args[i] == "--walk" && i + 1 < args.Length) {
                walks = int.Parse(args[++i]);
            } else if (args[i] == "--steps" && i + 1 < args.Length) {
                steps = int.Parse(args[++i]);
            } else if (args[i] == "--seed" && i + 1 < args.Length) {
                seed = int.Parse(args[++i]);
            } else if (!args[i].StartsWith("--")) {
                names.Add(args[i]);
            }
        }

        var found = 0;
        foreach (var run in Runs(deep || walks > 0, beforeFixes)) {
            if (names.Count > 0 && !names.Any(name => run.Name.Contains(name, StringComparison.OrdinalIgnoreCase))) {
                continue;
            }

            found += walks > 0 ? run.Walk(walks, steps, seed, traces) : run.Execute(limit, traces);
            Console.WriteLine();
        }

        return found > 0 ? 1 : 0;
    }

    private static IEnumerable<IRun> Runs(bool deep, bool beforeFixes) {
        yield return new Run<SaveCheck.World>(new SaveCheck(2, 0));
        yield return new Run<SaveCheck.World>(new SaveCheck(2, 1));
        // Three players reach far more orders, so their world progress goes in one part and time passes only once
        // every message arrived
        yield return new Run<SaveCheck.World>(new SaveCheck(3, 0, 0, 1));
        yield return new Run<SaveCheck.World>(new SaveCheck(3, 1, 0, 1));
        if (deep) {
            // Over 12 million states and not done; a run cut short only reports what it could finish. Three players
            // with time passing while two messages are on their way passed 20 million states without an end.
            yield return new Run<SaveCheck.World>(new SaveCheck(2, 2));
            yield return new Run<SaveCheck.World>(new SaveCheck(3, 0, 2, 1));
            yield return new Run<SaveCheck.World>(new SaveCheck(3, 2));
        }

        yield return new Run<SceneHost.World>(new SceneHost(1));
        if (beforeFixes) {
            yield return new Run<SceneHost.World>(new SceneHost(1, sceneStamped: false));
        }
    }

    private interface IRun {
        string Name { get; }

        int Execute(int limit, bool traces);

        int Walk(int walks, int steps, int seed, bool traces);
    }

    private sealed class Run<T>(Model<T> model) : IRun where T : Rec {
        public string Name => model.Name;

        public int Execute(int limit, bool traces) {
            var result = Search.Run(model, limit, line => Console.Error.WriteLine("  " + line));
            Search.Report(model, result, Console.Out, traces);
            return result.Findings.Count;
        }

        public int Walk(int walks, int steps, int seed, bool traces) {
            var result = Search.Walk(model, walks, steps, seed, line => Console.Error.WriteLine("  " + line));
            Search.Report(model, result, Console.Out, traces, walked: true);
            return result.Findings.Count;
        }
    }
}
