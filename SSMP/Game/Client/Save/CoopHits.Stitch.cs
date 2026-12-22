using System;
using GlobalEnums;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SSMP.Game.Client.Entity;
using UnityEngine;

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopHits {
    internal Action<DamageHero>? SuccessfulStitch { get; set; }
    private static GameObject? _parryAttack;
    private uint _clashSequence;
    private (GameObject? Owner, uint Id, FreezeMomentTypes Type)? _localMoment;

    private void OnSwitchState(Action<Fsm, FsmState> orig, Fsm self, FsmState toState) {
        if (toState?.Name != ParryClashState || DirectStitchSource(self, toState) is not { } source) {
            SwitchDuringHit(orig, self, toState!);
            return;
        }

        var previous = _parryAttack;
        var guard = source.canClashTink;
        _parryAttack = source.gameObject;
        try {
            SwitchDuringHit(orig, self, toState);
        } finally {
            _parryAttack = previous;
        }
        if (guard && self.ActiveState == toState && source != null) SuccessfulStitch?.Invoke(source);
    }

    private DamageHero? DirectStitchSource(Fsm skill, FsmState clash) {
        if (_parryAttack != null || _clashAttack != null || _isReplaying || _isMakingRemoteHit || TakesAnothersBlow ||
            skill.ActiveStateName != "Parry Stance" || skill.LastTransition is not { EventName: "PARRIED" } way ||
            way.ToFsmState != clash || !HasMembers) return null;
        var hero = HeroController.SilentInstance;
        if (hero == null || hero.silkSpecialFSM == null || hero.silkSpecialFSM.Fsm != skill ||
            Fsm.EventData is not { SentByFsm: { } sender, SentByState: { } state, SentByAction: { Enabled: true } action } ||
            sender.ActiveState != state || action.Fsm != sender || action.State != state ||
            action is not (SendEventByName { sendEvent.Value: "PARRIED", delay.Value: < .001f } or
                SendEventByNameV2 { sendEvent.Value: "PARRIED", delay.Value: < .001f })) return null;

        var attack = sender.GameObject;
        if (attack == null || !attack.TryGetComponent<DamageHero>(out var source) ||
            CoopSave.AttachedEnemy(source) is not { } enemy) return null;
        if (source.canClashTink) return source;
        return sender.Name == "hornet_multi_wounder" && state.Name == "Cross Stitch Parry" &&
               attack.layer == (int) PhysLayers.ENEMIES && source.damageDealt == 0 &&
               attack.transform.parent == enemy.transform ? source : null;
    }

    private bool TrySendStitch(Action<PlayMakerFSM, string> orig, PlayMakerFSM self, string eventName) {
        if (eventName == "PARRIED" && !_isReplaying && !_isMakingRemoteHit && !TakesAnothersBlow &&
            _parryAttack != null && _parryAttack.TryGetComponent<DamageHero>(out var source) &&
            HeroController.SilentInstance is { } defender && self == defender.silkSpecialFSM &&
            self.ActiveStateName == "Parry Stance") {
            orig(self, eventName);
            if (self.ActiveStateName == ParryClashState) SuccessfulStitch?.Invoke(source);
            return true;
        }
        return false;
    }

    private static void OnCheckParry(
        Action<HeroController, DamageHero?> orig,
        HeroController self,
        DamageHero? attack
    ) {
        var previous = _parryAttack;
        _parryAttack = attack != null ? attack.gameObject : null;
        try {
            orig(self, attack);
        } finally {
            _parryAttack = previous;
        }
    }

    private void PlayLocalHitstop(Action<global::GameManager, FreezeMomentTypes, Action?> orig,
        global::GameManager game, FreezeMomentTypes type, Action? onFinish) {
        var source = _clashAttack != null ? _clashAttack.gameObject : _parryAttack;
        var owner = source != null ? OwnCreatures.Owning(source) : null;
        if (source != null && owner != null && !source.transform.IsChildOf(owner.transform)) {
            owner = null;
        }
        var previous = _localMoment;
        var previousHalf = _halveNextFreezeMoment;
        _halveNextFreezeMoment = true;
        _localMoment = (owner, ++_clashSequence, type);
        try {
            orig(game, type, onFinish);
        } finally {
            _halveNextFreezeMoment = previousHalf;
            _localMoment = previous;
        }
    }
}
