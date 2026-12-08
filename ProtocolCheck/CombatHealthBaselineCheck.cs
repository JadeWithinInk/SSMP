using SSMP.Game.Client.Entity;

namespace ProtocolCheck;

internal static class CombatHealthBaselineCheck {
    internal static void Run() {
        try {
            SimultaneousLethalLosses();
            HalfHealthOnJoin(started: true);
            HalfHealthOnJoin(started: false);
        } finally {
            OwnLosses.Clear();
        }
        Console.WriteLine("Combat health baseline passed: concurrent lethal losses, half-health snapshots before/after spawn and phase changes.");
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
