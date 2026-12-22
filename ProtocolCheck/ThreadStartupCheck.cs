using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;

namespace ProtocolCheck;

internal static class ThreadStartupCheck {
    internal static void Run() {
        var role = OwnCreatures.SceneRole;
        var send = OwnThreads.SendToRoomMembers;
        var scene = SceneData.instance;
        var failures = new List<string>();
        try {
            Check("outside act three", 21, thirdAct: false);
            Check("unthreaded roll", 21, roll: false);
            Check("local hit while setup waits", 49, waiting: true);
            Check("prewarmed roll", 49);
            Check("prewarmed forced", 49, force: true);
            Check("prewarmed custom", 37, multiplier: 1.6f);
        } finally {
            OwnThreads.Clear();
            OwnCreatures.SceneRole = role;
            OwnThreads.SendToRoomMembers = send;
            SceneData.instance = scene;
        }
        if (failures.Count != 0) throw new InvalidOperationException(string.Join("; ", failures));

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
