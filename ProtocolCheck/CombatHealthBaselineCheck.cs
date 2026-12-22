using HutongGames.PlayMaker;
using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using SSMP.Networking.Packet.Data;

namespace ProtocolCheck;

internal static class CombatHealthBaselineCheck {
    internal static void Run() {
        try {
            SimultaneousLethalLosses();
            ConcurrentDeaths();
            DeathBoundaries();
            CrossedNonlethalStrike();
            HalfHealthOnJoin(started: true);
            HalfHealthOnJoin(started: false);
            SummonBeforeControlStarts(started: true);
            SummonBeforeControlStarts(started: false);
            SummonBehindEarlierWords();
            ActiveSummonBehindSetup();
            SummonReplayOrder();
            SummonStartsInParts(false);
            SummonStartsInParts(true);
            SummonPhaseChange();
            SummonBeforeCreation("%moth");
            SummonBeforeCreation("%moth|Head");
            SummonWithoutSnapshot();
            SummonRedirectBeforeCreation();
            SummonSetupBeforeLocalHit();
            HandoffBeforeSummonStart();
            HandoffWithoutInitialSet();
            PendingSummonDeath();
            RevivalBeforeCreation();
            LossBetweenStartAndUpdate();
            FirstLocalHit();
            HandoffBeforeFirstUpdate();
            ThreadStartupCheck.Run();
            RapidHitCheck.Run();
            TagDamageCheck.Run();
        } finally {
            OwnCreatures.Summons.Clear();
            OwnCreatures.ClearDeaths();
            OwnLosses.Clear();
        }
        Console.WriteLine("Combat health baseline passed: concurrent fatal strikes, death order, summon entry and phase changes.");
    }

    private static CoopSaveUpdate Death(ulong life, uint strike) => new() {
        Kind = CoopSaveUpdateKind.OwnCreature, PartCount = 2, Sequence = life, Amounts = [unchecked((int) strike)]
    };

    private static void ConcurrentDeaths() {
        var receiver = new CoopSave(3);
        var a = new CoopSave(1);
        var b = new CoopSave(2);
        receiver.Connect(a);
        receiver.Connect(b);
        var failures = new List<string>();
        foreach (var localKill in new[] { false, true }) {
            foreach (var order in new[] { "AaBb", "ABab", "ABba", "BbAa", "BAba", "BAab" }) {
                var health = new HealthManager { hasStarted = true, hp = 1 };
                if (localKill) {
                    OwnCreatures.MarkDead(health.gameObject);
                    OwnCreatures.CountDeath(health.gameObject);
                    health.hp = 0;
                }
                var played = localKill ? 1 : 0;
                foreach (var step in order) {
                    var sender = step is 'A' or 'a' ? a : b;
                    var strike = sender == a ? 77u : 4u;
                    if (char.IsUpper(step)) {
                        if (receiver.ReceiveDeath(sender, health, Death(1, strike))) {
                            health.hp = 0;
                            played++;
                        }
                    } else if (!receiver.SkipStrike(sender, health, strike)) {
                        failures.Add($"{order} local={localKill} replayed {step}");
                    }
                }
                Expect(played == 1 && OwnCreatures.DeathsOf(health.gameObject) == 1, "The same death played twice.");
            }
        }
        Expect(failures.Count == 0, string.Join(", ", failures));
    }

    private static void CrossedNonlethalStrike() {
        var health = new HealthManager { hp = 3, hasStarted = true, hasSpecialDeath = true };
        var creature = health.gameObject;
        OwnLosses.Lose(health, 3);
        health.hp -= 3;
        Expect(!CoopSave.RepeatsSpecialDeath(health, health, false), "The first special death must still run.");
        OwnCreatures.MarkDead(creature);
        var number = OwnCreatures.CountDeath(creature);
        var empty = health.hp <= 0 ? health : null;
        health.hp -= OwnLosses.Take(health, 1, OwnLosses.SetsOf(health));
        Expect(health.hp == -1 && CoopSave.RepeatsSpecialDeath(health, empty, false) &&
            CoopSave.ClearsBlowWait(health, number), "A nonlethal remote hit restarted a local special death.");
        Expect(!CoopSave.RepeatsSpecialDeath(health, empty, true) &&
            !CoopSave.RepeatsSpecialDeath(health, new HealthManager(), false) &&
            !CoopSave.RepeatsSpecialDeath(health, null, false), "A scripted or unrelated death was suppressed.");
        health.hp = 3;
        OwnCreatures.MarkAlive(creature);
        Expect(!CoopSave.ClearsBlowWait(health, number) && CoopSave.ClearsBlowWait(health, number + 1) &&
            !CoopSave.RepeatsSpecialDeath(health, empty, false), "A past death affected a later life.");
    }

