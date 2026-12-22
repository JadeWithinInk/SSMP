extern alias production;

using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SSMP.Networking.Packet.Data;
using UnityEngine;
using Motion = production::SSMP.Game.Client.Save.CreatureMotion;

namespace UnityEngine {
    internal sealed partial class GameObject {
        internal T? GetComponentInChildren<T>() where T : class => null;
        internal GameObject? RunTarget { get; set; }
        internal List<int> RunRolls { get; set; } = [];
    }
}

namespace HutongGames.PlayMaker {
    internal static class FsmTime {
        internal static float RealtimeSinceStartup => Time.unscaledTime;
    }
    internal sealed partial class Fsm {
        internal Action? NativeTransition;
        internal void Event(FsmEvent way) {
            ProcessEvent(way, new FsmEventData { SentByFsm = this });
            NativeTransition?.Invoke();
        }
    }
}

namespace HutongGames.PlayMaker.Actions {
    internal sealed class SetVelocityByScale : FsmStateAction {
        public required FsmOwnerDefault gameObject;
        public bool everyFrame = true;
    }
    internal sealed class GetXDistance : FsmStateAction {
        public required FsmOwnerDefault gameObject;
        public required FsmFloat storeResult;
        public bool everyFrame = true;
    }
    internal sealed class FloatCompare : FsmStateAction {
        public required FsmFloat float1;
        public required FsmEvent lessThan;
        public bool everyFrame = true;
    }
    internal sealed class SetVelocity2d : FsmStateAction {
        public required FsmOwnerDefault gameObject;
        public required FsmFloat x;
        public bool everyFrame { get; set; }
    }
}

namespace SSMP.Game.Client.Save {
    using Fsm = HutongGames.PlayMaker.Fsm;
    internal static class CreatureMotion {
        internal static bool IsStand(string state) => Motion.IsStand(state);
    }
    internal static class SharedDice {
        internal static List<int> RollCounts(GameObject creature) => creature.RunRolls;
        internal static bool SameRollsOf(Fsm fsm, List<int> here, List<int> there) =>
            production::SSMP.Game.Client.Save.FsmRollCounts.SameOwned([5], here, there);
    }
    internal partial class CoopSave {
        private const float OwnCreatureNear = 3f;
        private readonly HashSet<Fsm> _ownWays = [];
        internal bool SiblingFirst { get; set; }
        internal bool RunLocally { get; set; } = true;
        private bool WaitsForSiblingStep(Fsm fsm, ClientPlayerData sender, CoopSaveUpdate step) => SiblingFirst;
        private bool EndsRun(Fsm fsm, string way) => RunLocally;
        private static bool IsAttackWindUp(string name) => Motion.IsAttackWindUp(name);
        private static bool GivenAPlayer(FsmStateAction action) => action is GetXDistance;
        private bool PlaysOwnMove(Fsm fsm) => _ownLeaps.ContainsKey(fsm);
        private static GameObject? AimedAtHere(GameObject actor) => actor.RunTarget;
        private static void TraceRunStop(Fsm fsm, CoopSaveUpdate step, float x, float vx) { }
        internal void RunLocallyAfterHit(Fsm fsm) => _ownWays.Add(fsm);
        internal void OnRunPacket(Fsm fsm, CoopSaveUpdate step) => CatchUpBehind(fsm, step);
        internal void AdvanceRun(Fsm fsm) {
            if (_keptOwnSteps.TryGetValue(fsm, out var queue)) {
                var first = queue.Peek();
                CatchUpBehind(fsm, first.Step, first.Player);
            }
        }
    }
}
