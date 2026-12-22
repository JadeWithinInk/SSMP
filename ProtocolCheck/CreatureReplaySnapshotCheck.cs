using SSMP.Game.Client;
using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using SSMP.Networking.Packet.Data;
using UnityEngine;

namespace ProtocolCheck;

internal static class CreatureReplaySnapshotCheck {
    public static void Run() {
        var queue = new Dictionary<string, List<string>> {
            ["first"] = ["queued action"],
            ["consumed"] = ["old death"],
            ["replaced"] = ["old attack"]
        };

        using var pending = CreatureReplaySnapshot.Copy(queue);
        var played = new List<string>();
        foreach (var pair in pending.Items) {
            if (!CreatureReplaySnapshot.IsCurrent(queue, pair)) {
                continue;
            }

            queue.Remove(pair.Key);
            played.AddRange(pair.Value);
            if (pair.Key == "first") {
                queue.Remove("consumed");
                queue["replaced"] = ["new attack"];

                using var nested = CreatureReplaySnapshot.Copy(queue.Keys);
                Expect(nested.Items.SequenceEqual(new[] { "replaced" }),
                    "A reentrant snapshot must see the current work");
                Expect(pending.Items.Length == 3, "The outer snapshot must remain intact");
            }
        }

        Expect(played.SequenceEqual(new[] { "queued action" }), "Removed or replaced work must not replay");
        Expect(queue["replaced"].Single() == "new attack", "Replacement work must survive until the next update");
        try {
            PendingDeathsOnHandoff();
            ResetDuringDeath(stayInRoom: false);
            ResetDuringDeath(stayInRoom: true);
            ReplacedCreature();
            PendingLives();
            PendingDeathSnapshots();
            WaveOpensBetweenDeaths();
            ResetDuringEntry();
            NewDeathDuringRevival();
            DeathBeforeHealthStartup();
            DeferredLifeOrdering();
            TwoDeathsBeforeStartup();
            EntryBeforeNativeRefill();
            DeathCountAtEntry();
        } finally {
            OwnCreatures.Summons.Clear();
            OwnCreatures.ClearDeaths();
            OwnLosses.Clear();
        }
        Console.WriteLine("Creature replay snapshot passed: nested copy, replacement, handoff and pending deaths.");
    }