    private static void DeathBoundaries() {
        var receiver = new CoopSave(3);
        var a = new CoopSave(1);
        var b = new CoopSave(2);
        receiver.Connect(a);
        receiver.Connect(b);
        var health = new HealthManager();
        Expect(receiver.ReceiveDeath(a, health, Death(1, 77)), "First reported death was skipped.");
        OwnCreatures.MarkAlive(health.gameObject);
        Expect(!receiver.ReceiveDeath(b, health, Death(1, 4)) && !OwnCreatures.IsMarkedDead(health.gameObject) &&
            receiver.SkipStrike(b, health, 4) && receiver.SkipStrike(a, health, 76) &&
            !receiver.SkipStrike(a, health, 78) && !receiver.SkipStrike(b, health, 5) &&
            !receiver.SkipStrike(b, new HealthManager(), 4) && !receiver.SkipStrike(a, health, 0),
            "Late simultaneous kill affected a revived or unrelated target.");
        Expect(receiver.ReceiveDeath(a, health, Death(2, 90)) && !receiver.ReceiveDeath(a, health, Death(1, 77)) &&
            receiver.SkipStrike(a, health, 90) && !receiver.SkipStrike(a, health, 91), "Stale death moved the strike cutoff.");
        var part = new HealthManager { sendDamageTo = health };
        var routed = receiver.SkipStrike(a, part, 90) && !receiver.SkipStrike(a, part, 90, extra: true) &&
                     !receiver.SkipStrike(a, part, 89);
        health.isDead = true;
        Expect(receiver.DeferDeath(b, health, Death(2, 17)), "An already-dead object attempted to die again.");
        health.isDead = false;
        Expect(receiver.SkipStrike(b, health, 17) && !receiver.SkipStrike(b, health, 18),
            "The other player's fatal strike reached a revived creature.");
        receiver.LosePeer(a);
        var replacement = new CoopSave(1);
        receiver.Connect(replacement);
        Expect(!receiver.SkipStrike(replacement, health, 1), "A different connection inherited an old fatal strike.");
        var held = receiver.SkipStrike(a, health, 76);
        Expect(held && routed, $"Held strike after disconnect guarded={held}, ordinary redirect guarded={routed}.");
        Expect(receiver.ReceiveDeath(replacement, health, Death(3, 2)) &&
            !receiver.ReceiveDeath(a, health, Death(2, 91)) && receiver.SkipStrike(replacement, health, 2) &&
            !receiver.SkipStrike(replacement, health, 3), "A queued old death replaced the new connection's cutoff.");
        var joined = new HealthManager();
        OwnCreatures.SetDeaths(joined.gameObject, 5);
        var corpse = Death(5, 0);
        corpse.Key = 2;
        corpse.Amounts.Clear();
        Expect(!receiver.ReceiveDeath(b, joined, corpse) && !receiver.SkipStrike(b, joined, 1),
            "A late corpse snapshot consumed a strike.");
        Expect(receiver.ReceiveDeath(b, joined, Death(6, 0)) && !receiver.SkipStrike(b, joined, 1),
            "An environmental death consumed a strike.");
        foreach (var number in new[] { 0x80000000u, uint.MaxValue }) {
            var target = new HealthManager();
            var next = CreatureBlow.NextStrike(number);
            Expect(receiver.ReceiveDeath(b, target, Death(1, number)) && receiver.SkipStrike(b, target, number) &&
                next != 0 && !receiver.SkipStrike(b, target, next), "Signed storage lost a fatal strike.");
            Expect(receiver.ReceiveDeath(b, target, Death(2, next)) && receiver.SkipStrike(b, target, number) &&
                receiver.SkipStrike(b, target, next), "Strike numbering failed to advance across a boundary.");
        }
    }

    private static CoopSaveUpdate Snapshot(string path, int hp) => new() {
        Kind = CoopSaveUpdateKind.OwnCreature, Scene = "Nest", ObjectPath = path,
        PartCount = CoopSave.OwnSetPart, Amounts = [hp]
    };

    private static void SummonBeforeControlStarts(bool started) {
        const string path = "%fly";
        var save = new CoopSave(1);
        var health = new HealthManager { hp = 100, hasStarted = started };
        var control = health.gameObject.AddMachine("Control");
        OwnCreatures.Summons[("Nest", path)] = health.gameObject;
        if (!started) {
            OwnLosses.TakeOff(health, 9, 0);
        }
        save.ReceiveSummon(Snapshot(path, 50));
        OwnLosses.TakeOff(health, 7, 0);
        if (!started) {
            Expect(health.hp == 100, "A summon took its snapshot before native initialization.");
            health.hasStarted = true;
        }
        control.Fsm.ActiveState = new FsmState("Idle");
        save.TickSummons();
        OwnLosses.UpdateStarting();
        Expect(health.hp == 43, $"Summon snapshot erased a later hit: started={started}, expected 43, got {health.hp}.");
    }

