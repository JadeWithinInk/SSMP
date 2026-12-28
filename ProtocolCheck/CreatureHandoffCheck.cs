using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SSMP.Game.Client;
using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using SSMP.Networking.Packet.Data;
using UnityEngine;

namespace ProtocolCheck {
    internal static class CreatureHandoffCheck {
        internal static void Run() {
            var oldRole = OwnCreatures.SceneRole;
            try {
                CheckHolds();
                CheckNestedReset();
                CheckKeptSteps();
                CheckDelayedSilkLook();
                CheckDepartedTarget();
                CheckCatchProtection();
                CheckFinished();
                CheckRestart();
            } finally {
                OwnCreatures.SceneRole = oldRole;
            }
        }

        private static PlayMakerFSM Machine(string name) {
            var machine = new GameObject { TestName = name }.AddMachine("Control");
            machine.Fsm.ActiveState = new FsmState("Choose");
            return machine;
        }

        private static void CheckHolds() {
            var save = new CoopSave(1);
            var active = Machine("active");
            var paused = Machine("inactive");
            var switching = Machine("switching");
            var moved = Machine("moved");
            var replaced = Machine("replaced");
            var calls = new List<string>();
            foreach (var machine in new[] { active, paused, switching, moved, replaced }) {
                save.HoldForHost(machine.Fsm);
                machine.Fsm.Reenter = state => calls.Add(machine.gameObject.name + "/" + state);
            }
            paused.isActiveAndEnabled = false;
            switching.Fsm.IsSwitchingState = true;
            moved.Fsm.ActiveState = new FsmState("Leap");
            replaced.Fsm = new Fsm { FsmComponent = replaced, ActiveState = new FsmState("Choose") };
            save.ResumeHolds(null);
            save.ResumeHolds(false);
            Expect(calls.Count == 0, "An undecided player or observer resumed the host's work.");
            save.OnBecomeSceneHost();
            save.ResumeHolds(true);
            Expect(calls.SequenceEqual(["active/Choose"]), "Unexpected handoff entries: " + string.Join(", ", calls));
            Expect(save.HeldCount == 2, "Only temporary inactivity and a pending transition can postpone re-entry.");
            paused.isActiveAndEnabled = true;
            switching.Fsm.IsSwitchingState = false;
            switching.Fsm.ActiveState = new FsmState("Charge");
            save.ResumeHolds(true);
            save.ResumeHolds(true);
            Expect(calls.SequenceEqual(["active/Choose", "inactive/Choose"]) && save.HeldCount == 0,
                "A changed state must win and a resumed state must run once.");
            save.HoldForHost(active.Fsm);
            save.ResumeHolds(false, connected: false);
            Expect(calls.Count == 3 && save.HeldCount == 0, "Disconnect did not release the local FSM.");
        }

        private static void CheckNestedReset() {
            var save = new CoopSave(2);
            var calls = 0;
            foreach (var name in new[] { "first", "second" }) {
                var machine = Machine(name);
                save.HoldForHost(machine.Fsm);
                machine.Fsm.Reenter = _ => {
                    if (++calls == 1) save.OnBecomeSceneHost();
                };
            }
            save.ResumeHolds(true);
            Expect(calls == 1 && save.HeldCount == 1, "Old handoff continued through a nested assignment.");
            save.ResumeHolds(true);
            Expect(calls == 2 && save.HeldCount == 0, "Remaining FSM did not resume in the new assignment.");
        }

        private static void CheckKeptSteps() {
            var save = new CoopSave(3);
            var old = new CoopSave(1);
            var next = new CoopSave(2);
            var fsm = Machine("follower").Fsm;
            var stale = new CoopSaveUpdate { StateName = "Windup", FlagValues = [7] };
            var first = new CoopSaveUpdate { StateName = "Fire", FlagValues = [8] };
            var later = new CoopSaveUpdate { StateName = "Fire", FlagValues = [8] };
            save.KeepForTest(fsm, old, stale);
            save.KeepForTest(fsm, old, first);
            save.KeepForTest(fsm, next, later);
            Expect(save.ReachForTest(fsm, "Missing") == null && save.ReachForTest(fsm, "Fire") == first &&
                save.ReachForTest(fsm, "Fire") == later && save.ReachForTest(fsm, "Fire") == null,
                "A local entry consumed a different queued step.");
        }

