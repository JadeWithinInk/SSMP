using System;
using HutongGames.PlayMaker;
using SSMP.Game.Client.Entity;

namespace SSMP.Game.Client.Save;

internal static partial class SharedDice {
    private static void OnDelayedSpawnEnter(Action<FsmStateAction> orig, FsmStateAction self) {
        if (OwnCreatures.Count == 0 || self.Fsm?.FsmComponent is not { } machine || machine == null ||
            !OwnCreatures.RollsUnderPlace(machine.gameObject) || !DelayedSpawn.IsRandom(self) ||
            self.State?.Actions is not { } actions || Array.Find(actions, DelayedSpawn.IsRandom) is not { } first) {
            orig(self);
            return;
        }

        var owner = machine.gameObject;
        RollByName(owner, OwnCreatures.RollName(owner));
        var named = NamedRollers[owner];
        var firstKey = Identify(first, machine);
        var round = DelayedSpawn.Round(named.Times, firstKey, self == first);
        var slot = self == first ? firstKey : Identify(self, machine);
        var seed = SeedFor(named.Name, named.Table, slot, round, owner);
        ThrownThings.Rolling(seed, EnterCall(orig, self));
        if (Logging.CombatSurvey.Enabled) {
            Logging.Logger.Info(
                $"[CombatFlow] delayed-spawn object='{OwnCreatures.PlaceOf(owner)}' state='{self.State.Name}' " +
                $"slot={Array.IndexOf(actions, self)} round={round} seed={seed}"
            );
        }
    }
}