    private static void SummonPhaseChange() {
        const string path = "%phase";
        var save = new CoopSave(1);
        var health = new HealthManager { hp = 100, hasStarted = true };
        var control = health.gameObject.AddMachine("Control");
        OwnCreatures.Summons[("Nest", path)] = health.gameObject;
        var phase = Snapshot(path, 80);
        phase.StateName = "HealToMax";
        phase.Key = 1;
        save.ReceiveSummon(phase);
        save.TickSummons();
        Expect(health.hp == 100 && !save.KeepsSummonLoss("Nest", path, 7, 1),
            "An unnamed machine's phase change was treated as a join snapshot.");
        OwnLosses.TakeOff(health, 7, 1);
        control.Fsm.ActiveState = new FsmState("Idle");
        save.TickSummons();
        Expect(health.hp == 73 && OwnLosses.SetsOf(health) == 1, "The phase lost its queued hit.");
    }

    private static void SummonBehindEarlierWords() {
        const string path = "%threaded";
        var save = new CoopSave(1);
        var health = new HealthManager { hp = 100, hasStarted = true };
        var control = health.gameObject.AddMachine("Control");
        var attack = health.gameObject.AddMachine("Attack");
        OwnCreatures.Summons[("Nest", path)] = health.gameObject;
        save.ReceiveSummon(new CoopSaveUpdate {
            Scene = "Nest", ObjectPath = path, PartCount = OwnThreads.WordPart
        });
        Expect(!save.KeepsSummonLoss("Nest", path, 9, 0), "A third-act word alone captured a hit.");
        save.ReceiveSummon(new CoopSaveUpdate {
            Scene = "Nest", ObjectPath = path, FsmName = "Attack", StateName = "Aim"
        });
        save.ReceiveSummon(Snapshot(path, 50));
        Expect(save.KeepsSummonLoss("Nest", path, 7, 0), "A hit overtook a queued snapshot.");
        save.TickSummons();
        Expect(save.TakenSummonWords.Count == 0 && health.hp == 100, "Health overtook third-act setup.");
        control.Fsm.ActiveState = new FsmState("Idle");
        save.TickSummons();
        Expect(save.TakenSummonWords.SequenceEqual([OwnThreads.WordPart]) && health.hp == 100,
            "A pending combat step or its snapshot ran before the selected machine.");
        attack.Fsm.ActiveState = new FsmState("Ready");
        save.TickSummons();
        Expect(save.TakenSummonWords.SequenceEqual([OwnThreads.WordPart, (ushort) 0, CoopSave.OwnSetPart]) &&
               health.hp == 43, "A queued snapshot and hit did not follow the earlier steps.");
    }

    private static void ActiveSummonBehindSetup() {
        var failures = new List<string>();
        foreach (var redirect in new[] { false, true }) {
            var path = redirect ? "%part" : "%active";
            var save = new CoopSave(1);
            var health = new HealthManager { hp = 100, hasStarted = true };
            var struck = redirect ? new HealthManager { sendDamageTo = health } : health;
            var control = health.gameObject.AddMachine("Control");
            OwnCreatures.Summons[("Nest", path)] = health.gameObject;
            save.ReceiveSummon(new CoopSaveUpdate {
                Scene = "Nest", ObjectPath = path, PartCount = OwnThreads.WordPart
            });
            save.ReceiveSummon(Snapshot(path, 50));
            var callbacks = 0;
            void Strike() {
                callbacks++;
                OwnLosses.BeforeDamage(health);
                health.hp -= OwnLosses.Take(health, 7, 0);
            }
            save.ActiveSummonHit(struck, Strike);
            var premature = callbacks;
            control.Fsm.ActiveState = new FsmState("Idle");
            save.TickSummons();
            save.TickSummons();
            OwnLosses.UpdateStarting();
            if (premature != 0 || health.hp != 43 || callbacks != 1) {
                failures.Add($"{path} hp={health.hp}, callbacks={callbacks}, early={premature}");
            }
            save.ActiveSummonHit(struck, Strike);
            if (callbacks != 2 || health.hp != 36) failures.Add($"{path} failed immediate follow-up");
        }

        var host = new CoopSave(1);
        var boss = new HealthManager { hp = 100, hasStarted = true };
        var machine = boss.gameObject.AddMachine("Control");
        OwnCreatures.Summons[("Nest", "%handoff")] = boss.gameObject;
        host.ReceiveSummon(new CoopSaveUpdate {
            Scene = "Nest", ObjectPath = "%handoff", PartCount = OwnThreads.WordPart
        });
        var snapshot = Snapshot("%handoff", 50);
        snapshot.Key = 11;
        host.ReceiveSummon(snapshot);
        var phase = Snapshot("%handoff", 80);
        phase.Key = 12;
        phase.StateName = "HealToMax";
        host.ReceiveSummon(phase);
        var handoffHit = 0;
        host.ActiveSummonHit(boss, () => {
            handoffHit = boss.hp;
            boss.hp -= OwnLosses.Take(boss, 7, 12);
        });
        host.PromoteSummons();
        if (handoffHit != 80 || boss.hp != 73 || OwnLosses.SetsOf(boss) != 12) {
            failures.Add($"pending phase hp={boss.hp}/{OwnLosses.SetsOf(boss)} at hit {handoffHit}");
        }
        boss.hp = 120;
        OwnLosses.SetAnew(boss, "phase 3", true);
        OwnLosses.TakeOff(boss, 4, 13);
        machine.Fsm.ActiveState = new FsmState("Idle");
        host.TickSummons();
        OwnLosses.PutBack(boss, 50);
        if (boss.hp != 116 || OwnLosses.SetsOf(boss) != 13) {
            failures.Add($"handoff hp={boss.hp}/{OwnLosses.SetsOf(boss)}");
        }
        var variant = new UnityEngine.GameObject();
        variant.AddMachine("Control").Fsm.ActiveState = new FsmState("Idle");
        OwnCreatures.Summons[("Nest", "%variant")] = variant;
        host.ReceiveSummon(Snapshot("%variant", 50));
        host.ReceiveSummon(new CoopSaveUpdate { Scene = "Nest", ObjectPath = "%variant", StateName = "Move" });
        host.TickSummons();
        if (!host.TakenSummonWords.Contains((ushort) 0)) failures.Add("Missing health blocked an active FSM");
        Expect(failures.Count == 0, string.Join("; ", failures));
    }

