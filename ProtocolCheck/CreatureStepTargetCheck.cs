extern alias production;

using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using FsmReader = SSMP.Game.Client.Entity.Action.FsmReader;
using FsmRollCounts = production::SSMP.Game.Client.Save.FsmRollCounts;
using SharedDice = production::SSMP.Game.Client.Save.SharedDice;
using ThrownThings = production::SSMP.Game.Client.Save.ThrownThings;

namespace ProtocolCheck;

internal static class CreatureStepTargetCheck {
    private sealed class Find(string output, bool byPlayer = true) : FsmStateAction {
        public FsmGameObject storeObject = new(output);
        public bool ByPlayer => byPlayer;
    }

    private sealed class ArrayGet(string output) : FsmStateAction {
        public FsmVar storeValue = new(output);
    }

    private static SetGameObject Copy(string destination, string source) => new() {
        variable = new FsmGameObject(destination),
        gameObject = new FsmGameObject(source)
    };

    private sealed class RangePick(string output, bool byPlayer) : FsmStateAction {
        public FsmGameObject StoreObject = new(output);
        public FsmGameObject ExcludedObject = new("Hero Ring");
        public bool ByPlayer => byPlayer;
    }

    private sealed class AimAt(string target) : FsmStateAction {
        public FsmGameObject target = new(target);
    }

    private static bool LooksAtPlayer(FsmStateAction action) => action is Find { ByPlayer: true };

    private static bool PicksByPlayer(FsmStateAction action) => action is RangePick { ByPlayer: true };

    public static void Run() {
        CheckRoomActions();
        CheckPickedRing();
        CheckTimeLimits();
        CheckSnapshotEntry();
        CheckRandomLimits();
        var pick = new FsmState("Pick",
            Copy("Too early", "Nearest"), new Find("Nearest"), Copy("Platform", "Nearest"), Copy("Floor", "Platform"),
            Copy("Explicit", "Floor"), Copy("Reused", "Floor"), new Find("Reused", byPlayer: false),
            Copy("Replaced", "Floor"), Copy("Replaced", "Unrelated"), new Find("Disabled") { Enabled = false }
        );
        var disabledCopy = Copy("Floor", "Other");
        disabledCopy.Enabled = false;
        var slam = new FsmState("Slam", new Find("Nearest"), Copy("Explicit", "Other"), new ArrayGet("Platform"),
            disabledCopy);
        var fsm = new Fsm { PreviousActiveState = pick, ActiveState = slam };
        var hostFields = ToldValues.PlayerTargetsIn(pick, LooksAtPlayer);
        Expect(hostFields.SetEquals(["Nearest", "Platform", "Floor", "Explicit"]), "Incorrect outgoing target fields");
        var lateFields = ToldValues.InheritedTargetsAt(fsm, "Pick", "Slam", true, LooksAtPlayer, PicksByPlayer);
        Expect(lateFields != null && lateFields.SetEquals(["Floor"]), "Only the inherited floor should be corrected");

        var history = new CreatureStepHistory<string>();
        var guestFloor = 2;
        var entered = new List<string> { "Slam" };
        var local = new List<(string State, int Rolls)> { ("Slam", 1) };
        Receive(10, 1, 3);
        Expect(guestFloor == 3 && entered.Count == 1, "Correct the current slam without starting it again");

        entered.Add("Recover");
        entered.Add("Slam");
        local.AddRange([("Recover", 1), ("Slam", 2)]);
        guestFloor = 4;
        Receive(10, 1, 3);
        Receive(9, 1, 1);
        Expect(guestFloor == 4 && local.Count == 2 && entered.Count == 3, "An old step consumed a later slam");
        Receive(12, 2, 5);
        Receive(11, 1, 1);
        Expect(guestFloor == 5 && local.Count == 0 && entered.Count == 3, "Each slam must run once");

        Expect(ToldValues.InheritedTargetsAt(fsm, "Pick", "Slam", false, LooksAtPlayer, PicksByPlayer) == null,
            "An older local occurrence of the same state must leave the current choice alone");
        Expect(ToldValues.InheritedTargetsAt(fsm, "Pick", "Recover", true, LooksAtPlayer, PicksByPlayer) == null,
            "An advanced FSM must keep its own choice");
        Expect(ToldValues.InheritedTargetsAt(fsm, "Recover", "Slam", true, LooksAtPlayer, PicksByPlayer) == null,
            "A step out of a different state must not supply inherited fields");
        CheckHistory();
        Console.WriteLine("Creature step targets passed: randomized cooldowns, deadlines, inherited floor, " +
                          "picked ring, local reselection, repeated slams and ordering.");

        void Receive(int number, int rolls, int hostFloor) {
            if (!history.TryRecord("host", "arena", "boss", "control", number, "Slam", number, out _)) {
                return;
            }

            var index = CreatureStepOrder.FindLocalStep(local, "Slam", s => s.State, s => s.Rolls == rolls, _ => false);
            if (index < 0) {
                entered.Add("Slam");
                return;
            }

            var inherited = ToldValues.InheritedTargetsAt(
                fsm, "Pick", "Slam", index == local.Count - 1, LooksAtPlayer, PicksByPlayer
            );
            local.RemoveRange(0, index + 1);
            if (inherited?.Contains("Floor") == true) {
                guestFloor = hostFloor;
            }
        }
    }