        private static void CheckDelayedSilkLook() {
            var save = new CoopSave(3);
            var original = ThrownThings.FigureOf;
            var resolved = new List<ushort>();
            ThrownThings.FigureOf = (_, sender, _) => {
                resolved.Add(sender);
                return null;
            };
            try {
                var first = Machine("Handmaiden");
                var second = Machine("Handmaiden 2");
                var delayed = new CoopSaveUpdate { PlayerId = 2, Part = ThrownThings.ThrowersPlayer, StateName = "Spin End" };
                var other = new CoopSaveUpdate { PlayerId = 1, Part = 4, StateName = "Spin Antic", Sequence = 12 };
                save.Connect(new CoopSave(1));
                save.Connect(new CoopSave(2));
                save.Connect(new CoopSave(4));
                Expect(save.FollowSilkStep(second, other) == (4, 12UL), "A numbered look must follow the named leader.");
                var leader = save.FollowSilkStep(first, delayed);
                Expect(leader == (2, 0UL) && resolved.SequenceEqual([(ushort) 1, (ushort) 2]),
                    $"Delayed Spin End followed player {leader.Leader}, resolved by {string.Join(",", resolved)}.");
                var snapshot = new CoopSaveUpdate {
                    PlayerId = 1, Part = 4, PartCount = 9, StateName = "Spin Antic", Sequence = 6
                };
                Expect(save.FollowSilkStep(Machine("entry"), snapshot) == (1, 0UL),
                    "An entry snapshot's death count cannot be a move number.");
                save.SetLeft(2, true);
                Expect(!save.WouldFollow(Machine("left"), delayed),
                    "A deferred move waited again for a player who had left.");
                save.SetLeft(2, false);
                Expect(save.WouldFollow(Machine("returned"), delayed), "A current member could no longer lead a move.");
                save.LosePeer(new CoopSave(2));
                Expect(!save.WouldFollow(Machine("disconnected"), delayed),
                    "A move waited for a disconnected sender.");
            } finally {
                ThrownThings.FigureOf = original;
            }
        }

        private static void CheckDepartedTarget() {
            var original = ThrownThings.FigureOf;
            var hero = HeroController.instance;
            try {
                var save = new CoopSave(3);
                save.Connect(new CoopSave(1));
                var hits = new CoopHits();
                var local = new GameObject();
                var sender = new GameObject();
                var other = new GameObject();
                HeroController.instance = new HeroController(local);
                hits.RegisterFigure(1, sender);
                hits.RegisterFigure(4, other);
                ThrownThings.FigureOf = hits.ResolveTarget;
                var numbered = new CoopSaveUpdate {
                    PlayerId = 1, TargetId = 3, Part = 2, StateName = "Spin Antic", Sequence = 15
                };
                var gone = Machine("gone");
                save.WouldFollow(gone, numbered);
                save.SetLeft(1, true);
                var remote = Machine("remote");
                var follows = save.WouldFollow(remote, new CoopSaveUpdate {
                    PlayerId = 1, TargetId = 3, Part = 4, StateName = "Spin End"
                });
                Expect(!save.LeadsSilk(gone) && save.ShieldsLocal(gone) && !follows && save.ShieldsLocal(remote),
                    $"Departed target became local={save.LeadsSilk(gone)}, protected observer={save.ShieldsLocal(remote)}.");
                Expect(hits.ResolveTarget(2, 1, 3) == null && hits.ResolveTarget(3, 1, 3) == local &&
                    hits.ResolveTarget(0, 1, 0) == local && hits.ResolveTarget(4, 1, 3) == other &&
                    hits.ResolveTarget(ThrownThings.ThrowersPlayer, 1, 3) == sender &&
                    hits.ResolveTarget(ThrownThings.NoPlayer, 1, 3) == null, "An explicit recipient or target was misidentified.");
                save.SetLeft(1, false);
                save.Connect(new CoopSave(2));
                var loading = Machine("loading");
                Expect(save.WouldFollow(loading, numbered) && !save.LeadsSilk(loading) && save.ShieldsLocal(loading),
                    "A registered remote target without a figure must not be mistaken for the local player.");
                numbered.Part = 3;
                var own = Machine("own");
                save.WouldFollow(own, numbered);
                Expect(save.LeadsSilk(own), "The targeted local hero must still lead the numbered move.");
            } finally {
                HeroController.instance = hero;
                ThrownThings.FigureOf = original;
            }
        }

