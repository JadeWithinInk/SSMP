using System;
using GlobalEnums;
using HutongGames.PlayMaker;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopSave {
    private readonly TwinCocoon _twin = new();
    private Fsm? _twinBind;

    private void ObserveTwinBind(Action<FsmState> orig, FsmState state) {
        var bind = state.Fsm;
        var start = state.Name == "Bind Start";
        var hero = HeroController.SilentInstance;
        if (!start && (_twinBind != bind || !_twin.Binding) || hero == null ||
            bind.GameObject != hero.gameObject || PlayerData.instance is not { } data) {
            orig(state);
            return;
        }
        var health = data.health;
        var silk = data.silk;
        var skipped = !start && bind.Variables.FindFsmBool("Skip Heal") is not { Value: false };
        orig(state);
        try {
            if (!ComboReady || data != PlayerData.instance || data.IsAnyCursed || data.health <= 0) return;
            if (start) {
                if (_twin.Binding) UpdateCombo(_twin.Serial, ComboAction.Cancel);
                _twin.Start(data.silk < silk && !hero.cState.isMaggoted && !data.disableSilkAbilities
                    ? StartCombo(ComboAction.Bind) : 0);
                _twinBind = _twin.Binding ? bind : null;
                return;
            }
            var serial = _twin.Serial;
            _twinBind = null;
            if (_twin.Finish(skipped, health, data.health, data.CurrentMaxHealth, Time.unscaledTime) is { } result)
                UpdateCombo(serial, result);
        } catch (Exception error) {
            ClearTwinCocoon();
            Logger.Warn($"Twin bind skipped: {error}");
        }
    }

    private void ArmTwinCocoon(ulong serial, bool protectedHere) => _twin.Arm(serial, protectedHere);

    private void EndTwinCocoon(ulong serial, bool heal, bool blue) {
        if (serial == 0) return;
        if (serial == _twin.Serial) _twinBind = null;
        if (!heal || !ComboReady || PlayerData.instance is not { IsAnyCursed: false } data) {
            _twin.End(serial, false, false, 0, 0, Time.unscaledTime);
            return;
        }
        var bonus = _twin.End(serial, heal, blue, data.health, data.CurrentMaxHealth, Time.unscaledTime);
        if (bonus.Heal) HeroController.instance.AddHealth(1);
        if (bonus.Blue) global::GameManager.instance.AddBlueHealthQueued();
        if (bonus.Heal || bonus.Blue) _vitalsNext = _vitalsRefresh = 0f;
    }

    private void TickTwinCocoon() {
        _twin.Expire(Time.unscaledTime);
        if (!_twin.Binding) return;
        if (ComboReady && _aidCast == null && _twinBind is { } bind && bind.GameObject == HeroController.instance.gameObject &&
            bind.ActiveStateName is not ("Idle" or "Cooldown" or "End Bind" or "Cancel Frame" or "Cancel All" or
                "Witch Binding?" or "Leave Scene Bind?") && !PlayerData.instance.IsAnyCursed) return;
        var serial = _twin.Serial;
        _twin.Start(0);
        _twinBind = null;
        UpdateCombo(serial, ComboAction.Cancel);
    }

    private void ClearTwinCocoon() {
        _twin.Clear();
        _twinBind = null;
    }

    private bool TryTwinBlock(HeroController hero, GameObject source, int amount, HazardType hazard,
        DamagePropertyFlags flags) {
        try {
            if (!_twin.Binding || hazard != HazardType.ENEMY || amount <= 0 || (flags & DamagePropertyFlags.Self) != 0 ||
                hero != HeroController.SilentInstance || source == null || !ComboReady || _aidCast != null ||
                !source.TryGetComponent<DamageHero>(out var hit) || !hit.isActiveAndEnabled || hit.damageDealt != amount ||
                hit.hazardType != hazard || !hero.CanTakeDamage() || hero.damageMode != DamageMode.FULL_DAMAGE ||
                hero.IsParrying() || hero.WillDoBellBindHit() ||
                !hero.cState.isBinding && _twinBind?.Variables.FindFsmBool("Is Binding") is not { Value: true })
                return false;
            if (!_twin.Block(hit, Time.unscaledTime, _guardActivationHook != null, out var spent)) return false;
            if (!spent) return true;
        } catch (Exception error) {
            Logger.Warn($"Twin shield skipped: {error}");
            return false;
        }
        try {
            UpdateCombo(_twin.Serial, ComboAction.Block);
        } catch (Exception error) {
            Logger.Warn($"Twin shield impact skipped: {error}");
        }
        return true;
    }
}