    private static void SummonReplayOrder() {
        var save = new CoopSave(1);
        var health = new HealthManager { hp = 100, hasStarted = true };
        var control = health.gameObject.AddMachine("Control");
        const string path = "%order";
        OwnCreatures.Summons[("Nest", path)] = health.gameObject;
        save.ReceiveSummon(new CoopSaveUpdate {
            Scene = "Nest", ObjectPath = path, PartCount = OwnThreads.WordPart
        });
        save.ReceiveSummon(Snapshot(path, 50));
        var phase = Snapshot(path, 80);
        phase.Key = 1;
        phase.StateName = "Phase 2";
        save.ReceiveSummon(phase);
        var before = 0;
        var leaked = false;
        save.ActiveSummonHit(health, () => {
            before = health.hp;
            health.hp -= OwnLosses.Take(health, 7, 1);
            save.LeaveSummonRoom();
        });
        save.ActiveSummonHit(health, () => leaked = true);
        save.ReceiveSummon(Snapshot(path, 90));
        control.Fsm.ActiveState = new FsmState("Idle");
        save.TickSummons();
        Expect(before == 80 && health.hp == 73 && !leaked,
            $"A hit ran before its phase or after exit: before={before}, hp={health.hp}, leaked={leaked}.");
    }

    private static void SummonStartsInParts(bool promote) {
        const string path = "%staged";
        var save = new CoopSave(1);
        var health = new HealthManager { hp = 100, hasStarted = true };
        var control = health.gameObject.AddMachine("Control");
        var attack = health.gameObject.AddMachine("Attack");
        OwnCreatures.Summons[("Nest", path)] = health.gameObject;
        save.ReceiveSummon(new CoopSaveUpdate {
            Scene = "Nest", ObjectPath = path, PartCount = OwnThreads.WordPart
        });
        save.ReceiveSummon(Snapshot(path, 50));
        void Move(string state) => save.ReceiveSummon(new CoopSaveUpdate {
            Scene = "Nest", ObjectPath = path, FsmName = "Attack", StateName = state
        });
        var order = "";
        Move("Aim");
        save.ActiveSummonHit(health, () => order += "1");
        control.Fsm.ActiveState = new FsmState("Idle");
        save.TickSummons();
        Move("Fire");
        save.ActiveSummonHit(health, () => order += "2");
        if (promote) save.PromoteSummons();
        attack.Fsm.ActiveState = new FsmState("Ready");
        save.TickSummons();
        Expect(order == "12", $"A partially resumed summon played hits in order {order}, promote={promote}.");
    }