        private static void CheckCatchProtection() {
            var failures = new List<string>();
            var original = GamePatcher.TestTarget;
            var hero = HeroController.instance;
            try {
                foreach (var localCatch in new[] { false, true }) {
                    foreach (var missing in new[] { false, true }) {
                        var save = new CoopSave(3);
                        var root = Machine("Control").Fsm;
                        var child = Machine("Silk Suck").Fsm;
                        var take = new TakeSilk { Fsm = child };
                        var disabled = new TakeSilk { Fsm = child, Enabled = false };
                        var local = new GameObject();
                        var point = new AimAtPlayer(local) { Fsm = child };
                        var tick = new FsmState("Tick", new PlayerdataIntCompare(), take, disabled, point) { Fsm = child };
                        take.State = disabled.State = point.State = tick;
                        var range = new FsmState("Range In") { Fsm = child };
                        child.States = [range, tick];
                        var start = new FsmState("Spin 0", new TellOther(child, range)) { Fsm = root };
                        root.States = [start];
                        var remote = GamePatcher.TestTarget = new GameObject();
                        save.Protect(root, start);
                        save.EnterProtected(child, range);
                        Expect(!take.Enabled && point.Target == remote, "The linked FSM did not protect the observer.");
                        if (missing) GamePatcher.TestTarget = null;
                        save.PlaySilk(child, tick, new CoopSaveUpdate {
                            PlayerId = 1, TargetId = 3, Part = 2, StateName = "Tick", Sequence = 15
                        });
                        save.CatchesHere = localCatch;
                        save.CatchStart = localCatch ? tick : null;
                        save.EnterProtected(child, tick);
                        if (take.Enabled != localCatch || disabled.Enabled) {
                            failures.Add($"Tick enabled={take.Enabled}, lost target={missing}, local catch={localCatch}");
                        }
                        if (point.Target != (localCatch ? local : remote)) failures.Add("Wrong actor during Tick.");
                        save.EnterProtected(child, new FsmState("Exit"));
                        if (!take.Enabled || disabled.Enabled || !point.Enabled || point.Target != local) {
                            failures.Add($"Restoration lost original action values (lost={missing}, local={localCatch}).");
                        }
                    }
                }
                CheckLinkedExitOrder(false);
                CheckLinkedExitOrder(true);
                CheckBarnak(failures, missing: true);
                CheckBarnak(failures, missing: false);
                HeroController.instance = new HeroController(new GameObject());
                CheckGrabReplay(failures, "Farmer Scissors (1)", "Start Hero", "Snap Cancel", "Snap 3", "Snap 2");
                CheckGrabReplay(failures, "Farmer Scissors", "Pre Grab Check", "Resume Cut Through Open",
                    "Cut Through Open", "Cut Through");
                CheckGrabReplay(failures, "Clam Goomba", "Grab Start", "Grab Cancel", "Charge End", "Charge");
                CheckGrabReplay(failures, "Dustroach", "Grab Start", "Grab Cancel", "Attack Air Canceled");
                CheckGrabReplay(failures, "Dustroach Pollywog", "Grab Start", "Grab Cancel", "Falling");
                CheckGrabReplay(failures, "Swamp Shaman", "Grab Start", "Suck Fadeoff", "Suck End");
                CheckGrabReplay(failures, "Gloomfly", "Grab Start", "Grab Cancel", "Attack End");
                CheckComboReplay();
            } finally {
                HeroController.instance = hero;
                GamePatcher.TestTarget = original;
            }
            Expect(failures.Count == 0, string.Join(", ", failures));
        }

