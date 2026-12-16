using System;
using UnityEngine;
using Clip = SSMP.Animation.AnimationClip;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private ComboAction? _comboCasting;
    private ulong _comboCastingSerial;
    private bool _comboNailsPending;
    private Vector2 _comboDartLast;
    private SilkComboView? _piercePreview;
    private Vector2 _pierceEntry;
    private GameObject? _pierceCaster;
    private Vector2 _pierceStorm;
    private float _pierceBegan;
    private bool _pierceBoostChecked;
    private Rigidbody2D? _comboDartBody;
    private float _comboDartSpeed, _comboDartBoost;

    internal void OnComboClip(Clip clip) {
        try {
            if (clip == Clip.AirSphereRefresh) {
                if (_comboCasting == ComboAction.Storm) UpdateCombo(_comboCastingSerial, ComboAction.Extend);
                return;
            }
            ComboAction? next = clip switch {
                Clip.AirSphereAttack => ComboAction.Storm,
                Clip.SilkCharge or Clip.SilkChargeZap => ComboAction.Dart,
                Clip.NeedleThrowThrowing or Clip.ParryStance or Clip.ParryStanceGround or Clip.SilkBombAntic or
                    Clip.SilkBombAnticQ or Clip.SilkBossNeedleCast => ComboAction.Silk,
                Clip.Dash or Clip.AirDash => ComboAction.Dash,
                _ => null
            };
            if (next == _comboCasting) return;
            if (_comboCasting == ComboAction.Storm) {
                FinishComboCast(clip is Clip.AirSphereEnd or Clip.AirSphereDissipate
                    ? ComboAction.StormEnd : ComboAction.Cancel);
            } else if (_comboCasting == ComboAction.Dart) {
                FinishComboCast(clip is Clip.SilkChargeRecover or Clip.SilkChargeRecoverZap or Clip.SilkChargeEnd
                    ? ComboAction.DartEnd : ComboAction.Cancel);
            } else {
                ClearComboCasts();
            }
            if (next is not { } action || !ComboReady) return;
            var hero = HeroController.instance;
            if (clip == Clip.SilkBossNeedleCast && hero.silkSpecialFSM?.ActiveStateName == "BossNeedle Antic") {
                _comboCasting = action;
                _comboNailsPending = true;
                return;
            }
            if (action == ComboAction.Dart) _comboDartLast = SilkHand(hero.gameObject);
            _comboCastingSerial = StartCombo(action);
            if (_comboCastingSerial != 0) _comboCasting = action;
        } catch (Exception error) {
            ClearComboCasts();
            ComboFailure(error);
        }
    }

    private void TickComboCasts() {
        if (!_comboNailsPending && _comboCasting is not (ComboAction.Storm or ComboAction.Dart)) return;
        if (!ComboReady) {
            FinishComboCast(ComboAction.Cancel);
            return;
        }
        var hero = HeroController.instance;
        var state = hero.silkSpecialFSM?.ActiveStateName;
        if (_comboNailsPending) {
            if (state is "BossNeedle Cast" or "BossNeedle Recover") {
                _comboNailsPending = false;
                _comboCastingSerial = StartCombo(ComboAction.Silk);
            }
            return;
        }
        if (hero.cState.recoiling || hero.IsStunned || state is "Cancel All" or "Idle") {
            FinishComboCast(ComboAction.Cancel);
            return;
        }
        if (_comboCasting != ComboAction.Dart) return;
        if (state is "Can Wallslide" or "Silk Charge Wall" or "Silk Charge End") {
            FinishComboCast(ComboAction.DartEnd);
            return;
        }
        var current = (Vector2) SilkHand(hero.gameObject);
        var previous = _comboDartLast;
        _comboDartLast = current;
        if (state is not ("Silk Charge Start" or "Silk Charge")) return;
        if (_piercePreview == null) {
            if (!CrossedComboStorm(previous, current, out _pierceEntry, out _pierceCaster)) return;
            _pierceStorm = SilkHand(_pierceCaster);
            _pierceBegan = Time.time;
            _piercePreview = new SilkComboView();
        }
        if (_pierceCaster == null) {
            _piercePreview.Clear();
            return;
        }
        _piercePreview.DrawPierceTrail(hero.gameObject, _pierceCaster, _pierceEntry, current, _pierceStorm,
            Time.time - _pierceBegan);
        if (state != "Silk Charge" || _pierceBoostChecked) return;
        var speed = hero.rb2d.linearVelocity;
        if (!(speed.x * (current.x - _pierceEntry.x) > 0f)) return;
        _pierceBoostChecked = true;
        if (!TryTetherBody(hero, out var origin, out var offset, out var size) ||
            hero.GetComponent<tk2dSpriteAnimator>() is not { CurrentClip.frames.Length: > 0, ClipFps: > 0f } anim)
            return;
        var boosted = speed.x + Mathf.Clamp(speed.x * .25f, -12f, 12f);
        var remaining = anim.CurrentClip.frames.Length / anim.ClipFps - anim.ClipTimeSeconds;
        var reach = Mathf.Abs(boosted) * Mathf.Max(Time.fixedDeltaTime, remaining) + .05f;
        Physics2D.BoxCast(origin + offset, size, 0f, Vector2.right * Mathf.Sign(boosted),
            new ContactFilter2D().NoFilter(), _silkHits, reach);
        foreach (var hit in _silkHits) {
            if (!hit.transform.IsChildOf(hero.transform) && BlocksSilk(hit.collider)) return;
        }
        _comboDartBody = hero.rb2d;
        _comboDartSpeed = speed.x;
        _comboDartBoost = boosted;
        _comboDartBody.linearVelocity = new Vector2(boosted, speed.y);
    }

    private void FinishComboCast(ComboAction result) {
        var serial = _comboCastingSerial;
        ClearComboCasts();
        UpdateCombo(serial, result);
    }

    private void ClearComboCasts() {
        _comboCasting = null;
        _comboCastingSerial = 0;
        _comboNailsPending = false;
        _piercePreview?.Clear();
        _piercePreview = null;
        _pierceCaster = null;
        _pierceBoostChecked = false;
        if (_comboDartBody != null) {
            var speed = _comboDartBody.linearVelocity;
            if (Mathf.Approximately(speed.x, _comboDartBoost))
                _comboDartBody.linearVelocity = new Vector2(_comboDartSpeed, speed.y);
        }
        _comboDartBody = null;
    }
}