    private static void SummonBeforeCreation(string path) {
        var save = new CoopSave(1);
        var health = new HealthManager { hp = 100 };
        if (!path.Contains('|')) {
            health.gameObject.AddMachine("Control");
            OwnLosses.OweToSummon("Nest", path, 3, 0, false);
        }
        save.ReceiveSummon(Snapshot(path, 70));
        Expect(save.KeepsSummonLoss("Nest", path, 9, 0), "The missing summon lost its first hit.");
        save.ReceiveSummon(Snapshot(path, 50));
        Expect(!save.KeepsSummonLoss("Other", path, 7, 0), "A summon took a hit from a different scene.");
        Expect(save.KeepsSummonLoss("Nest", path, 7, 0), "The missing summon lost its later hit.");
        Expect(save.KeepsSummonLoss("Nest", path, 5, 1), "The missing summon lost a later phase's hit.");
        save.TickSummons();
        Expect(save.TakenSummonWords.Count == 0, "A missing summon took its snapshot.");
        OwnCreatures.Summons[("Nest", path)] = new UnityEngine.GameObject();
        save.TickSummons();
        Expect(save.TakenSummonWords.Count == 0, "A summon without a health component took its snapshot.");
        OwnCreatures.Summons[("Nest", path)] = health.gameObject;
        OwnLosses.TakeOwedToSummon("Nest", path.Split('|')[0]);
        save.TickSummons();
        health.hasStarted = true;
        OwnLosses.UpdateStarting();
        save.TickSummons();
        Expect(health.hp == 43, $"Queued snapshots and losses on {path}: expected 43, got {health.hp}.");
        OwnLosses.TakeSet(health, 1, 80, "phase 2");
        Expect(health.hp == 75, "The summon did not keep its next phase's hit.");
    }

    private static void SummonWithoutSnapshot() {
        var other = new HealthManager { hp = 70, hasStarted = true };
        var main = new HealthManager { hp = 70, hasStarted = true };
        var part = new HealthManager { hp = 50, hasStarted = true };
        const string path = "%other";
        OwnLosses.OweToSummon("Nest", path, 4, 0, false);
        OwnLosses.OweToSummon("Nest", path + "|Head", 7, 0, false);
        OwnCreatures.Summons[("Cave", path)] = other.gameObject;
        OwnLosses.TakeOwedToSummon("Cave", path);
        OwnCreatures.Summons[("Nest", path)] = main.gameObject;
        OwnCreatures.Summons[("Nest", path + "|Head")] = part.gameObject;
        OwnLosses.TakeOwedToSummon("Nest", path);
        OwnLosses.TakeOwedToSummon("Nest", path);
        Expect(other.hp == 70 && main.hp == 66 && part.hp == 43,
            $"Pre-spawn losses went to the wrong object: other={other.hp}, owner={main.hp}, head={part.hp}.");
        part.sendDamageTo = main;
        OwnLosses.OweToSummon("Nest", path + "|Head", 3, 0, false);
        OwnLosses.OweToSummon("Nest", path + "|Head", 6, 0, true);
        OwnLosses.TakeOwedToSummon("Nest", path);
        Expect(main.hp == 63 && part.hp == 37, "Only an ordinary hit follows the part's damage target.");
    }

    private static void SummonRedirectBeforeCreation() {
        var failures = new List<string>();
        foreach (var partSnapshot in new[] { true, false }) {
            foreach (var hitFirst in new[] { true, false }) {
                var save = new CoopSave(1);
                var path = $"%redirect-{partSnapshot}-{hitFirst}";
                var head = path + "|Head";
                void Hit(int amount, bool extra) {
                    if (!save.KeepsSummonLoss("Nest", head, amount, 0, extra)) {
                        OwnLosses.OweToSummon("Nest", head, amount, 0, extra);
                    }
                }
                if (partSnapshot) save.ReceiveSummon(Snapshot(head, 60));
                if (hitFirst) Hit(7, false);
                save.ReceiveSummon(Snapshot(path, 50));
                if (!hitFirst) Hit(7, false);
                Hit(3, true);
                var body = new HealthManager { hp = 100 };
                var part = new HealthManager { hp = 60, sendDamageTo = body };
                OwnCreatures.Summons[("Nest", path)] = body.gameObject;
                OwnCreatures.Summons[("Nest", head)] = part.gameObject;
                OwnLosses.TakeOwedToSummon("Nest", path);
                save.TickSummons();
                body.hasStarted = part.hasStarted = true;
                OwnLosses.UpdateStarting();
                if (body.hp != (hitFirst ? 50 : 43) || part.hp != 57) {
                    failures.Add($"{path}: body={body.hp}, part={part.hp}");
                }
            }
        }
        Expect(failures.Count == 0, string.Join("; ", failures));
    }

    private static void SummonSetupBeforeLocalHit() {
        var failures = new List<string>();
        foreach (var disabled in new[] { false, true }) {
            var save = new CoopSave(1);
            var path = disabled ? "%hidden" : "%setup";
            var health = new HealthManager { hp = 100, hasStarted = true };
            var first = health.gameObject.AddMachine("Hidden");
            first.isActiveAndEnabled = !disabled;
            var control = health.gameObject.AddMachine("Attack");
            OwnCreatures.Summons[("Nest", path)] = health.gameObject;
            save.ReceiveSummon(new CoopSaveUpdate {
                Scene = "Nest", ObjectPath = path, PartCount = OwnThreads.WordPart,
                Amounts = [disabled ? 1 : 0, 0, 0]
            });
            save.ReceiveSummon(Snapshot(path, 50));
            if (disabled) {
                Expect(save.TakenSummonWords.Count == 0, "An actual turn ran before any FSM started.");
                control.Fsm.ActiveState = new FsmState("Idle");
                save.TickSummons();
            }
            OwnLosses.BeforeDamage(health);
            OwnLosses.Lose(health, 7);
            health.hp -= 7;
            if (!disabled) first.Fsm.ActiveState = new FsmState("Idle");
            save.TickSummons();
            if (health.hp != 43 || !save.TakenSummonWords.SequenceEqual([OwnThreads.WordPart, CoopSave.OwnSetPart])) {
                failures.Add($"{path}: hp={health.hp}, delivered={save.TakenSummonWords.Count}");
            }
        }
        Expect(failures.Count == 0, string.Join("; ", failures));
    }