    private static void CheckTimeLimits() {
        const string attack = "Attack Cooldown Time", retreat = "Next Run Back Time", alert = "Aggro Timer";
        var actions = new FsmState("Alert",
            new TimeLimitSet(new("Limit"), new("Delay")),
            new TimeLimitSetV2(new(attack), new("Time Delay")),
            new TimeLimitSetRandom(new(retreat), new("Min"), new("Max")),
            new TimeLimitCheck(new("Check Only")), new TimeLimitCheckV2(new(alert)),
            new TimeLimitSet(new("Disabled"), new("Delay")) { Enabled = false },
            new TimeLimitCheck(new("Constant", false)), new TimeLimitRandomBool(), new OtherTimer(new("Other")));
        var template = new FsmState("Template", new TimeLimitCheck(new("Later"))) {
            IsInitialized = false, ActionsLoaded = false
        };
        var fsm = new Fsm { States = [actions, template] };
        Expect(!TimeLimit.UsesClock(fsm, attack), "An uninitialized FSM must be left alone.");
        fsm.Initialized = true;
        Expect(!TimeLimit.UsesClock(fsm, "Later"), "Do not force a template to load.");
        template.IsInitialized = template.ActionsLoaded = true;
        foreach (var name in new[] { attack, retreat, alert, "Limit", "Check Only", "Later" }) {
            Expect(TimeLimit.UsesClock(fsm, name), $"Missing deadline {name}.");
        }
        foreach (var name in new[] { "Delay", "Time Delay", "Min", "Max", "Disabled", "Constant", "Other",
                     "In Alert Range", "Can Attack", "Random Bool" }) {
            Expect(!TimeLimit.UsesClock(fsm, name), $"Unexpected deadline {name}.");
        }
        Expect(!TimeLimit.UsesClock(new Fsm { Initialized = true, States = [new FsmState("Idle")] }, alert),
            "Variable names are local to one machine.");
        Expect(TimeLimit.Capture(401f, 400f).At(10f) == 11f && TimeLimit.Capture(13f, 10f).At(400f) == 403f,
            "Preserve the delay across both clock offsets.");
        Expect(TimeLimit.Capture(39f, 40f).At(5f) == 0f && TimeLimit.Capture(0f, 400f).At(5f) == 0f,
            "Expired and unset deadlines must stay expired even on the preceding physics tick.");
    }