        private static void CheckBarnak(List<string> failures, bool missing) {
            var save = new CoopSave(1);
            var machine = Machine("Swamp Barnacle (4)");
            var fsm = machine.Fsm;
            var grab = new GrabTemplate { Fsm = fsm };
            var bite = new TakeChompDamage { Fsm = fsm };
            var disabled = new TakeChompDamage { Fsm = fsm, Enabled = false };
            var start = new FsmState("Grab Start", grab) { Fsm = fsm };
            var secondGrab = new GrabTemplate { Fsm = fsm };
            var swallow = new FsmState("Grab", secondGrab) { Fsm = fsm };
            var kill = new FsmState("Kill Hornet", bite, disabled) { Fsm = fsm };
            var beforeKill = new FsmState("Unmuffle Music? 2") {
                Fsm = fsm, Transitions = [new FsmTransition(kill.Name, "FINISHED") { ToFsmState = kill }]
            };
            grab.State = start;
            secondGrab.State = swallow;
            bite.State = disabled.State = kill;
            fsm.States = [start, swallow, beforeKill, kill];
            fsm.GlobalTransitions = [new FsmTransition(start.Name, "GRAB HERO")];
            save.CatchStart = start;
            GamePatcher.TestTarget = missing ? null : new GameObject();
            save.BeginRemoteGrab(fsm, start);
            save.EnterProtected(fsm, start);
            if (grab.Enabled || secondGrab.Enabled) {
                failures.Add($"Observer ran a grab template (missing={missing})");
            }
            fsm.ActiveState = beforeKill;
            GamePatcher.TestTarget = null;
            save.FinishRemoteGrab(fsm, kill);
            save.EnterProtected(fsm, kill);
            if (bite.Enabled || disabled.Enabled) {
                failures.Add($"Observer took final bite (missing={missing})");
            }
            fsm.ActiveState = kill;
            var idle = new FsmState("Idle");
            save.EnterProtected(fsm, idle);
            Expect(!save.ShieldsLocal(machine) && grab.Enabled && secondGrab.Enabled && bite.Enabled && !disabled.Enabled,
                "Barnak protection did not restore the original actions.");
            fsm.ActiveState = idle;
            save.EnterProtected(fsm, swallow, fromHost: true);
            Expect(!secondGrab.Enabled, "Replaying a swallow after escape must not grab the local player again.");
            fsm.ActiveState = swallow;
            save.EnterProtected(fsm, idle);
            fsm.ActiveState = idle;
            save.EnterProtected(fsm, kill, fromHost: true);
            Expect(!bite.Enabled, "A late join at the final bite damaged the observer.");
            fsm.ActiveState = kill;
            save.CatchesHere = true;
            save.EnterProtected(fsm, start);
            Expect(grab.Enabled && secondGrab.Enabled, "A real local grab must still run.");
            save.CatchesHere = false;
            fsm.ActiveState = beforeKill;
            save.EnterProtected(fsm, kill);
            Expect(bite.Enabled && !disabled.Enabled, "A local final bite must still run.");
        }

        private static void CheckGrabReplay(
            List<string> failures, string creature, string entry, string next, string exit, string? from = null
        ) {
            var local = HeroController.instance!.gameObject;
            foreach (var (fromHost, target) in new[] {
                (false, null), (false, local), (false, new GameObject()),
                (true, null), (true, local), (true, new GameObject())
            }) {
                var save = new CoopSave(1);
                var machine = Machine(creature);
                var fsm = machine.Fsm;
                var grab = new GrabTemplate { Fsm = fsm };
                var disabled = new GrabTemplate { Fsm = fsm, Enabled = false };
                var start = new FsmState(entry, grab, disabled) { Fsm = fsm };
                grab.State = disabled.State = start;
                var followUp = new FsmState(next) { Fsm = fsm };
                var outside = new FsmState(exit) { Fsm = fsm };
                var way = new FsmTransition(entry, entry == "Grab Start" ? "GRAB HERO" : "HERO") { ToFsmState = start };
                if (from == null) {
                    fsm.GlobalTransitions = [way];
                    fsm.States = [start, followUp];
                } else {
                    var source = new FsmState(from) { Fsm = fsm, Transitions = [way] };
                    fsm.ActiveState = source;
                    fsm.States = [source, start, followUp];
                }
                save.CatchStart = start;
                GamePatcher.TestTarget = target;
                if (!fromHost) {
                    save.BeginRemoteGrab(fsm, start);
                }
                save.EnterProtected(fsm, start, fromHost);
                if (grab.Enabled || disabled.Enabled || !save.ShieldsLocal(machine)) {
                    failures.Add($"{creature} ran {entry} on observer (host step={fromHost}, missing={target == null})");
                    continue;
                }

                fsm.ActiveState = start;
                GamePatcher.TestTarget = null;
                save.EnterProtected(fsm, followUp, fromHost);
                if (grab.Enabled || disabled.Enabled) {
                    failures.Add($"{creature} protection ended early at {next}");
                }
                fsm.ActiveState = followUp;
                if (!fromHost) {
                    save.FinishRemoteGrab(fsm, outside);
                }
                save.EnterProtected(fsm, outside, fromHost);
                Expect(grab.Enabled && !disabled.Enabled && !save.ShieldsLocal(machine),
                    $"{creature} did not restore the original actions at {exit}.");

                fsm.ActiveState = outside;
                save.EnterProtected(fsm, start);
                Expect(grab.Enabled && !disabled.Enabled && !save.ShieldsLocal(machine),
                    $"A missing target alone must not block {entry}.");
                if (!fromHost) {
                    save.BeginRemoteGrab(fsm, start);
                }
                var replay = target == null ? start : followUp;
                save.EnterProtected(fsm, replay, fromHost);
                if (grab.Enabled || disabled.Enabled || !save.ShieldsLocal(machine)) {
                    failures.Add($"{creature} did not protect a replay at {replay.Name} (host step={fromHost})");
                }
                fsm.ActiveState = replay;
                GamePatcher.TestTarget = new GameObject();
                save.CatchesHere = true;
                save.EnterProtected(fsm, start);
                Expect(grab.Enabled && !disabled.Enabled && !save.ShieldsLocal(machine),
                    $"A real local grab during a replay must still run {entry}.");
            }
        }