    private static void PendingSummonDeath() {
        var failures = new List<string>();
        foreach (var path in new[] { "%sleeping", "%not-made", "%sleeping|Shield" }) {
            var save = new CoopSave(1);
            var sender = new CoopSave(2);
            var late = new CoopSave(3);
            var present = path != "%not-made";
            var health = new HealthManager();
            var control = health.gameObject.AddMachine("Control");
            if (present) OwnCreatures.Summons[("Nest", path)] = health.gameObject;
            var word = Death(1, 77);
            word.Scene = "Nest";
            word.ObjectPath = path;
            word.Values = [1, 2, 3, 4, 5, 6];
            Expect(save.DeferSummon(sender, word), "Unstarted summon played a death.");
            var guarded = save.SkipStrike(sender, present ? health : null, 77, path: path);
            save.PromoteSummons();
            if (!present) {
                save.SendUnmadeDeaths(late);
                OwnCreatures.Summons[("Nest", path)] = health.gameObject;
            } else {
                save.SendEntryDeath(late, health.gameObject, "Nest", path);
            }
            if (!guarded || !save.Sent.TryDequeue(out var update) || update.Key != 2 || update.Sequence != 1 ||
                update.ObjectPath != path || update.TargetId != late.Self.Id) failures.Add($"{path} missing snapshot");
            var part = new HealthManager { sendDamageTo = health };
            if (!save.SkipStrike(sender, part, 77, path: path + "|Arm") ||
                save.SkipStrike(sender, part, 77, extra: true, path: path + "|Arm")) failures.Add($"{path} redirect");
            Expect(!save.SkipStrike(sender, health, 78, path: path) && !save.SkipStrike(late, health, 77, path: path),
                "An unrelated summon hit was suppressed.");
            control.Fsm.ActiveState = new FsmState("Idle");
            save.TickSummons();
            save.TickSummons();
            Expect(save.TakenSummonWords.SequenceEqual([(ushort) 2]), "The summon must receive its queued death once.");
        }
        Expect(failures.Count == 0, string.Join(", ", failures));
    }

    private static void RevivalBeforeCreation() {
        var role = OwnCreatures.SceneRole;
        var failures = new List<string>();
        try {
            foreach (var scenario in new[] { "direct", "redirect", "snapshot", "left", "back", "reused", "lost", "reset" }) {
                var host = new CoopSave(1);
                var original = new CoopSave(2);
                var entrant = new CoopSave(3);
                host.Connect(entrant);
                host.Role(true);
                var path = "%missing-" + scenario;
                var death = Death(1, 77);
                death.Scene = "Nest";
                death.ObjectPath = path;
                death.Values = [1, 2, 3, 4, 5, 6];
                if (scenario == "snapshot") host.ReceiveSummon(Snapshot(path, 50));
                var refill = Snapshot(path, 80);
                refill.Key = 5;
                refill.FsmName = "Control";
                refill.StateName = "Refill";
                Expect(host.DeferSummon(original, death) && host.DeferSummon(original, refill), "Premature summon.");
                var hit = scenario == "redirect" ? path + "|Head" : path;
                if (!host.KeepsSummonLoss("Nest", hit, 7, 5)) OwnLosses.OweToSummon("Nest", hit, 7, 5, false);
                host.PromoteSummons();
                entrant.Self.Movement.Enter(new() { OriginalOrder = 10 }, false);
                host.SendUnmadeDeaths(entrant);
                entrant.Self.LastRoomOrder = 10;
                Expect(host.Sent.Dequeue() is { PartCount: 2, Sequence: 1, Key: 2 }, "Missing entry corpse.");
                switch (scenario) {
                    case "left": entrant.Self.IsInLocalScene = false; break;
                    case "back": entrant.Self.Movement.Enter(new() { OriginalOrder = 12 }, false); break;
                    case "reused": host.Connect(new CoopSave(3)); break;
                    case "lost": host.Role(false); break;
                    case "reset": host.LeaveSummonRoom(); break;
                }
                var body = new HealthManager { hp = 100 };
                body.gameObject.AddMachine("Control");
                OwnCreatures.Summons[("Nest", path)] = body.gameObject;
                if (hit != path) {
                    var head = new HealthManager { sendDamageTo = body };
                    OwnCreatures.Summons[("Nest", hit)] = head.gameObject;
                }
                OwnLosses.TakeOwedToSummon("Nest", path);
                host.TickSummons();
                host.TickSummons();
                if (scenario is "direct" or "redirect" or "snapshot") {
                    if (!host.Sent.TryDequeue(out var word) || word is not {
                        PartCount: 25, Sequence: 1, TargetId: 3, Key: 5, Names: ["Control/Refill"], Amounts: [73]
                    }) failures.Add(scenario);
                }
                if (host.Sent.Count != 0) failures.Add($"unexpected or repeated snapshot {scenario}");
            }
        } finally {
            OwnCreatures.SceneRole = role;
        }
        Expect(failures.Count == 0, $"Late revival delivery failed: {string.Join(", ", failures)}");
    }