    private static void CheckSnapshotEntry() {
        const string retreat = "Next Run Back Time", attack = "Attack Cooldown Time";
        var check = new TimeLimitCheck(new(retreat));
        var set = new TimeLimitSetRandom(new(retreat), new("Min"), new("Max"));
        var waitRandom = new FsmStateAction();
        var runBack = new FsmState("Run Back", check, set, waitRandom);
        var end = new TimeLimitSetV2(new(attack), new("Time Delay"));
        var attackEnd = new FsmState("Attack End", end);
        var running = EnterRunBack(TimeLimit.Capture(102, 100).At(10), [retreat]);
        var expired = EnterRunBack(TimeLimit.Capture(99, 100).At(10), [retreat]);
        var deadline = TimeLimit.Capture(100.75f, 100).At(10);
        using (TimeLimit.BeforeEntry(attackEnd, new HashSet<string> { attack })) {
            if (end.Enabled) deadline = 11;
        }
        Expect(running == ("Run Back", 12f, 0, 1) && expired == ("Run Back", 0f, 0, 1) && deadline == 10.75f,
            $"Snapshot must keep the completed entry: active={running}, expired={expired}, Attack End={deadline}.");
        Expect(end.Enabled && EnterRunBack(12, null) == ("Pause", 12f, 0, 0) &&
               EnterRunBack(0, [attack]) == ("Run Back", 13f, 1, 1),
            "A normal entry or unrelated deadline must preserve FINISHED and the original draws.");

        var watch = new TimeLimitCheck(new(retreat)) { EveryFrame = true };
        var alert = new TimeLimitSetV2(new(attack), new("Delay")) { EveryFrame = true };
        var compare = new TimeLimitCheckV2(new(attack)) { EveryFrame = true };
        var disabled = new TimeLimitSet(new(attack), new("Delay")) { Enabled = false };
        var after = new TimeLimitCheck(new(retreat));
        var mixed = new FsmState("Alert", watch, set, after, alert, compare, disabled);
        HashSet<string> limits = [attack, retreat];
        try {
            using var skipped = TimeLimit.BeforeEntry(mixed, limits);
            Expect(!set.Enabled && watch.Enabled && after.Enabled && alert.Enabled && compare.Enabled,
                "Keep per-frame actions and a check after its setter.");
            throw new OperationCanceledException();
        } catch (OperationCanceledException) {
            Expect(set.Enabled && !disabled.Enabled, "An aborted entry must restore only actions it skipped.");
        }
        runBack.IsSequence = true;
        Expect(EnterRunBack(12, limits).State == "Pause", "A sequence may have actions still outstanding.");
        runBack.ActionsLoaded = false;
        Expect(TimeLimit.BeforeEntry(runBack, limits) == null, "Never load a dormant state.");

        (string State, float Deadline, int Cooldowns, int Waits) EnterRunBack(float until, HashSet<string>? restored) {
            using var skipped = TimeLimit.BeforeEntry(runBack, restored);
            if (check.Enabled && until > 10f) return ("Pause", until, 0, 0);
            return ("Run Back", set.Enabled ? 13f : until, set.Enabled ? 1 : 0, waitRandom.Enabled ? 1 : 0);
        }
    }