        private static void CheckComboReplay() {
            var save = new CoopSave(1);
            var machine = Machine("Combo");
            var fsm = machine.Fsm;
            var hit = new TakeChompDamage { Fsm = fsm };
            var start = new FsmState("Grab Start", hit) { Fsm = fsm };
            hit.State = start;
            fsm.States = [start];
            fsm.GlobalTransitions = [new FsmTransition(start.Name, "MULTI HIT CONNECT")];
            save.CatchStart = start;
            GamePatcher.TestTarget = HeroController.instance!.gameObject;
            save.EnterProtected(fsm, start, fromHost: true);
            Expect(hit.Enabled && !save.ShieldsLocal(machine), "A local combo was mistaken for a replayed grab.");
        }

        private static void CheckLinkedExitOrder(bool unbound) {
            var save = new CoopSave(3);
            var root = Machine("Control").Fsm;
            var child = Machine("Silk Suck").Fsm;
            var local = new GameObject();
            var remote = GamePatcher.TestTarget = new GameObject();
            var aim = new AimAtPlayer(local) { Fsm = child };
            var later = new AimAtPlayer(local) { Fsm = child, Target = remote };
            var take = new TakeSilk { Fsm = child };
            var tick = new FsmState("Tick", aim, later, take);
            aim.State = later.State = take.State = tick;
            var linked = new FsmState("Range In");
            var start = new FsmState("Spin 0", new TellOther(child, linked));
            child.States = [linked, tick];
            root.States = [start];
            save.Protect(root, start);
            later.Target = local;
            save.Protect(child, tick);
            Expect(later.Target == remote, "A newly local field was not redirected for the direct action.");
            if (unbound) later.State = null!;
            save.EnterProtected(child, linked);
            Expect(!save.ShieldsLocal(child.FsmComponent!) && !take.Enabled && aim.Target == remote && later.Target == remote,
                "Ending the direct protection also ended the linked protection.");
            save.EnterProtected(child, new FsmState("Stop"));
            Expect(take.Enabled && aim.Enabled && aim.Target == local && later.Enabled && later.Target == local,
                "The last layer did not restore the actions.");
        }

        private static void CheckFinished() {
            var save = new CoopSave(3);
            var fsm = Machine("stopped").Fsm;
            var calls = 0;
            fsm.Reenter = _ => calls++;
            save.HoldForHost(fsm);
            fsm.Finished = true;
            save.ResumeHolds(true);
            Expect(calls == 0 && save.HeldCount == 1, "An enabled component restarted its stopped FSM.");
            fsm.Finished = false;
            save.ResumeHolds(true);
            save.ResumeHolds(true);
            Expect(calls == 1 && save.HeldCount == 0, "A resumed FSM must re-evaluate its original wait once.");
        }

        private static void CheckRestart() {
            foreach (var (switching, newWait) in new[] { (true, false), (false, false), (true, true) }) {
                var save = new CoopSave(1);
                var fsm = Machine("restart").Fsm;
                var entries = 0;
                fsm.Reenter = _ => entries++;
                save.HoldForHost(fsm);
                fsm.IsSwitchingState = switching;
                Expect(save.EnterStart(fsm), "An entry with no transition should use the original start branch.");
                entries++;
                if (newWait) save.HoldForHost(fsm);
                fsm.IsSwitchingState = false;
                save.OnBecomeSceneHost();
                save.ResumeHolds(true);
                Expect(entries == (switching && !newWait ? 1 : 2),
                    $"Same-state restart: switching={switching}, new wait={newWait}, entries={entries}.");
            }
        }