    private static void HandoffBeforeSummonStart() {
        const string path = "%handoff-before-start";
        var save = new CoopSave(1);
        var health = new HealthManager { hp = 100 };
        health.gameObject.AddMachine("Control");
        OwnCreatures.Summons[("Nest", path)] = health.gameObject;
        save.ReceiveSummon(new CoopSaveUpdate {
            Scene = "Nest", ObjectPath = path, PartCount = OwnThreads.WordPart
        });
        var snapshot = Snapshot(path, 50);
        snapshot.Key = 11;
        save.ReceiveSummon(snapshot);
        Expect(save.KeepsSummonLoss("Nest", path, 7, 11), "The pending hit must follow the snapshot.");
        OwnLosses.TakeOff(health, 8, 12);
        save.PromoteSummons();
        var sent = OwnLosses.SnapshotOf(health);
        Expect(sent == (11, 43) && OwnLosses.SnapshotOf(health) == sent && health.hp == 100,
            $"The successor sent {sent} before native startup or prematurely changed health.");
        health.hasStarted = true;
        OwnLosses.UpdateStarting();
        Expect(OwnLosses.SnapshotOf(health) == sent && health.hp == 43, "Startup reapplied the forwarded loss.");
        health.hp = 80;
        OwnLosses.SetAnew(health, "Phase 2", true);
        Expect(OwnLosses.SnapshotOf(health) == (12, 72), "Forwarding consumed a later phase's loss.");
    }

    private static void HandoffWithoutInitialSet() {
        var failures = new List<string>();
        foreach (var redirect in new[] { false, true }) {
            var save = new CoopSave(2);
            var path = redirect ? "%handoff-redirect" : "%handoff-direct";
            var struck = redirect ? path + "|Head" : path;
            Expect(!save.KeepsSummonLoss("Nest", struck, 7, 0), "A missing snapshot captured a hit.");
            OwnLosses.OweToSummon("Nest", struck, 7, 0, false);
            var body = new HealthManager { hp = 100 };
            var part = redirect ? new HealthManager { hp = 60, sendDamageTo = body } : body;
            OwnCreatures.Summons[("Nest", path)] = body.gameObject;
            if (redirect) OwnCreatures.Summons[("Nest", struck)] = part.gameObject;
            OwnLosses.TakeOwedToSummon("Nest", path);
            OwnLosses.TakeOff(body, 8, 1);
            save.PromoteSummons();
            var sent = OwnLosses.SnapshotOf(body);
            Expect(OwnLosses.SnapshotOf(body) == sent && body.hp == 100 &&
                (!redirect || OwnLosses.SnapshotOf(part) == (0, 60)), "Forwarding changed the summon or its part.");
            var entrant = new HealthManager { hp = 120, hasStarted = true };
            OwnLosses.TakeSet(entrant, sent.Sets, sent.Hp, null);
            body.hasStarted = true;
            if (redirect) OwnLosses.BeforeDamage(body);
            else OwnLosses.UpdateStarting();
            var started = body.hp;
            OwnLosses.UpdateStarting();
            if (sent != (0, 93) || entrant.hp != 93 || started != 93 || OwnLosses.SnapshotOf(body) != sent) {
                failures.Add($"{path} sent={sent}, entrant={entrant.hp}, started={started}, updated={body.hp}");
            }
            body.hp = 80;
            OwnLosses.SetAnew(body, "Phase 2", true);
            Expect(body.hp == 72 && OwnLosses.SnapshotOf(body) == (1, 72), "The next phase lost its hit.");
        }

        var healed = new HealthManager { hp = 100 };
        OwnLosses.TakeOff(healed, 1200, 0);
        OwnLosses.TakeOff(healed, -4, 0);
        healed.hasStarted = true;
        var snapshot = OwnLosses.SnapshotOf(healed);
        OwnLosses.BeforeDamage(healed);
        if (snapshot != (0, -996) || healed.hp != -996) {
            failures.Add($"healing after the health floor sent={snapshot}, started={healed.hp}");
        }
        Expect(failures.Count == 0, string.Join("; ", failures));
    }