    private static void CheckRandomLimits() {
        const string retreat = "Next Run Back Time", owner = "Stick Insect", scene = "Shellwood_15/Stick Insect";
        var check = new TimeLimitCheck(new(retreat));
        var set = new TimeLimitSetRandom(new(retreat), new("Min"), new("Max"));
        var wait = new FsmStateAction();
        var state = new FsmState("Run Back", new(), check, set, new(), new(), new(), new(), new(), new(), wait);
        var slot = TimeLimit.RandomSlot("Attack", state);
        Expect(TimeLimit.RandomEntry(null) == null && TimeLimit.RandomEntry(typeof(TimeLimitRandomBool)) == null &&
               TimeLimit.RandomEntry(set.GetType())?.Name == "OnEnter" && slot == 2,
            "Hook the available setter only and identify its actual slot.");
        var timer = SharedDice.Identify(owner, "Attack", state.Name, slot);
        var pause = SharedDice.Identify(owner, "Attack", state.Name, 9);
        var sibling = SharedDice.Identify(owner, "Control", state.Name, 2);
        HashSet<int> attack = [timer, pause];
        var host = new Dictionary<int, int> { [timer] = 2, [pause] = 4, [sibling] = 3 };
        var entry = FsmRollCounts.Encode(host);
        var hostDelay = Draw(host, timer);
        var hostWait = Draw(host, pause);
        var now = FsmRollCounts.Encode(host);
        var snapshot = new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.OwnCreature, PartCount = 9, StateName = state.Name,
            Amounts = FsmRollCounts.AtStateEntry(attack, entry, now),
            WishValues = SharedDice.CountsAhead(now, entry)
        };
        var packet = new Packet();
        snapshot.WriteData(packet);
        var incoming = new CoopSaveUpdate(new Packet(packet.ToArray()));
        var guest = new Dictionary<int, int> { [sibling] = 7 };
        HashSet<string> limits = [retreat];
        var skipped = TimeLimit.RandomSlot("Attack", state, limits);
        FsmRollCounts.RestoreSnapshot(guest, [sibling], null, incoming.Amounts, incoming.WishValues,
            SharedDice.Identify(owner, "Attack", state.Name, skipped));
        using (TimeLimit.BeforeEntry(state, limits)) {
            Expect(!check.Enabled && !set.Enabled && wait.Enabled && Draw(guest, pause) == hostWait,
                "The adjacent WaitRandom must replay the host's entry roll.");
        }
        Expect(guest[timer] == host[timer] && guest[pause] == host[pause] && guest[sibling] == 7,
            $"Joined Run Back counts differ: cooldown {guest[timer]}/{host[timer]}, wait {guest[pause]}/{host[pause]}.");
        Expect(FsmRollCounts.SameOwned(attack, entry, incoming.Amounts) &&
               SharedDice.CountsAhead(incoming.Amounts, entry).Count == 0,
            "Match the original entry without adding the same rolls again on an own-way step.");
        FsmRollCounts.RestoreSnapshot(guest, [sibling], attack, incoming.Amounts, incoming.WishValues);
        Expect(guest[timer] == 3 && guest[pause] == 5, "Matching a locally played entry must preserve both draws.");
        for (var i = 0; i < 2; i++) {
            FsmRollCounts.RestoreSnapshot(guest, [sibling], null, incoming.Amounts, incoming.WishValues);
            Expect(guest[timer] == 3 && guest[pause] == 5 && guest[sibling] == 7,
                "Staying in Run Back must restore both draws once, even without a local step.");
        }
        var promoted = FsmRollCounts.Encode(guest);
        var failures = new List<string>();
        foreach (var (cooldown, waits) in new[] { (4, 6), (1, 2) }) {
            var local = FsmRollCounts.Encode(new() { [timer] = cooldown, [pause] = waits });
            Expect(!FsmRollCounts.SameOwned(attack, local, incoming.Amounts), "Expected a different local occurrence.");
            Dictionary<FsmState, TimeLimit.RollEntry>? entries = new() { [state] = new(local, FromSnapshot: false) };
            Expect(TimeLimit.RestoreEntry("Attack", state, null, incoming.Amounts, ref entries) == 2,
                "Staying in a different occurrence must adopt the host's entry.");
            var relayed = FsmRollCounts.AtStateEntry(attack, entries![state].ForSnapshot(local), promoted);
            var changes = SharedDice.CountsAhead(promoted, relayed);
            var watching = new Dictionary<int, int> { [sibling] = 11 };
            FsmRollCounts.RestoreSnapshot(watching, [sibling], null, relayed, changes);
            if (watching[timer] != 3 || watching[pause] != 5) {
                failures.Add($"local {cooldown}/{waits} -> staying {watching[timer]}/{watching[pause]}");
            }
            FsmRollCounts.RestoreSnapshot(watching, [sibling], null, relayed, changes, timer);
            int waitSeed;
            using (TimeLimit.BeforeEntry(state, limits)) {
                Expect(!set.Enabled && wait.Enabled, "Only WaitRandom replays on forced entry.");
                waitSeed = Draw(watching, pause);
            }
            if (!changes.SequenceEqual(incoming.WishValues) || !FsmRollCounts.SameOwned(attack, relayed, entry) ||
                watching[timer] != 3 || watching[pause] != 5 || waitSeed != hostWait ||
                FsmRollCounts.Decode(relayed)[sibling] != 7 || watching[sibling] != 11) {
                failures.Add($"local {cooldown}/{waits} -> observer {watching[timer]}/{watching[pause]}");
            }
            Expect(TimeLimit.RestoreEntry("Attack", state, new HashSet<string>(), incoming.Amounts, ref entries) == -1 &&
                   entries?.ContainsKey(state) == false, "An unrestored limit must not reuse the previous entry.");
            Expect(TimeLimit.RestoreEntry("Attack", state, limits, [], ref entries) == 2 &&
                   entries![state].ForSnapshot(local).Count == 0,
                "A fresh entry can have zero prior rolls.");
            var nextEntry = new TimeLimit.RollEntry(promoted, FromSnapshot: false);
            Expect(nextEntry.ForSnapshot(local) == local && nextEntry.ForSnapshot(null) == promoted,
                "The next ordinary entry must honor its current local step, including later corrections.");
        }
        Expect(failures.Count == 0, "Promoted Run Back must relay 2/4 -> 3/5: " + string.Join(", ", failures));
        var next = Draw(guest, timer);
        Expect(next == Draw(host, timer) && hostDelay != next,
            "The next ordinary entry must use the same new cooldown seed.");

