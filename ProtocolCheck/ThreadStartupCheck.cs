using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using SSMP.Networking.Packet.Data;

namespace ProtocolCheck;

internal static class ThreadStartupCheck {
    internal static void Run() {
        var role = OwnCreatures.SceneRole;
        var send = OwnThreads.SendToRoomMembers;
        var scene = SceneData.instance;
        var thirdAct = PlayerData.instance.blackThreadWorld;
        var zone = GameManager.instance.Zone;
        var failures = new List<string>();
        try {
            PlayerData.instance.blackThreadWorld = true;
            Check("outside act three", 21, thirdAct: false);
            Check("unthreaded roll", 21, roll: false);
            Check("local hit while setup waits", 49, waiting: true);
            Check("prewarmed roll", 49);
            Check("prewarmed forced", 49, force: true);
            Check("prewarmed custom", 37, multiplier: 1.6f);
            CheckEarlyDamage();
            CheckPrewarmedHost();
            CheckEntryBeforeSetup();
            CheckInterruptedSetup();
            CrossedFirstStrike(arrived: false);
            CrossedFirstStrike(arrived: true);
            CheckWorld();
            SetBeforeSetup();
            CheckSetDelivery();
        } finally {
            OwnThreads.Clear();
            OwnCreatures.SceneRole = role;
            OwnThreads.SendToRoomMembers = send;
            SceneData.instance = scene;
            PlayerData.instance.blackThreadWorld = thirdAct;
            GameManager.instance.Zone = zone;
        }
        if (failures.Count != 0) throw new InvalidOperationException(string.Join("; ", failures));

        void CheckSetDelivery() {
            foreach (var timing in new[] { "before-start", "waiting", "already-started" }) {
                OwnThreads.Clear();
                OwnLosses.Clear();
                SceneData.instance = new();
                var host = new BlackThreadState { Roll = true };
                var guest = new BlackThreadState { force = timing == "already-started" };
                host.Enable();
                guest.Enable();
                var pose = new CoopSaveUpdate { PartCount = 9, Values = new float[11].ToList() };
                if (!CoopSave.RestoresCreatureEntry(host.gameObject, pose, true) ||
                    CoopSave.RestoresCreatureEntry(new UnityEngine.GameObject(), pose, true) ||
                    CoopSave.RestoresCreatureEntry(host.gameObject, pose, false)) {
                    failures.Add("Entry pose without a health value lost its root or included a part");
                }
                var sent = new List<CoopSaveUpdate>();
                OwnThreads.SendToRoomMembers = sent.Add;
                OwnCreatures.SceneRole = () => false;
                guest.healthManager.hp = 40;
                OwnLosses.SetAnew(guest.healthManager, "Control/Activate", false);
                if (timing != "before-start") guest.Start();
                OwnCreatures.SceneRole = () => true;
                host.healthManager.hp = 40;
                var initial = OwnLosses.SetAnew(host.healthManager, "Control/Activate", true);
                var set = new CoopSaveUpdate {
                    PartCount = 25, FsmName = "Control", StateName = "Activate",
                    Key = OwnLosses.SetsOf(host.healthManager), Amounts = [initial!.Value]
                };
                if (!OwnThreads.DeferInitialSet(host.healthManager, set)) sent.Add(set);
                var hit = Strike(host.healthManager);
                host.Start();
                OwnCreatures.SceneRole = () => false;
                OwnLosses.TakeOff(guest.healthManager, hit.Took, hit.Sets);
                foreach (var word in sent) {
                    if (word.PartCount == 3) OwnThreads.Take(guest.gameObject, word, "A");
                    else OwnLosses.TakeSet(guest.healthManager, (ushort) word.Key, word.Amounts[0], "Control/Activate");
                }
                if (timing == "before-start") guest.Start();
                if (host.healthManager.hp != 73 || guest.healthManager.hp != 73 ||
                    sent is not [{ PartCount: 3 }, { PartCount: 25, Key: 1, Amounts: [80] }]) {
                    failures.Add($"Set before setup {timing} A={host.healthManager.hp} B={guest.healthManager.hp}");
                }
            }
        }

        void CheckWorld() {
            var actor = new BlackThreadState { hasStarted = false, isBlackThreadWorld = false };
            actor.Enable();
            PlayerData.instance.blackThreadWorld = false;
            if (OwnThreads.AwaitingSetup(actor.gameObject)) failures.Add("Ordinary world delayed");
            PlayerData.instance.blackThreadWorld = true;
            GameManager.instance.Zone = GlobalEnums.MapZone.MEMORY;
            if (OwnThreads.AwaitingSetup(actor.gameObject)) failures.Add("Memory delayed");
            GameManager.instance.Zone = GlobalEnums.MapZone.NONE;
            if (!OwnThreads.AwaitingSetup(actor.gameObject)) failures.Add("Missed act three before OnStart");
        }

        void SetBeforeSetup() {
            foreach (var leads in new[] { false, true }) {
                foreach (var order in new[] { "set", "set-hit", "hit-set" }) {
                    OwnThreads.Clear();
                    OwnLosses.Clear();
                    OwnThreads.SendToRoomMembers = null;
                    OwnCreatures.SceneRole = () => leads;
                    var actor = new BlackThreadState { force = true };
                    var health = actor.healthManager;
                    if (order == "hit-set") Strike(health);
                    health.hp = 40;
                    OwnLosses.SetAnew(health, "Control/Activate", leads);
                    if (order == "set-hit") Strike(health);
                    actor.Start();
                    var expected = order == "set-hit" ? 73 : 80;
                    if (health.hp != expected) failures.Add($"{order} leads={leads} expected {expected}, got {health.hp}");
                }
            }
        }

        void CrossedFirstStrike(bool arrived) {
            OwnThreads.Clear();
            OwnLosses.Clear();
            SceneData.instance = new();
            var room = new CoopSave(1);
            var member = new CoopSave(2);
            room.Connect(member);
            room.Role(true);
            var host = new BlackThreadState { Roll = true };
            var guest = new BlackThreadState();
            var at = ("Nest", "%crossed");
            OwnCreatures.Summons[at] = host.gameObject;
            host.Enable();
            room.SendStartup(member, host.gameObject, at.Item1, at.Item2);
            member.Role(false);
            guest.Start();
            var hit = Strike(guest.healthManager);
            room.Role(true);
            if (arrived) OwnLosses.TakeOff(host.healthManager, hit.Took, hit.Sets);
            CoopSaveUpdate? setup = null;
            OwnThreads.SendToRoomMembers = word => setup = word;
            host.Start();
            room.TickCreatureSteps();
            if (!arrived) OwnLosses.TakeOff(host.healthManager, hit.Took, hit.Sets);
            member.Role(false);
            OwnCreatures.Summons[at] = guest.gameObject;
            OwnThreads.Take(guest.gameObject, setup!, "A");
            while (room.Sent.TryDequeue(out var entry)) member.ReceiveSummon(entry);
            if (host.healthManager.hp != 49 || guest.healthManager.hp != 49) {
                failures.Add($"Crossed strike arrived={arrived}, A={host.healthManager.hp}, B={guest.healthManager.hp}");
            }
        }

        void CheckInterruptedSetup() {
            OwnThreads.Clear();
            OwnLosses.Clear();
            OwnThreads.SendToRoomMembers = null;
            OwnCreatures.SceneRole = () => false;
            SceneData.instance = new();
            var waiting = new BlackThreadState();
            waiting.Start();
            OwnCreatures.TakeDeath(waiting.gameObject, 1);
            OwnLosses.ApplyDeath(waiting.healthManager, 1);
            OwnThreads.Take(waiting.gameObject, new CoopSaveUpdate {
                PartCount = OwnThreads.WordPart, Amounts = [OwnThreads.SetupWord, 1, 255]
            }, "A");
            if (waiting.healthManager.hp != 0) failures.Add($"Restored a death to {waiting.healthManager.hp}");

            var struck = new BlackThreadState { force = true };
            Strike(struck.healthManager);
            var interrupted = new InvalidOperationException("Native setup interrupted.");
            try {
                OwnThreads.SetUp(struck, true, (_, _) => throw interrupted);
                failures.Add("Suppressed an interrupted native setup");
            } catch (InvalidOperationException ex) when (ex == interrupted) {
                if (struck.healthManager.hp != 21) failures.Add($"Rolled back damage to {struck.healthManager.hp}");
            }
        }

        void CheckEntryBeforeSetup() {
            foreach (var mode in new[] { "hit", "before-awake", "ordinary", "inactive", "stale", "removed" }) {
                OwnThreads.Clear();
                OwnLosses.Clear();
                SceneData.instance = new();
                OwnThreads.SendToRoomMembers = null;
                var room = new CoopSave(1);
                var member = new CoopSave(2);
                room.Connect(member);
                room.Role(true);
                var actor = new BlackThreadState { Roll = true, isBlackThreadWorld = mode != "ordinary" };
                if (mode != "inactive") actor.Enable();
                actor.hasStarted = mode != "before-awake";
                var path = "%startup-" + mode;
                OwnCreatures.Summons[("Nest", path)] = actor.gameObject;
                Strike(actor.healthManager);
                room.SendStartup(member, actor.gameObject, "Nest", path);
                if (mode is "ordinary" or "inactive") {
                    if (room.Sent.Count != 1) failures.Add($"Unrelated entry delayed: {mode}");
                    continue;
                }
                room.SendStartup(member, actor.gameObject, "Nest", path);
                room.TickCreatureSteps();
                if (room.Sent.Count != 0) failures.Add($"{mode} sent raw HP before setup");
                if (mode == "stale") member.Self.Movement.Enter(new() { OriginalOrder = 9 }, false);
                if (mode == "removed") OwnCreatures.Summons.Remove(("Nest", path));
                actor.Start();
                room.TickCreatureSteps();
                room.TickCreatureSteps();
                if (mode is "hit" or "before-awake") {
                    if (!room.Sent.TryDequeue(out var entry) || entry is not { PartCount: 25, TargetId: 2, Amounts: [49] }) {
                        failures.Add($"{mode} missing final HP");
                    }
                }
                if (room.Sent.Count > 0) failures.Add($"{mode} duplicate or stale entry");
            }
        }

        void CheckPrewarmedHost() {
            OwnThreads.Clear();
            OwnLosses.Clear();
            CoopSaveUpdate? setup = null;
            OwnThreads.SendToRoomMembers = word => setup = word;
            var host = new BlackThreadState { Roll = true };
            var guest = new BlackThreadState();
            SceneData.instance = new();
            OwnCreatures.SceneRole = () => true;
            var early = OwnThreads.WordFor(host.gameObject);
            OwnCreatures.SceneRole = () => false;
            if (early != null) OwnThreads.Take(guest.gameObject, early, "A");
            guest.Start();
            var local = Strike(guest.healthManager);
            OwnCreatures.SceneRole = () => true;
            SceneData.instance = new();
            OwnLosses.TakeOff(host.healthManager, local.Took, local.Sets);
            host.Start();
            OwnCreatures.SceneRole = () => false;
            OwnThreads.Take(guest.gameObject, setup!, "A");
            if (early != null || !host.isThreaded || !guest.isThreaded || host.healthManager.hp != 49 ||
                guest.healthManager.hp != 49 || OwnThreads.WordFor(host.gameObject) == null) {
                failures.Add($"Host prewarm: early={early != null}, A={host.healthManager.hp}, B={guest.healthManager.hp}");
            }
        }

        void CheckEarlyDamage() {
            OwnCreatures.SceneRole = () => false;
            foreach (var mode in new[] { "direct", "before-word", "wait", "heal", "before-health", "owed", "snapshot",
                         "state", "phase", "death", "clamped", "more-than-base", "reset" }) {
                OwnThreads.Clear();
                OwnLosses.Clear();
                SceneData.instance = new();
                var guest = new BlackThreadState();
                var health = guest.healthManager;
                var setup = new CoopSaveUpdate { PartCount = OwnThreads.WordPart, Amounts = [OwnThreads.SetupWord, 1, 255] };
                if (mode == "snapshot") OwnLosses.TakeSet(health, 0, 50, null);
                if (mode == "state") {
                    OwnLosses.PutBack(health, 50);
                    OwnThreads.TookHealth(guest.gameObject);
                }
                if (mode == "phase") OwnLosses.TakeSet(health, 1, 50, "Control/Phase");
                if (mode is "before-health" or "owed") health.hasStarted = false;
                if (mode is not ("before-word" or "wait")) OwnThreads.Take(guest.gameObject, setup, "A");
                if (mode == "direct") Strike(health);
                else OwnLosses.TakeOff(health, mode switch {
                    "clamped" => 1200,
                    "more-than-base" => 35,
                    _ => 7
                }, (ushort) (mode == "phase" ? 1 : 0));
                if (mode == "death") OwnLosses.ApplyDeath(health, 1);
                if (mode == "heal") OwnLosses.TakeOff(health, -3, 0);
                if (mode == "owed") {
                    health.hasStarted = true;
                    OwnLosses.UpdateStarting();
                }
                if (mode == "before-word") OwnThreads.Take(guest.gameObject, setup, "A");
                guest.Start();
                if (mode == "wait") {
                    OwnLosses.TakeOff(health, 3, 0);
                    OwnThreads.Take(guest.gameObject, setup, "A");
                }
                health.hasStarted = true;
                OwnLosses.UpdateStarting();
                OwnLosses.UpdateStarting();
                if (mode == "reset") {
                    guest.isThreaded = false;
                    health.hp = 17;
                    guest.SetupThreaded(false);
                }
                var expected = mode switch {
                    "snapshot" or "state" or "phase" => 43,
                    "heal" => 52,
                    "more-than-base" => 21,
                    "clamped" => -1000,
                    "death" => 0,
                    "wait" => 46,
                    "reset" => 34,
                    _ => 49
                };
                if (health.hp != expected) failures.Add($"{mode} expected {expected} got {health.hp}");
            }
        }

        void Check(string name, int expected, bool thirdAct = true, bool roll = true, bool force = false,
            bool waiting = false, float? multiplier = null) {
            BlackThreadState Creature(bool result) => new() {
                isBlackThreadWorld = thirdAct, force = force, Roll = result,
                useCustomHPMultiplier = multiplier.HasValue, customHPMultiplier = multiplier.GetValueOrDefault()
            };

            OwnThreads.Clear();
            OwnLosses.Clear();
            SceneData.instance = new();
            CoopSaveUpdate? setup = null;
            OwnThreads.SendToRoomMembers = word => setup = word;
            OwnCreatures.SceneRole = () => true;
            var host = Creature(roll);
            var guest = Creature(!roll);
            host.Start();
            if (thirdAct != (setup is { PartCount: 3, Amounts: [0, _, _] })) {
                throw new InvalidOperationException($"Unexpected setup message for {name}.");
            }

            OwnThreads.SendToRoomMembers = null;
            if (waiting) {
                OwnCreatures.SceneRole = () => false;
                guest.Start();
                var hit = Strike(guest.healthManager);
                OwnThreads.Take(guest.gameObject, setup!, "A");
                OwnCreatures.SceneRole = () => true;
                OwnLosses.BeforeDamage(host.healthManager);
                host.healthManager.hp -= OwnLosses.Take(host.healthManager, hit.Took, hit.Sets);
            } else {
                var hit = Strike(host.healthManager);
                OwnCreatures.SceneRole = () => false;
                if (setup != null) OwnThreads.Take(guest.gameObject, setup, "A");
                OwnLosses.TakeOff(guest.healthManager, hit.Took, hit.Sets);
                guest.Start();
            }
            OwnLosses.UpdateStarting();
            var a = host.healthManager.hp;
            var b = guest.healthManager.hp;
            if (a != expected || b != expected || host.isThreaded != guest.isThreaded) {
                failures.Add($"{name}: expected {expected}, A={a}, B={b}");
            }
        }
    }

    private static CoopHitUpdate Strike(HealthManager local) {
        OwnLosses.BeforeDamage(local);
        var hit = new CoopHitUpdate { Took = 7, Sets = OwnLosses.SetsOf(local) };
        OwnLosses.Lose(local, hit.Took);
        local.hp -= hit.Took;
        return hit;
    }
}