    private static void LossBetweenStartAndUpdate() {
        var hit = new HealthManager { hp = 100 };
        var phase = new HealthManager { hp = 100 };
        var next = new HealthManager { hp = 100 };
        foreach (var health in new[] { hit, phase, next }) {
            OwnLosses.TakeSet(health, 0, 50, null);
            health.hasStarted = true;
        }
        OwnLosses.TakeOff(hit, 7, 0);
        OwnLosses.TakeSet(phase, 1, 80, "phase 2");
        OwnLosses.TakeOff(phase, 7, 1);
        OwnLosses.TakeOff(next, 9, 1);
        OwnLosses.UpdateStarting();
        OwnLosses.UpdateStarting();
        Expect(hit.hp == 43 && phase.hp == 73 && OwnLosses.SetsOf(phase) == 1,
            $"A pending spawn overwrote damage or a phase change: hit={hit.hp}, phase={phase.hp}/{OwnLosses.SetsOf(phase)}.");
        Expect(next.hp == 50, "A loss for the next phase was applied early.");
        OwnLosses.TakeSet(next, 1, 80, "phase 2");
        Expect(next.hp == 71, "A loss for the next phase did not survive startup.");
    }

    private static void FirstLocalHit() {
        var local = new HealthManager { hp = 100 };
        OwnLosses.TakeSet(local, 2, 50, null);
        OwnLosses.TakeOff(local, 5, 2);
        OwnLosses.BeforeDamage(local);
        Expect(local.hp == 100, "A pending snapshot ran before native initialization.");
        local.hasStarted = true;
        OwnLosses.BeforeDamage(local);
        Expect(local.hp == 45 && OwnLosses.SetsOf(local) == 2, "The first local hit used the wrong health or phase.");
        OwnLosses.Lose(local, 7);
        local.hp -= 7;
        OwnLosses.UpdateStarting();
        OwnLosses.TakeOff(local, -2, 2);
        Expect(local.hp == 40, "Local loss, earlier damage or healing was counted incorrectly.");

        var late = new HealthManager { hp = 100 };
        OwnLosses.TakeSet(late, 0, 50, null);
        late.hasStarted = true;
        late.hp -= OwnLosses.Take(late, 7, 0);
        OwnLosses.UpdateStarting();
        Expect(late.hp == 43, "A subtraction that already read health lost its queued damage.");
    }

    private static void HandoffBeforeFirstUpdate() {
        var entrant = new HealthManager { hp = 100 };
        OwnLosses.TakeSet(entrant, 11, 50, null);
        OwnLosses.TakeOff(entrant, 9, 12);
        entrant.hasStarted = true;
        entrant.hp = 80;
        var announced = OwnLosses.SetAnew(entrant, "phase 2", true);
        OwnLosses.UpdateStarting();
        Expect(announced == 80 && OwnLosses.SetsOf(entrant) == 12 && entrant.hp == 71,
            $"The successor lost the pending phase: announced {announced}, hp={entrant.hp}/{OwnLosses.SetsOf(entrant)}.");
    }

    private static void SimultaneousLethalLosses() {
        var a = new HealthManager { hp = 5, hasStarted = true };
        var b = new HealthManager { hp = 5, hasStarted = true };
        var firstSet = OwnLosses.SetsOf(a);
        var secondSet = OwnLosses.SetsOf(b);
        OwnLosses.Lose(a, 6);
        a.hp -= 6;
        OwnLosses.Lose(b, 7);
        b.hp -= 7;
        Expect(a.hp <= 0 && b.hp <= 0, "Both local hits must be lethal before either remote loss arrives.");
        OwnLosses.TakeOff(b, 6, firstSet);
        OwnLosses.TakeOff(a, 7, secondSet);
        Expect(a.hp == -8 && b.hp == -8, "The two health accounts must include both losses in the same life.");
        a.hp = 80;
        OwnLosses.SetAnew(a, "phase 2", true);
        OwnLosses.TakeOff(a, 7, secondSet);
        Expect(a.hp == 80, "A loss from the first phase reached the second.");
    }

    private static void HalfHealthOnJoin(bool started) {
        var entrant = new HealthManager { hp = 100, hasStarted = started };
        OwnLosses.TakeSet(entrant, 2, 50, null);
        OwnLosses.TakeOff(entrant, 7, 2);
        if (!started) {
            Expect(entrant.hp == 100, "The game has not initialized this creature yet.");
            entrant.hasStarted = true;
            OwnLosses.UpdateStarting();
        }
        Expect(entrant.hp == 43 && OwnLosses.SetsOf(entrant) == 2, "Join snapshot and subsequent loss must agree.");
        OwnLosses.TakeOff(entrant, 4, 1);
        Expect(entrant.hp == 43, "A loss from the previous phase reached the entrant.");
    }

    private static void Expect(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
