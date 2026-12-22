using GlobalEnums;
using HutongGames.PlayMaker;
using UnityEngine;

namespace GlobalEnums {
    internal enum FreezeMomentTypes { BossStun }
    internal enum PhysLayers { PROJECTILES = 14 }
    internal enum HazardType { ENEMY, SPIKES }
}

internal sealed class FireballProjectile;

namespace UnityEngine {
    internal sealed partial class GameObject {
        internal int layer { get; set; }
        internal bool Thrown { get; set; }
        internal FireballProjectile? Fireball { get; set; }
    }
}

namespace SSMP.Game.Client.Entity {
    internal static partial class OwnCreatures {
        internal static GameObject? OwningHealth(HealthManager health) => health.gameObject;
        internal static bool FightsCreatures(GameObject creature) => false;
    }
}

namespace HutongGames.PlayMaker.Actions {
    internal sealed record EventName(string Value);
    internal sealed class SendEventByName : FsmStateAction {
        internal EventName sendEvent = new("PARRIED");
        internal FsmFloat delay = new("", false);
    }
    internal sealed class SendEventByNameV2 : FsmStateAction {
        internal EventName sendEvent = new("PARRIED");
        internal FsmFloat delay = new("", false);
    }
}

namespace SSMP.Game.Client.Save {
    using Fsm = HutongGames.PlayMaker.Fsm;

    internal static class PersonalPlaces {
        internal static bool Contains(GameObject creature) => false;
    }

    internal partial class CoopHits {
        private const string ParryClashState = "Parry Clash";
        private static DamageHero? _clashAttack;
        private static bool _isReplaying;
        private bool _isMakingRemoteHit;
        private bool _halveNextFreezeMoment;
        internal static bool TakesAnothersBlow { get; set; }
        internal bool HasMembers { get; set; } = true;
        internal GameObject? CurrentStitch => _parryAttack;
        internal bool Restored => _localMoment == null && !_halveNextFreezeMoment && _parryAttack == null;
        internal void PrepareStitch(bool replay = false, bool remote = false, bool another = false, DamageHero? clash = null) {
            _isReplaying = replay;
            _isMakingRemoteHit = remote;
            TakesAnothersBlow = another;
            _clashAttack = clash;
        }
        private static void SwitchDuringHit(Action<Fsm, FsmState> orig, Fsm self, FsmState toState) =>
            orig(self, toState);
        internal void SwitchStitch(Fsm skill, FsmState next, Action<Fsm, FsmState> enter) =>
            OnSwitchState(enter, skill, next);
        internal void CheckStitch(HeroController hero, DamageHero attack, Action enter) {
            OnCheckParry((owner, _) => {
                if (!TrySendStitch((_, _) => enter(), owner.silkSpecialFSM!, "PARRIED")) {
                    throw new InvalidOperationException("The original hero collision path was dropped.");
                }
            }, hero, attack);
        }
        internal (GameObject? Owner, uint Id, bool Half) FreezeStitch() {
            (GameObject? Owner, uint Id, bool Half) observed = default;
            PlayLocalHitstop((_, _, _) => {
                observed = (_localMoment!.Value.Owner, _localMoment.Value.Id, _halveNextFreezeMoment);
            }, GameManager.instance, FreezeMomentTypes.BossStun, null);
            return observed;
        }
    }
}
