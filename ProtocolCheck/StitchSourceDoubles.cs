extern alias production;

global using CoopHitKind = production::SSMP.Networking.Packet.Data.CoopHitKind;

using GlobalEnums;
using HutongGames.PlayMaker;
using UnityEngine;
using Packet = production::SSMP.Networking.Packet.Packet;

namespace SSMP.Logging {
    internal static class Diag {
        internal static void Log(string line) { }
        internal static string HeroClip() => "Parry Clash";
    }
}

namespace UnityEngine.SceneManagement {
    internal static class SceneManager {
        internal static Scene GetActiveScene() => default;
    }
}

namespace GlobalEnums {
    internal enum FreezeMomentTypes { BossStun = 4 }
    internal enum PhysLayers { ENEMIES = 11, PROJECTILES = 12, ENEMY_ATTACK = 22 }
    internal enum HazardType { ENEMY = 1, SPIKES = 2 }
}

internal sealed class FireballProjectile;

namespace UnityEngine {
    internal sealed partial class GameObject {
        internal bool HitstopTarget { get; set; }
        internal bool Personal { get; set; }
        internal bool Untracked { get; set; }
        internal bool Frozen { get; set; }
        internal bool Tween { get; set; }
        internal int layer { get; set; }
        internal bool Thrown { get; set; }
        internal FireballProjectile? Fireball { get; set; }
    }
}

namespace SSMP.Game.Client.Entity {
    internal static partial class OwnCreatures {
        internal static Func<GameObject, int>? VisitOf => _ => 1;
        internal static GameObject? OwningHealth(HealthManager health) => health.gameObject.Untracked ? null : health.gameObject;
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
        internal static bool Contains(GameObject creature) => creature.Personal;
    }

    internal partial class CoopHits {
        private sealed class Still {
            private readonly GameObject _owner;
            internal Still(GameObject owner) {
                _owner = owner;
                owner.Frozen = true;
            }
            internal static bool HasTween(GameObject owner) => owner.Tween;
            internal void LetGo() => _owner.Frozen = false;
        }
        private sealed class TestClashClock {
            internal uint RunId => 9;
            internal float? ClashClockOffset(ushort player, uint run) => run == RunId ? 0f : null;
        }
        private readonly TestClashClock _attackCheck = new();
        internal bool LocalHitstop { get; set; } = true;
        private bool _localClashHitstop() => LocalHitstop;
        private bool KeepsClashLocal => LocalHitstop && HasMembers;
        internal readonly Queue<CoopHitUpdate> Freezes = new();
        internal GameObject? PeerCreature;
        private GameObject? FindPlace(CoopHitUpdate hit) => PeerCreature?.name == hit.Path ? PeerCreature : null;
        private static bool TryGetPlace(GameObject owner, out string scene, out string path) {
            scene = owner.scene.name;
            path = owner.name;
            return owner.HitstopTarget;
        }
        private bool SendToRoomMembers(CoopHitUpdate hit) {
            hit.PlayerId = 1;
            hit.TargetId = 2;
            var payload = new Packet();
            hit.WriteData(payload);
            var received = new CoopHitUpdate();
            received.ReadData(new Packet(payload.ToArray()));
            Freezes.Enqueue(received);
            return true;
        }
        internal void ReceiveFreeze(CoopHitUpdate hit) => FreezeAsTold(hit);
        internal void ApplyFreezes() => UpdateCreatureHitstops();
        internal void LeaveAttack(Fsm fsm) => ReleaseBeforeCreatureStep(fsm);
        internal float? HoldUntil(GameObject actor) => _clashHolds.GetValueOrDefault(actor)?.Until;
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
                float down = 0, wait = .25f, up = .1f;
                ApplyLocalHitstop(ref down, ref wait, ref up, 0);
                if (down != 0 || wait != .125f || up != .05f) throw new InvalidOperationException("Changed local hitstop.");
            }, GameManager.instance, FreezeMomentTypes.BossStun, null);
            return observed;
        }
    }
}
