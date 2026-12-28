using System;
using System.Reflection;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;

namespace SSMP.Game.Client.Save;

internal static class RematchRewards {
    internal static void Register(Func<bool> protectedRun, Action<MethodInfo?, Delegate> add) {
        Guard<AutoEquipTool>();
        Guard<SpawnPowerUpGetMsg>();
        Guard<SpawnSkillGetMsg>();

        void Guard<T>() where T : FsmStateAction {
            var method = typeof(T).GetMethod("OnEnter", BindingFlags.Public | BindingFlags.Instance |
                BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            add(method, (Action<T> orig, T self) => {
                if (protectedRun()) self.Finish();
                else orig(self);
            });
        }
    }
}
