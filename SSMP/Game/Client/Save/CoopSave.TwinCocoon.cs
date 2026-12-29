using System;
using System.Collections.Generic;
using GlobalEnums;
using HutongGames.PlayMaker;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopSave {
    private readonly TwinCocoon _twin = new();
    private Fsm? _twinBind;
    private bool _replayingTwinHit;
    private PendingTwinHit? _pendingTwinHit;
    private readonly Dictionary<ushort, BindPreview> _bindPreviews = [];

    private sealed class BindPreview {
        internal BindCue Cue;
        internal float Started, Changed;
        internal SilkComboView? View;
    }

    private bool ShowBindCue(BindCue cue, float at) {
        if (!_bindPreviews.TryGetValue(cue.Owner, out var preview)) {
            _bindPreviews[cue.Owner] = preview = new();
        }
        if (!cue.Follows(preview.Cue)) return false;
        if (cue.Serial != preview.Cue.Serial) preview.Started = at;
        preview.Changed = at;
        preview.Cue = cue;
        if (cue.Action == ComboAction.Cancel) preview.View?.Hide();
        return true;
    }

    private void PublishBindCues(float now) {
        foreach (var cast in _combos.Casts) {
            if (cast.Start.Action != ComboAction.Bind || cast.Used || now - cast.Changed > 1f) continue;
            var cue = new BindCue(cast.Peer, cast.Start.Serial, cast.Healed ? ComboAction.Heal : cast.State);
            if (ShowBindCue(cue, cast.Changed))
                SendToRoomMembers(cue.Packet(_checkKey, _visitRoom, _visit, GuardClock.RunId, ++_comboRevision, cast.Changed));
        }
    }

    private float BindDistanceSquared(ushort first, ushort second) =>
        ComboActor(first, out var a) && ComboActor(second, out var b)
            ? ((Vector2) (a.transform.position - b.transform.position)).sqrMagnitude : float.PositiveInfinity;

    private GameObject? BindTarget(ushort owner, GameObject caster) {
        if (owner != ComboWire.Self) {
            return ComboActor(ComboWire.Self, out var hero) &&
                ((Vector2) (caster.transform.position - hero.transform.position)).sqrMagnitude <= 36f &&
                OpenNeedlePath(caster.transform, hero.transform) ? hero : null;
        }
        GameObject? nearest = null;
        var best = 36f;
        foreach (var peer in _checkedMembers) {
            if (!ActionPeer(peer, out var actor)) continue;
            var distance = ((Vector2) (caster.transform.position - actor.transform.position)).sqrMagnitude;
            if (distance > 36f || !OpenNeedlePath(caster.transform, actor.transform)) continue;
            if (_cross.Joined && !_cross.Suspended && _cross.Peer == peer) return actor;
            if (distance > best) continue;
            nearest = actor;
            best = distance;
        }
        return nearest;
    }

    private void DrawBindCues(float now) {
        foreach (var (owner, preview) in _bindPreviews) {
            var age = now - preview.Changed;
            var remaining = preview.Cue.Remaining(age);
            if (remaining <= 0f || preview.Cue.Action == ComboAction.Bind && age > 1.5f && !StillBinding(owner)) {
                preview.View?.Clear();
                preview.View = null;
                continue;
            }
            if (!ComboActor(owner, out var actor) || BindTarget(owner, actor) is not { } target) {
                preview.View?.Hide();
                continue;
            }
            preview.View ??= new SilkComboView();
            preview.View.DrawBindCue(SilkHand(actor), SilkHand(target), now - preview.Started, remaining);
        }
    }

    private void ForgetBindCue(ushort peer) {
        if (_bindPreviews.Remove(peer, out var preview)) preview.View?.Clear();
    }

    private sealed record PendingTwinHit(CocoonClaim Claim, HeroController Hero, DamageHero Source, int Amount,
        DamagePropertyFlags Flags, CollisionSide Side, bool Audio, ulong Key, int Visit, string Room) {
        internal bool? Granted;
        internal ComboAction? Heal;
        internal float HealedAt;
    }

    private bool StillBinding(ushort id) {
        if (id == ComboWire.Self) return _twin.Binding;
        if (!ActionPeer(id, out var actor)) return false;
        var clip = actor.GetComponent<tk2dSpriteAnimator>()?.CurrentClip?.name;
        return clip is not (null or "BindCharge End" or "BindCharge Heal Burst") &&
            (clip.StartsWith("BindCharge ", StringComparison.Ordinal) ||
            clip.StartsWith("Reserve BindCharge ", StringComparison.Ordinal));
    }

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
            var now = Time.unscaledTime;
            if (_twin.Finish(skipped, health, data.health, data.CurrentMaxHealth, now) is not { } result) return;
            if (result != ComboAction.Cancel && _pendingTwinHit is { } pending && pending.Claim.Serial == serial) {
                pending.Heal = result;
                pending.HealedAt = now;
            } else {
                UpdateCombo(serial, result);
            }
        } catch (Exception error) {
            ClearTwinCocoon();
            Logger.Warn($"Twin bind skipped: {error}");
        }
    }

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
        SettleTwinHit();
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
        foreach (var preview in _bindPreviews.Values) preview.View?.Clear();
        _bindPreviews.Clear();
        SettleTwinHit(true);
        _twin.Clear();
        _twinBind = null;
    }

    private void SettleTwinHit(bool clearing = false) {
        if (_pendingTwinHit is not { } pending) return;
        var claim = pending.Claim;
        if (!clearing && !pending.Granted.HasValue && !claim.Expired(Time.unscaledTime)) return;
        _pendingTwinHit = null;
        var hero = pending.Hero;
        if (hero == null || hero != HeroController.SilentInstance || pending.Key != _checkKey ||
            pending.Visit != _visit || pending.Room != _visitRoom || _actionRoom != ClientManager.RoomsEntered ||
            hero.cState.dead || hero.cState.hazardDeath || hero.cState.hazardRespawning || hero.cState.transitioning ||
            _rescue != null || PlayerData.instance is not { health: > 0 })
            return;
        if (pending.Granted == true) {
            if (!clearing && pending.Heal is { } heal) UpdateCombo(claim.Serial, heal, pending.HealedAt);
            return;
        }
        var source = pending.Source != null && pending.Source.isActiveAndEnabled && _twin.SameContact(pending.Source)
            ? pending.Source.gameObject : hero.gameObject;
        try {
            if (!clearing) {
                EndTwinCocoon(claim.Serial, false, false);
                UpdateCombo(claim.Serial, ComboAction.Cancel);
            }
        } finally {
            ReplayTwinHit(pending, source);
        }
    }

    private void ReplayTwinHit(PendingTwinHit pending, GameObject source) {
        _replayingTwinHit = true;
        try {
            pending.Hero.TakeDamage(source, pending.Side, pending.Amount, HazardType.ENEMY, pending.Flags, pending.Audio);
        } finally {
            _replayingTwinHit = false;
        }
    }

    private bool SpendCocoonShield(ushort peer, ComboInput claim) {
        foreach (var fx in _comboEffects) {
            if (fx.Show.Token != claim.CocoonToken || fx.Pair is not { } pair ||
                pair.TryBlock(fx.Show, peer, claim) is not { } result) continue;
            if (Time.time - fx.Started >= fx.Show.Duration || !ComboActor(result.First, out var first) ||
                !ComboActor(result.Second, out var second) ||
                ((Vector2) (first.transform.position - second.transform.position)).sqrMagnitude > 36f ||
                !OpenNeedlePath(first.transform, second.transform)) {
                SendCombo(fx.Show with { Phase = ComboPhase.Stop }, pair);
                return false;
            }
            SendCombo(result, pair);
            return true;
        }
        return false;
    }

    private bool TryTwinBlock(HeroController hero, GameObject source, int amount, HazardType hazard,
        DamagePropertyFlags flags, CollisionSide side, bool audio) {
        try {
            if (!_twin.HasProtection || hazard != HazardType.ENEMY || amount <= 0 ||
                (flags & DamagePropertyFlags.Self) != 0 ||
                hero != HeroController.SilentInstance || source == null || !ComboReady || _aidCast != null ||
                !source.TryGetComponent<DamageHero>(out var hit) || !hit.isActiveAndEnabled || hit.damageDealt != amount ||
                hit.hazardType != hazard || !CanHurtHero(hero) ||
                _twin.Binding && !hero.cState.isBinding && _twinBind?.Variables.FindFsmBool("Is Binding") is not { Value: true })
                return false;
            var now = Time.unscaledTime;
            var serial = _twin.ShieldSerial;
            var contact = ReadEnemyHit(hero, source, hit);
            if (!_twin.Block(contact, now, _guardActivationHook != null, out var spent)) return false;
            if (!spent) return true;
            var accepted = false;
            try {
                accepted = ClaimTwinHit(serial, hero, hit, amount, flags, side, audio, now);
                return accepted;
            } finally {
                if (!accepted) _twin.Activate(hit);
            }
        } catch (Exception error) {
            Logger.Warn($"Twin shield skipped: {error}");
        }
        return false;
    }

    private bool ClaimTwinHit(ulong serial, HeroController hero, DamageHero hit, int amount,
        DamagePropertyFlags flags, CollisionSide side, bool audio, float now) {
        foreach (var fx in _comboEffects) {
            var show = fx.Show;
            if (show.Form != ComboForm.Cocoon || show.Phase != ComboPhase.Live || show.Mask != 0 ||
                !fx.Includes(ComboWire.Self)) continue;
            var first = show.First == ComboWire.Self;
            if ((first ? show.FirstCast : show.SecondCast) != serial) continue;
            var input = new ComboInput(ComboAction.Block, GuardClock.RunId, serial, now,
                ComboPoint(SilkHand(hero.gameObject)), hero.cState.facingRight) { CocoonToken = show.Token };
            if (_comboHost) return SpendCocoonShield(ComboWire.Self, input);
            if (_pendingTwinHit != null || IsSceneClient?.Invoke() != true) return false;
            var claim = new CocoonClaim(show.Token, serial, first ? 1 : 2, now);
            SendToRoomMembers(input.Packet(_checkKey, _visitRoom, _visit));
            _pendingTwinHit = new(claim, hero, hit, amount, flags, side, audio, _checkKey, _visit, _visitRoom);
            return true;
        }
        return false;
    }
}