        private static void Expect(bool condition, string failure) {
            if (!condition) throw new InvalidOperationException(failure);
        }
    }
}

namespace HutongGames.PlayMaker.Actions {
    internal sealed class GrabTemplate : FsmStateAction;
    internal sealed class TakeChompDamage : FsmStateAction;
    internal sealed class TakeSilk : FsmStateAction;
    internal sealed class AimAtPlayer(GameObject local) : FsmStateAction {
        internal readonly GameObject Local = local;
        internal GameObject? Target = local;
    }
    internal sealed class TellOther(Fsm other, FsmState into) : FsmStateAction {
        internal (Fsm, FsmState) Target => (other, into);
    }
    internal sealed class SetBoolValue : FsmStateAction {
        internal FsmBool boolVariable = new("grab");
    }
    internal sealed class GetPlayerDataInt : FsmStateAction {
        public Text intName = new("silk");
    }
    internal sealed class PlayerdataIntCompare : FsmStateAction {
        public Text playerdataInt = new("silk");
    }
}

namespace SSMP.Game.Client {
    internal partial class GamePatcher {
        internal static GameObject? TestTarget;
        internal static GameObject? TargetOf(GameObject creature) => TestTarget;
    }
}

namespace SSMP.Game.Client.Entity.Action {
    using Fsm = HutongGames.PlayMaker.Fsm;
    using FieldInfo = System.Reflection.FieldInfo;

    internal static partial class FsmReader {
        internal static List<FsmStateAction> PlayersOwnActionsOf(Fsm fsm) =>
            fsm.States.SelectMany(s => s.Actions).Where(a => a.Enabled &&
                (a is TakeSilk or TakeChompDamage || a is AimAtPlayer aim && aim.Target == aim.Local)).ToList();
        internal static bool RunsSomethingOnThePlayer(FsmStateAction action) => action is GrabTemplate;
        internal static IEnumerable<(Fsm, FsmState)> StatesToldBy(FsmStateAction action) =>
            action is TellOther tell ? [tell.Target] : [];
        internal static (FieldInfo Field, object? Before)? PointAtFigure(FsmStateAction action, GameObject target) {
            if (action is not AimAtPlayer aim || aim.Target != aim.Local) return null;
            var field = typeof(AimAtPlayer).GetField(nameof(AimAtPlayer.Target),
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var before = aim.Target;
            aim.Target = target;
            return (field, before);
        }
        internal static void PointBack(FsmStateAction action, FieldInfo field, object? before) =>
            field.SetValue(action, before);
    }
}

namespace SSMP.Game.Client.Entity {
    internal static partial class OwnCreatures {
        internal static string PlaceOf(GameObject? creature) => creature!.name;
    }
}

namespace SSMP.Game.Client.Save {
    using Fsm = HutongGames.PlayMaker.Fsm;

    internal partial class CoopHits {
        private readonly Dictionary<ushort, GameObject> _playerData = [];
        private GameObject? FigureOf(ushort id) => _playerData.GetValueOrDefault(id);
        internal void RegisterFigure(ushort id, GameObject figure) => _playerData[id] = figure;
        internal GameObject? ResolveTarget(ushort code, ushort thrower, ushort recipient) =>
            FigureOfThrowTarget(code, thrower, recipient);
    }

    internal partial class CoopSave {
        private const ushort OwnToldPart = 9, OwnStruckPart = 10;
        private readonly Dictionary<Fsm, OwnLeap> _ownLeaps = [];
        private readonly HashSet<ushort> _membersWhoLeftRoom = [];
        internal bool LeadsSilk(PlayMakerFSM machine) => _ownLeaps.ContainsKey(machine.Fsm);
        internal bool ShieldsLocal(PlayMakerFSM machine) => _keptOut.ContainsKey(machine.Fsm);
        internal void SetLeft(ushort id, bool left) {
            if (left) _membersWhoLeftRoom.Add(id);
            else _membersWhoLeftRoom.Remove(id);
        }
        private sealed record OwnLeap(string Place, bool Local, string Why) {
            internal HashSet<FsmState> Catch = [];
            internal bool Led;
            internal ulong Move;
        }

