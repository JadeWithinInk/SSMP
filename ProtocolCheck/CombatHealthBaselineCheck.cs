using SSMP.Game.Client.Entity;

namespace ProtocolCheck;

internal static class CombatHealthBaselineCheck {
    internal static void Run() {
        try {
            SimultaneousLethalLosses();
            HalfHealthOnJoin(started: true);
            HalfHealthOnJoin(started: false);
            LossBetweenStartAndUpdate();
            FirstLocalHit();
            HandoffBeforeFirstUpdate();
        } finally {
            OwnLosses.Clear();
        }
        Console.WriteLine("Combat health baseline passed: concurrent lethal losses, half-health snapshots before/after spawn and phase changes.");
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