        FsmRollCounts.ReplaceOwned(guest, attack, entry);
        using (TimeLimit.BeforeEntry(state, null)) {
            Expect(check.Enabled && set.Enabled && Draw(guest, timer) == hostDelay && Draw(guest, pause) == hostWait,
                "An ordinary step must replay both actual draws from the entry counts.");
        }
        FsmRollCounts.RestoreSnapshot(guest, [sibling], null, entry, SharedDice.CountsAhead(entry, entry), timer);
        Expect(guest[timer] == 2 && guest[pause] == 4,
            "A rejected retreat must not consume an unused cooldown or wait.");
        var idle = new FsmState("Battle Idle", new(), new(), new(), new(), new(), new(), new(), new(),
            new TimeLimitSetRandom(new("Next Attack Time"), new("Min"), new("Max")));
        Expect(TimeLimit.RandomSlot("Attack", idle) == 8 && TimeLimit.RandomSlot("Attack", idle, limits) == -1 &&
               TimeLimit.RandomSlot("Control", state) == -1 && TimeLimit.RandomSlot("Attack", null) == -1,
            "Distinguish the pilgrim's cooldown, unrelated variables and sibling machines.");
        var attackTime = SharedDice.Identify("Song Pilgrim 03", "Attack", idle.Name, 8);
        const string pilgrim = "Song_01/Song Pilgrim 03";
        host.Clear();
        guest.Clear();
        var first = Draw(host, attackTime, pilgrim);
        FsmRollCounts.RestoreSnapshot(guest, [], null, [], SharedDice.CountsAhead(FsmRollCounts.Encode(host), []),
            attackTime);
        Expect(guest[attackTime] == 1 && Draw(guest, attackTime, pilgrim) == Draw(host, attackTime, pilgrim) &&
               first == ThrownThings.Seed(pilgrim, attackTime, 0),
            "An empty entry still needs the pilgrim's first completed draw.");
        state.IsSequence = true;
        Expect(TimeLimit.RandomSlot("Attack", state) == -1, "Leave sequential states to the game.");
        state.IsSequence = false;
        set.Enabled = false;
        Expect(TimeLimit.RandomSlot("Attack", state) == -1, "Disabled actions never roll.");
        state.ActionsLoaded = false;
        Expect(TimeLimit.RandomSlot("Attack", state) == -1, "Do not load a dormant template.");