    private static CoopSaveUpdate Death(GameObject creature, string place, ushort part) {
        OwnCreatures.Summons[("Nest", place)] = creature;
        return new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.OwnCreature, Scene = "Nest", ObjectPath = place, PartCount = part
        };
    }

    private static void PendingDeathsOnHandoff() {
        var save = new CoopSave(1);
        var host = new ClientPlayerData(0, "host", "Nest", "host");
        var wave = new GameObject { WaitingForWave = true };
        var cage = new GameObject { CagesPlayer = true };
        var gone = Death(wave, "wave", 1);
        var died = Death(cage, "cage", 2);
        save.QueueCreatureStep(new GameObject(), host);
        save.QueueDeath(wave, host, gone);
        save.QueueDeath(cage, host, died);
        var played = new List<(ClientPlayerData, CoopSaveUpdate)>();
        save.OnCreatureWord = (player, word) => {
            played.Add((player, word));
            if (played.Count == 1) {
                save.TickDeaths();
            }
        };

        save.OnBecomeSceneHost();
        save.TickDeaths();
        Expect(!save.HasCreatureSteps && played.Count == 0, "Handoff played an old step or a blocked death.");
        wave.WaitingForWave = false;
        save.TickDeaths();
        Expect(played.SequenceEqual([(host, gone)]), "Handoff lost the pending removal when the wave started.");
        cage.CagesPlayer = false;
        save.TickDeaths();
        save.TickDeaths();
        Expect(played.SequenceEqual([(host, gone), (host, died)]), "A death after release was lost or replayed twice.");
    }

    private static void ResetDuringDeath(bool stayInRoom) {
        var save = new CoopSave(1);
        var first = new GameObject();
        var next = new GameObject();
        save.QueueDeath(first, save.Self, Death(first, "first", 2));
        save.QueueDeath(next, save.Self, Death(next, "next", 2));
        var calls = 0;
        save.OnCreatureWord = (_, _) => {
            calls++;
            if (stayInRoom) {
                save.OnBecomeSceneHost();
            } else {
                save.LeaveSummonRoom();
            }
        };
        save.TickDeaths();
        Expect(calls == 1, "The previous replay continued after a reset in a death callback.");
        save.TickDeaths();
        Expect(calls == (stayInRoom ? 2 : 1), "Only a same-room handoff should retain the second death.");
    }

    private static void ReplacedCreature() {
        var save = new CoopSave(1);
        var original = new GameObject();
        save.QueueDeath(original, save.Self, Death(original, "reused", 2));
        OwnCreatures.Summons[("Nest", "reused")] = new GameObject();
        save.OnCreatureWord = (_, _) => throw new InvalidOperationException("A death followed a path to another creature.");
        save.TickDeaths();
        OwnCreatures.Summons[("Nest", "reused")] = original;
        save.TickDeaths();
    }

    private static void PendingLives() {
        var first = new CoopSave(1);
        var second = new CoopSave(2);
        var host = new CoopSave(3);
        var newcomer = new CoopSave(4);
        host.Connect(first);
        host.Connect(second);
        var failures = new List<string>();
        foreach (var stale in new[] { true, false }) {
            var health = new HealthManager();
            var creature = health.gameObject;
            var place = stale ? "old" : "new";
            OwnCreatures.SetDeaths(creature, 1);
            creature.WaitingForWave = true;
            CoopSaveUpdate Word(ulong life, int strike) {
                var word = Death(creature, place, 2);
                word.Sequence = life;
                word.Amounts = [strike, 11, 12];
                word.Values = [3, 4, -1, 15, 12, 8, 2, 1, 1, 1];
                return word;
            }
            host.DeferDeath(first, health, Word(stale ? 1UL : 2UL, 5));
            host.OnBecomeSceneHost();
            host.DeferDeath(second, health, Word(2, 17));
            if (!host.SendEntryDeath(newcomer, creature, "Nest", place) || !host.Sent.TryDequeue(out var late) ||
                late.TargetId != newcomer.Self.Id || late.PartCount != 2 || late.Key != 2 || late.Sequence != 2 ||
                late.Part != ushort.MaxValue - 1 || late.Amounts.Count > 0 ||
                !late.Values.SequenceEqual([3f, 4f, -1f, 15f, 0f, 0f])) {
                failures.Add($"{place} no reward-free entry death");
            }
            var played = 0;
            host.OnCreatureWord = (player, word) => {
                if (word.Key != 0 || word.Amounts.Count != 3) failures.Add("Entry mutated a participant's death.");
                if (host.ReceiveDeath(player == first.Self ? first : second, health, word)) played++;
            };
            creature.WaitingForWave = false;
            host.TickDeaths();
            host.TickDeaths();
            if (played != 1 || OwnCreatures.DeathsOf(creature) != 2) failures.Add($"{place} lost death 2");
            if (!host.SkipStrike(first, health, 5) || !host.SkipStrike(second, health, 17)) {
                failures.Add($"{place} lost a queued lethal strike");
            }
            if (host.SendEntryDeath(newcomer, creature, "Nest", place)) failures.Add("Completed death still queued.");
        }
        Expect(failures.Count == 0, string.Join(", ", failures));
    }

    private static void PendingDeathSnapshots() {
        var save = new CoopSave(1);
        var sender = new CoopSave(2);
        var late = new CoopSave(3);
        save.Connect(sender);
        foreach (var (part, key) in new[] { (1, 0), (2, 1), (2, 2) }) {
            var health = new HealthManager();
            var creature = health.gameObject;
            creature.CagesPlayer = true;
            var word = Death(creature, "cage", (ushort) part);
            word.Key = (ulong) key;
            word.Sequence = 3;
            word.Values = [0, 0, -1, 90, 0, 0];
            save.DeferDeath(sender, health, word);
            save.OnBecomeSceneHost();
            Expect(save.SendEntryDeath(late, creature, "Nest", "cage") && save.Sent.TryDequeue(out var snapshot) &&
                snapshot.TargetId == 3 && (key == 2 ? snapshot.PartCount == 2 && snapshot.Key == 2 :
                    snapshot.PartCount == 1), "A pending removal and a reviving corpse need different snapshots.");
            save.LeaveSummonRoom();
            Expect(!save.SendEntryDeath(late, creature, "Nest", "cage"), "An entry death crossed a room reset.");
        }
        var enemy = new HealthManager();
        var body = enemy.gameObject;
        body.WaitingForWave = true;
        foreach (var number in new[] { 1, 2, 1 }) {
            var word = Death(body, "wave", 2);
            word.Sequence = (ulong) number;
            word.Amounts = [number];
            save.DeferDeath(sender, enemy, word);
        }
        body.WaitingForWave = false;
        var seen = new List<ulong>();
        save.OnCreatureWord = (_, word) => seen.Add(word.Sequence);
        save.TickDeaths();
        Expect(seen.SequenceEqual([2UL]), "A late notification displaced the newer pending death.");
        save.LeaveSummonRoom();
        Expect(!save.SkipStrike(sender, enemy, 2), "Fatal strike remembered across a scene change.");
    }

    private static void WaveOpensBetweenDeaths() {
        var save = new CoopSave(3);
        var first = new CoopSave(1);
        var second = new CoopSave(2);
        var health = new HealthManager();
        var creature = health.gameObject;
        creature.WaitingForWave = true;
        var next = Death(creature, "wave-opens", 2);
        next.Sequence = 2;
        next.Amounts = [47];
        save.DeferDeath(first, health, next);
        creature.WaitingForWave = false;
        var old = Death(creature, "wave-opens", 2);
        old.Sequence = 1;
        old.Amounts = [36];
        Expect(save.DeferDeath(second, health, old) && save.SkipStrike(second, health, 36),
            "An older death bypassed the queue the moment the wave opened.");
        save.OnCreatureWord = (_, word) => save.ReceiveDeath(first, health, word);
        save.TickDeaths();
        Expect(OwnCreatures.DeathsOf(creature) == 2, "The pending life did not resume.");
    }

    private static void ResetDuringEntry() {
        foreach (var reset in new[] { "promote", "leave", "death" }) {
            var save = new CoopSave(1);
            var sender = new CoopSave(2);
            var one = new GameObject();
            var next = new HealthManager();
            save.QueueCreatureStep(one, sender.Self);
            if (reset != "death") save.QueueCreatureStep(one, sender.Self);
            save.QueueCreatureStep(next.gameObject, sender.Self);
            var calls = 0;
            save.OnCreatureWord = (_, _) => {
                if (++calls != 1) return;
                if (reset == "promote") save.OnBecomeSceneHost();
                else if (reset == "leave") save.LeaveSummonRoom();
                else {
                    next.gameObject.CagesPlayer = true;
                    save.DeferDeath(sender, next, Death(next.gameObject, "catch", 1));
                }
            };
            save.TickCreatureSteps();
            Expect(calls == 1 && !save.HasCreatureSteps, $"Entry continued after {reset}: {calls} steps.");
        }
    }

    private static void NewDeathDuringRevival() {
        var save = new CoopSave(1);
        var sender = new CoopSave(2);
        var health = new HealthManager { isDead = true };
        var creature = health.gameObject;
        creature.Revives = true;
        OwnCreatures.TakeDeath(creature, 1);
        var next = Death(creature, "refill", 2);
        next.Sequence = 2;
        next.Amounts = [77];
        save.DeferDeath(sender, health, next);
        var calls = 0;
        save.OnCreatureWord = (_, word) => {
            if (save.ReceiveDeath(sender, health, word)) calls++;
        };
        save.TickDeaths();
        Expect(calls == 0, "The next life started before the previous death ended.");
        health.isDead = false;
        OwnCreatures.MarkAlive(creature);
        save.TickDeaths();
        Expect(calls == 1 && OwnCreatures.DeathsOf(creature) == 2, "A second death was lost during revival.");
    }

    private static void DeathBeforeHealthStartup() {
        var failures = new List<string>();
        foreach (var start in new[] { "before-entry", "before-death", "after-death" }) {
            foreach (var deathKey in new[] { 0UL, 2UL }) {
                var save = new CoopSave(1);
                var sender = new CoopSave(2);
                var health = new HealthManager { hp = 100, hasSpecialDeath = true };
                var creature = health.gameObject;
                creature.WaitingForWave = true;
                var death = Death(creature, "early-death", 2);
                death.Sequence = 1;
                death.Key = deathKey;
                death.Part = ThrownThings.NoPlayer;
                death.Values = deathKey == 0 ? [1, 2, 1, 0, 0, 0, 1, 0, 0, 1] : [1, 2, 1, 0, 0, 0];
                health.hasStarted = start == "before-entry";
                OwnLosses.TakeSet(health, 4, 50, null);
                OwnLosses.TakeOff(health, 5, 5);
                Expect(save.DeferDeath(sender, health, death), "The death did not wait for the arena wave.");
                save.OnBecomeSceneHost();
                var played = 0;
                save.OnCreatureWord = (_, word) => {
                    if (!save.ReceiveDeath(sender, health, word)) return;
                    played++;
                };
                health.hasStarted = start != "after-death";
                creature.WaitingForWave = false;
                save.TickDeaths();
                var atDeath = OwnLosses.SnapshotOf(health);
                Expect(atDeath == OwnLosses.SnapshotOf(health), "Repeated corpse snapshots consumed queued health.");
                health.hasStarted = true;
                OwnLosses.UpdateStarting();
                OwnLosses.BeforeDamage(health);
                OwnLosses.PutBack(health, 50);
                if (played != 1 || health.hp != 0 || atDeath != (4, 0) || !OwnCreatures.IsMarkedDead(creature)) {
                    failures.Add($"start={start}, key={deathKey}, plays={played}, snapshot={atDeath}, hp={health.hp}");
                }
                OwnCreatures.MarkAlive(creature);
                health.hp = 80;
                var sent = OwnLosses.SetAnew(health, "Revive", true);
                Expect(sent == 80 && health.hp == 75 && OwnLosses.SetsOf(health) == 5,
                    "A valid revival must preserve the next phase's damage.");
                Expect(!save.ReceiveDeath(sender, health, death) && health.hp == 75,
                    "An old death was applied again after revival.");
            }
        }
        var revived = new HealthManager { hp = 100, hasSpecialDeath = true };
        OwnLosses.TakeSet(revived, 4, 50, null);
        OwnLosses.ApplyDeath(revived, 1);
        OwnLosses.TakeSet(revived, 5, 80, "Refill");
        OwnLosses.TakeOff(revived, 7, 5);
        revived.hasStarted = true;
        OwnLosses.UpdateStarting();
        Expect(revived.hp == 73 && OwnLosses.SetsOf(revived) == 5, "Death discarded a later refill and its damage.");
        foreach (var refillFirst in new[] { true, false }) {
            foreach (var running in new[] { false, true }) {
                var room = new CoopSave(1);
                var peer = new CoopSave(2);
                var target = new HealthManager { hp = 100, hasStarted = running, hasSpecialDeath = true };
                var creature = target.gameObject;
                creature.WaitingForWave = true;
                var word = Death(creature, "refill-order", 2);
                word.Sequence = 1;
                word.Values = [1, 2, 1, 0, 0, 0, 1, 0, 0, 1];
                OwnLosses.TakeSet(target, 4, 50, null);
                if (refillFirst) OwnLosses.TakeSet(target, 5, 80, "Refill");
                room.DeferDeath(peer, target, word);
                if (!refillFirst) OwnLosses.TakeSet(target, 5, 80, "Refill");
                OwnLosses.TakeOff(target, 7, 5);
                room.OnCreatureWord = (_, death) => room.ReceiveDeath(peer, target, death);
                creature.WaitingForWave = false;
                room.TickDeaths();
                target.hasStarted = true;
                OwnLosses.BeforeDamage(target);
                OwnLosses.UpdateStarting();
                if (target.hp != (refillFirst ? 0 : 73) || OwnLosses.SetsOf(target) != 5) {
                    failures.Add($"refillFirst={refillFirst}, running={running}, hp={target.hp}");
                }
            }
        }
        var reset = new HealthManager { hp = 100 };
        OwnLosses.TakeSet(reset, 4, 50, null);
        OwnLosses.ApplyDeath(reset, 1);
        OwnLosses.Clear();
        reset.hasStarted = true;
        reset.hp = 100;
        OwnLosses.UpdateStarting();
        Expect(OwnLosses.SnapshotOf(reset) == (0, 100), "Old corpse health survived a room reset.");
        Expect(failures.Count == 0, "A previous health snapshot undid a death: " + string.Join("; ", failures));
    }

    private static void DeathCountAtEntry() {
        var target = new GameObject();
        OwnCreatures.SetDeaths(target, 1);
        Expect(OwnCreatures.TakeDeath(target, 2), "The next death must advance the life.");
        OwnCreatures.SetDeaths(target, 1);
        Expect(OwnCreatures.DeathsOf(target) == 2 && !OwnCreatures.TakeDeath(target, 2),
            "An old entry snapshot allowed the second death to play twice.");
        OwnCreatures.SetDeaths(target, 4);
        Expect(OwnCreatures.DeathsOf(target) == 4 && OwnCreatures.TakeDeath(target, 5),
            "An entrant could not catch up with a later life.");
    }

    private static void DeferredLifeOrdering() {
        var failures = new List<string>();
        foreach (var leads in new[] { false, true }) {
            foreach (var timing in new[] { "before-start", "during-death", "after-update" }) {
                var twice = new HealthManager { hp = 100, hasStarted = timing != "before-start" };
                OwnLosses.TakeSet(twice, 4, 50, null);
                OwnLosses.WaitForDeath(twice, 1);
                OwnLosses.TakeSet(twice, 5, 80, "Control/Refill");
                OwnLosses.TakeOff(twice, 7, 5);
                OwnLosses.ApplyDeath(twice, 1);
                if (timing == "after-update") OwnLosses.UpdateStarting();
                twice.hp = 80;
                var first = OwnLosses.SetAnew(twice, "Control/Refill", leads);
                if (first != null || OwnLosses.SnapshotOf(twice) != (5, 73)) {
                    failures.Add($"first leads={leads} {timing} {OwnLosses.SnapshotOf(twice)} sent={first}");
                }
                twice.hasStarted = true;
                OwnLosses.UpdateStarting();
                if (twice.hp != 73) failures.Add($"restored {timing} {twice.hp}");
                twice.hp = 80;
                var second = OwnLosses.SetAnew(twice, "Control/Refill", leads);
                if (twice.hp != 80 || second != (leads ? 80 : (int?) null) || OwnLosses.SetsOf(twice) != (leads ? 6 : 5)) {
                    failures.Add($"second leads={leads} {timing} {OwnLosses.SnapshotOf(twice)} sent={second}");
                }
            }
        }
        foreach (var scenario in new[] { "summon", "replace", "early", "running" }) {
            var host = new CoopSave(1);
            var sender = new CoopSave(2);
            var entrant = new CoopSave(3);
            var health = new HealthManager { hp = 100, hasSpecialDeath = true, hasStarted = scenario == "running" };
            var creature = health.gameObject;
            var path = "%" + scenario;
            var control = creature.AddMachine("Control");
            var death = Death(creature, path, 2);
            death.Sequence = 1;
            death.Key = scenario == "replace" ? 2UL : 0UL;
            death.Values = [1, 2, 1, 0, 0, 0, 1, 0, 0, 1];
            var refill = Death(creature, path, 25);
            refill.Key = 5;
            refill.FsmName = "Control";
            refill.StateName = "Refill";
            refill.Amounts = [80];
            OwnLosses.TakeSet(health, 4, 50, null);
            creature.WaitingForWave = true;
            if (scenario == "summon") {
                Expect(host.DeferSummon(sender, death) && host.DeferSummon(sender, refill),
                    "The two messages must wait for the same summon.");
            } else {
                host.DeferDeath(sender, health, death);
                if (scenario == "early") {
                    health.hp = 80;
                    OwnLosses.SetAnew(health, "Control/Refill", false);
                }
                OwnLosses.TakeSet(health, 5, 80, "Control/Refill");
            }
            host.OnBecomeSceneHost();
            OwnLosses.TakeOff(health, 7, 5);
            if (scenario == "replace") {
                var real = Death(creature, path, 2);
                real.Sequence = 1;
                real.Values = [.. death.Values];
                host.DeferDeath(sender, health, real);
            }
            if (!host.SendEntryDeath(entrant, creature, "Nest", path) || host.Sent.Count != 2 ||
                host.Sent.Dequeue() is not { PartCount: 2, Key: 2, Sequence: 1 } corpse ||
                host.Sent.Dequeue() is not { PartCount: 25, Key: 5, Amounts: [73], TargetId: 3 } snapshot) {
                failures.Add($"{scenario} incomplete entry");
            } else {
                var newcomer = new HealthManager { hp = 100, hasStarted = true, hasSpecialDeath = true };
                OwnCreatures.Summons[("Nest", path)] = newcomer.gameObject;
                Expect(entrant.ReceiveDeath(host, newcomer, corpse), "Entry death did not play.");
                OwnLosses.TakeOff(newcomer, 7, 5);
                entrant.ReceiveSummon(snapshot);
                if (newcomer.hp != 73) failures.Add($"{scenario} entry {newcomer.hp}");
                OwnLosses.TakeOff(newcomer, 3, 5);
                newcomer.hp = 80;
                OwnLosses.SetAnew(newcomer, "Control/Refill", false);
                if (newcomer.hp != 70) failures.Add($"{scenario} entry refill {newcomer.hp}");
                entrant.ReceiveSummon(snapshot);
                newcomer.hp = 80;
                if (OwnLosses.SetAnew(newcomer, "Control/Refill", true) != 80) {
                    failures.Add($"{scenario} repeated entry rearmed a consumed step");
                }
                entrant.ReceiveSummon(snapshot);
                if (OwnLosses.SnapshotOf(newcomer) != (6, 80)) failures.Add($"{scenario} phase regressed");
                var nextDeath = Death(newcomer.gameObject, path, 2);
                nextDeath.Sequence = 2;
                Expect(entrant.ReceiveDeath(host, newcomer, nextDeath), "Second death did not play.");
                Expect(!entrant.ReceiveDeath(host, newcomer, corpse), "Entry corpse replayed over the second death.");
                entrant.ReceiveSummon(snapshot);
                if (newcomer.hp != 0) failures.Add($"{scenario} resurrected from a stale snapshot");
                var queued = new HealthManager { hp = 30, hasStarted = true };
                OwnCreatures.Summons[("Nest", path)] = queued.gameObject;
                queued.gameObject.WaitingForWave = true;
                Expect(entrant.DeferDeath(host, queued, nextDeath), "The next wave did not wait.");
                entrant.ReceiveSummon(snapshot);
                if (queued.hp != 30) failures.Add($"{scenario} overwrote a later pending death");
                OwnCreatures.Summons[("Nest", path)] = creature;
            }
            control.Fsm.ActiveState = new HutongGames.PlayMaker.FsmState("Idle");
            host.OnCreatureWord = (_, word) => {
                if (!host.DeferDeath(sender, health, word)) host.ReceiveDeath(sender, health, word);
            };
            host.TickSummons();
            creature.WaitingForWave = false;
            host.TickDeaths();
            var projected = OwnLosses.SnapshotOf(health);
            health.hasStarted = true;
            OwnLosses.UpdateStarting();
            OwnLosses.UpdateStarting();
            if (projected != (5, 73) || health.hp != 73 || OwnCreatures.DeathsOf(creature) != 1) {
                failures.Add($"{scenario} projected={projected} after={health.hp}");
            }
        }
        Expect(failures.Count == 0, string.Join(", ", failures));
    }

    private static void TwoDeathsBeforeStartup() {
        var host = new CoopSave(1);
        var sender = new CoopSave(2);
        var health = new HealthManager { hasStarted = true, hasSpecialDeath = true, hp = 100 };
        var creature = health.gameObject;
        var control = creature.AddMachine("Control");
        const string path = "%two-lives";
        for (ulong number = 1; number <= 2; number++) {
            var death = Death(creature, path, 2);
            death.Sequence = number;
            var refill = Death(creature, path, 25);
            refill.Key = number + 4;
            refill.FsmName = "Control";
            refill.StateName = "Refill";
            refill.Amounts = [80];
            Expect(host.DeferSummon(sender, death) && host.DeferSummon(sender, refill),
                "Deaths and refills should wait for the summon.");
        }
        host.OnBecomeSceneHost();
        OwnLosses.TakeOff(health, 7, 6);
        control.Fsm.ActiveState = new HutongGames.PlayMaker.FsmState("Idle");
        var sent = 0;
        host.OnCreatureWord = (_, word) => {
            if (!host.ReceiveDeath(sender, health, word)) return;
            health.hp = 80;
            if (OwnLosses.SetAnew(health, "Control/Refill", true) != null) sent++;
            OwnCreatures.MarkAlive(creature);
        };
        host.TickSummons();
        OwnLosses.UpdateStarting();
        Expect(sent == 0 && OwnCreatures.DeathsOf(creature) == 2 && OwnLosses.SnapshotOf(health) == (6, 73),
            $"Two queued lives produced {OwnLosses.SnapshotOf(health)} and {sent} extra refills.");
    }

    private static void EntryBeforeNativeRefill() {
        var failures = new List<string>();
        foreach (var timing in new[] { "before", "after", "corpse", "alive", "consumed" }) {
            var host = new HealthManager { hasStarted = true, hp = 50 };
            var peer = new HealthManager { hasStarted = true, hp = 50 };
            var client = new CoopSave(3);
            var path = "%late-" + timing;
            OwnCreatures.Summons[("Nest", path)] = host.gameObject;
            var died = timing is "corpse" or "alive";
            if (died) OwnLosses.WaitForDeath(host, 1);
            OwnLosses.TakeSet(host, 5, 80, "Control/Refill");
            OwnLosses.TakeOff(host, 7, 5);
            if (died) {
                OwnCreatures.TakeDeath(host.gameObject, 1);
                OwnLosses.ApplyDeath(host, 1);
                OwnLosses.UpdateStarting();
                host.isDead = timing == "corpse";
                OwnCreatures.TakeDeath(peer.gameObject, 1);
                OwnLosses.ApplyDeath(peer, 1);
            } else {
                OwnLosses.TakeSet(peer, 5, 80, "Control/Refill");
                OwnLosses.TakeOff(peer, 7, 5);
            }
            if (timing == "after") Refill(host, false);
            if (timing == "consumed") Refill(peer, false);
            var snapshot = CoopSave.EntryHealthOf(host);
            if (snapshot == null) {
                failures.Add($"{timing} no health");
                continue;
            }
            OwnCreatures.Summons[("Nest", path)] = peer.gameObject;
            client.ReceiveSummon(snapshot);
            if (timing != "after") Refill(host, true);
            Refill(peer, false);
            if (host.hp != 73 || peer.hp != (timing == "consumed" ? 80 : 73)) {
                failures.Add($"{timing} {host.hp}/{peer.hp}");
            }
        }
        Expect(failures.Count == 0, string.Join(", ", failures));

        static void Refill(HealthManager health, bool leads) {
            health.hp = 80;
            OwnLosses.SetAnew(health, "Control/Refill", leads);
        }
    }

    private static void Expect(bool condition, string message) {
        if (!condition) {
            throw new InvalidOperationException(message);
        }
    }
}