        internal (ushort Leader, ulong Number) FollowSilkStep(PlayMakerFSM machine, CoopSaveUpdate step) {
            WouldFollow(machine, step);
            var move = _ledMoves[machine.Fsm];
            return (move.Leader, move.Number);
        }

        internal bool WouldFollow(PlayMakerFSM machine, CoopSaveUpdate step) {
            var fsm = machine.Fsm;
            fsm.States = [new FsmState("Spin Antic", new GetPlayerDataInt()), new FsmState("Spin Wind Down"),
                new FsmState("Spin End")];
            FollowsSilkLookAsTold(machine, fsm.GetState(step.StateName)!, step);
            return _ledMoves.ContainsKey(fsm);
        }
        private static HashSet<FsmState> MoveOf(Fsm fsm, FsmState first) => first.Name switch {
            "Tick" or "Kill Hornet" => [first],
            _ => [.. fsm.States.Where(s => s.Name != "Kill Hornet" && !s.Transitions.Any(t => t.ToFsmState == first))]
        };
        internal void BeginRemoteGrab(Fsm fsm, FsmState start) => FollowLedMove(fsm, MoveOf(fsm, start), null, 2, 1);
        internal void FinishRemoteGrab(Fsm fsm, FsmState exit) {
            _ledStep = (fsm, exit.Name);
            if (HoldsInLedMove(fsm, exit) || _ledMoves.ContainsKey(fsm)) {
                throw new InvalidOperationException("The terminal step must end leadership.");
            }
        }
        private static void MeetLedMove(Fsm fsm, ushort leader, ulong number) { }
        internal void Protect(Fsm fsm, FsmState state) => KeepOut(fsm, state);
        internal void PlaySilk(Fsm fsm, FsmState state, CoopSaveUpdate step) =>
            FollowsSilkLookAsTold(fsm.FsmComponent!, state, step);
        internal void EnterProtected(Fsm fsm, FsmState state, bool fromHost = false) =>
            UpdateCatchProtection(fsm, state, fromHost);
        internal bool CatchesHere { get; set; }
        internal FsmState? CatchStart { get; set; }
        private bool CatchesLocalPlayer(Fsm fsm, FsmState state, GameObject? creature) => CatchesHere;
        private static bool GoesAfterLocalPlayer(GameObject? creature) =>
            GamePatcher.TestTarget == null || GamePatcher.TestTarget == HeroController.SilentInstance?.gameObject;
        private static List<FsmStateAction> GrabNotesPutOutIn(Fsm fsm, HashSet<FsmState> states) => [];
        private FsmState? CatchStateOf(Fsm fsm, FsmState? state) =>
            CatchStart != null && state != null && MoveOf(fsm, CatchStart).Contains(state) ? CatchStart : null;
        private static bool IsGrabEvent(Fsm fsm, string name) => name == "GRAB HERO";
        private static bool IsGrabWay(FsmState from, FsmTransition way) =>
            IsGrabEvent(from.Fsm!, way.EventName) ||
            way.EventName == "HERO" && way.ToFsmState!.Actions.Any(action => action is GrabTemplate);
        private static void FollowGrab(Fsm fsm, FsmState state) { }
        private static bool KeepOutOfTheAftermath(Fsm fsm, FsmState state,
            (HashSet<FsmState> States, List<FsmStateAction> Muted, FsmState From) kept) => false;

        internal void HoldForHost(Fsm fsm) => _heldOwnSteps[fsm] = fsm.ActiveStateName;
        internal bool EnterStart(Fsm fsm) => StartsOwnMachine(fsm, fsm.ActiveState!);
        internal int HeldCount => _heldOwnSteps.Count;
        internal void ResumeHolds(bool? host, bool connected = true) {
            OwnCreatures.SceneRole = () => host;
            _netClient.IsConnected = connected;
            UpdateOwnCreatureHolds();
        }
        internal void KeepForTest(Fsm fsm, CoopSave sender, CoopSaveUpdate step) {
            if (!_keptOwnSteps.TryGetValue(fsm, out var queue)) _keptOwnSteps[fsm] = queue = new();
            queue.Enqueue((sender.Self, step, true));
        }
        internal CoopSaveUpdate? ReachForTest(Fsm fsm, string state) => ReachKeptStep(fsm, state);
    }
}