        static int Draw(Dictionary<int, int> times, int key, string name = scene) =>
            ThrownThings.Seed(name, key, FsmRollCounts.NextRoll(times, key));
    }

    private static void CheckPickedRing() {
        var getRing = new FsmState("Get Ring", new RangePick("Target Ring", byPlayer: true));
        var emergency = new FsmState("Get Emergency RIng", new RangePick("Target Ring", byPlayer: false));
        var angle = new FsmState("Hook Throw Angle", new AimAt("Target Ring"), new AimAt("Hero"));
        var antic = new FsmState("Hook Throw Antic", Copy("Hook Follow Point Crt", "Hook Follow Point"));
        var disabled = new FsmState("Disabled", new AimAt("Target Ring") { Enabled = false });
        var pirate = new Fsm {
            States = [getRing, emergency, angle, antic, disabled], PreviousActiveState = angle, ActiveState = antic
        };
        Expect(ToldValues.PlayerPicksUsedIn(pirate, angle, PicksByPlayer).SetEquals(["Target Ring"]),
            "The step into the throw, which the others wait for, must tell the scene host's ring.");
        Expect(ToldValues.PlayerPicksUsedIn(pirate, emergency, PicksByPlayer).SetEquals(["Target Ring"]),
            "The nearest ring to the pirate itself goes into the same variable and must be told as well.");
        Expect(ToldValues.PlayerPicksUsedIn(pirate, antic, PicksByPlayer).Count == 0 &&
               ToldValues.PlayerPicksUsedIn(pirate, disabled, PicksByPlayer).Count == 0,
            "A state that does not use the ring has nothing to tell.");
        var inherited = ToldValues.InheritedTargetsAt(
            pirate, "Hook Throw Angle", "Hook Throw Antic", true, LooksAtPlayer, PicksByPlayer
        );
        Expect(inherited?.SetEquals(["Target Ring"]) == true, "A throw already under way must swing to the told ring.");

        var look = new FsmState("Scut", new AimAt("Target Rosary"));
        var thief = new Fsm { States = [new FsmState("Scuttle?", new RangePick("Target Rosary", byPlayer: false)), look] };
        Expect(ToldValues.PlayerPicksUsedIn(thief, look, PicksByPlayer).Count == 0,
            "What a creature picks by itself alone stays each game's own.");
    }

    private static void CheckRoomActions() {
        var look = new Find("Hero");
        var idle = new FsmState("Idle", look) { IsInitialized = false };
        var creature = new Fsm { Initialized = true, States = [idle] };
        Expect(!FsmReader.ReadyForMovement(creature), "Do not inspect a state before InitData binds it.");
        idle.IsInitialized = true;
        Expect(FsmReader.ReadyForMovement(creature), "A loaded state can supply the owner of an unbound action.");
        var hop = new FsmState("Coop Hop", new FsmStateAction { Enabled = false }, new FsmStateAction());
        creature.States = [idle, hop];
        Expect(FsmReader.ReadyForMovement(creature), "Disabled and not-yet-entered clones must not block Control.");
        idle.ActionsLoaded = false;
        Expect(!FsmReader.ReadyForMovement(creature), "Never force action loading at scene entry.");
        idle.ActionsLoaded = true;
        var waiting = new FsmState("Choose State", new SetFsmFloat("Control", "Height")) {
            IsInitialized = false, ActionsLoaded = false
        };
        creature.States = [idle, waiting];
        Expect(!FsmReader.ReadyForMovement(creature), "Do not read states during InitData.");

        var template = new FsmState("Template", new SetFsmInt("Control", "Index"),
            new FsmIntAdd("Control", "Count")) { IsInitialized = false };
        var writes = new Dictionary<string, HashSet<string>>();
        FsmReader.CollectVariableWrites(writes, new Fsm {
            States = [waiting, template, new FsmState("Start", new SetFsmBool("Control", "Start")),
                new FsmState("Empty") { IsInitialized = false }]
        });
        Expect(writes["Control"].SetEquals(["Start", "Height", "Index", "Count"]),
            "Keep dormant writers without loading the original.");
        Expect(!waiting.IsInitialized && !waiting.ActionsLoaded, "Scanning must leave templates untouched.");
        waiting.IsInitialized = waiting.ActionsLoaded = true;
        FsmReader.CollectVariableWrites(writes, creature);
        Expect(writes["Control"].Count == 4, "A later activation must preserve the same room variables.");
    }

    private static void CheckHistory() {
        var history = new CreatureStepHistory<string>();
        Expect(history.TryRecord("A", "room", "boss", "move", int.MaxValue, "Pick", 1f, out var first) && first == null,
            "First numbered step");
        Expect(history.TryRecord("A", "room", "boss", "move", int.MinValue, "Slam", 2f, out var previous) &&
               previous == ("Pick", 1f), "Wrapped step number and previous arrival");
        Expect(!history.TryRecord("A", "room", "boss", "move", int.MaxValue, "Pick", 3f, out _), "Stale wrapped step");
        Expect(history.TryRecord("B", "room", "boss", "move", 1, "Pick", 4f, out first) && first == null,
            "Independent scene host");
        Expect(history.TryRecord("A", "room", "boss", "aim", 1, "Pick", 4f, out first) && first == null,
            "Independent FSM");
        Expect(history.TryRecord("A", "room", "boss", "move", null, "Recover", 5f, out previous) &&
               previous == ("Slam", 2f), "Unnumbered legacy step");
        history.Clear();
        Expect(history.TryRecord("A", "room", "boss", "move", 1, "Pick", 6f, out first) && first == null,
            "New replay session");
    }

    private static void Expect(bool condition, string message) {
        if (!condition) {
            throw new InvalidOperationException(message);
        }
    }
}
