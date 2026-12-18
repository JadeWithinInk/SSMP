using System;
using System.Collections.Generic;
using SSMP.Animation.Effects.SilkSkills;
using UnityEngine;
using Clip = SSMP.Animation.AnimationClip;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private sealed class ThrownSpear(ComboInput input, SeenSilk? link, Collider2D blade) {
        internal ComboInput Input = input;
        internal readonly SeenSilk? Link = link;
        internal readonly Collider2D Blade = blade;
        internal int Peak;
    }

    private sealed class RuneCast(ulong serial) {
        internal readonly ulong Serial = serial;
        internal readonly float Started = Time.time;
        internal readonly RuneRolls.Watch Watch = RuneRolls.WatchNext();
        internal readonly List<Vector2> Positions = new(RuneSurge.MaxPoints);
        internal readonly List<RunePoint> Points = new(RuneSurge.MaxPoints);
        internal int Sent;
    }

    private readonly List<RuneCast> _runeCasts = [];

    private ComboAction? _comboCasting;
    private ulong _comboCastingSerial;
    private bool _comboNailsPending;
    private ThrownSpear? _comboSpear;
    private Vector2 _comboDartLast;
    private SilkComboView? _piercePreview;
    private Vector2 _pierceEntry;
    private GameObject? _pierceCaster;
    private Vector2 _pierceStorm;
    private float _pierceBegan;
    private bool _pierceBoostChecked;
    private Rigidbody2D? _comboDartBody;
    private float _comboDartSpeed, _comboDartBoost;

    private float? _stormWindup;
    private float? _echoAntic;
    private bool _echoThrow;

    private float? EchoWindup(bool throwing) =>
        _echoThrow == throwing && _echoAntic is { } start && Time.unscaledTime - start is >= 0f and <= SilkCombo.EchoGrace
            ? start : null;

    private void TrackEchoWindup(Clip clip) {
        if (clip == Clip.AirSphereAntic) {
            if (ComboReady) _stormWindup ??= Time.unscaledTime;
        } else if (clip is not (Clip.AirSphereAttack or Clip.AirSphereRefresh)) _stormWindup = null;
        if (clip is Clip.SilkChargeAntic or Clip.SilkChargeAnticZap or Clip.NeedleThrowAnticG or Clip.NeedleThrowAnticA) {
            var throwing = clip is Clip.NeedleThrowAnticG or Clip.NeedleThrowAnticA;
            if (EchoWindup(throwing) == null) _echoAntic = ComboReady ? Time.unscaledTime : null;
            _echoThrow = throwing;
        } else if (clip is not (Clip.SilkCharge or Clip.SilkChargeZap or Clip.NeedleThrowThrowing or
            Clip.NeedleThrowOut or Clip.NeedleThrowThread or Clip.NeedleThrowBurst)) {
            _echoAntic = null;
        }
    }

    internal void OnComboClip(Clip clip) {
        try {
            TrackEchoWindup(clip);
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
            if (_comboSpear != null) {
                if (clip is Clip.NeedleThrowOut or Clip.NeedleThrowThread or Clip.NeedleThrowBurst) return;
                if (ComboReady) SampleSpear(_comboSpear, true);
            }
            if (_comboCasting == ComboAction.Storm) {
                FinishComboCast(clip is Clip.AirSphereEnd or Clip.AirSphereDissipate
                    ? ComboAction.StormEnd : ComboAction.Cancel);
            } else if (_comboCasting == ComboAction.Dart) {
                FinishComboCast(clip is Clip.SilkChargeRecover or Clip.SilkChargeRecoverZap or Clip.SilkChargeEnd
                    ? ComboAction.DartEnd : ComboAction.Cancel);
            } else if (_comboCasting == ComboAction.Silk && _comboCastingSerial != 0 &&
                _comboCastingSerial == _stitchSerial && clip != Clip.ParryClash) {
                FinishComboCast(ComboAction.Cancel);
            } else {
                ClearComboCasts();
            }
            if (next is not { } action || !ComboReady) return;
            var hero = HeroController.instance;
            if (clip is Clip.ParryStance or Clip.ParryStanceGround or Clip.SilkBombAntic or Clip.SilkBombAnticQ) {
                _comboCasting = action;
                _comboCastingSerial = ++_comboCastId;
                var rage = clip is Clip.SilkBombAntic or Clip.SilkBombAnticQ;
                if (rage) _runeCasts.Add(new(_comboCastingSerial));
                else StartStitch(_comboCastingSerial);
                var link = ActionSettings().CoopCrossSilk ? WebPartner(ComboWire.Self) : null;
                var input = new ComboInput(action, GuardClock.RunId, _comboCastingSerial, Time.unscaledTime,
                    ComboPoint(SilkHand(hero.gameObject)), hero.cState.facingRight) {
                    LinkPair = link?.Pair, Stitch = !rage, Rage = rage
                };
                PublishCombo(input, link);
                return;
            }
            if (clip == Clip.NeedleThrowThrowing && LanceDamager(hero.gameObject)?.GetComponent<Collider2D>() is { } blade) {
                _comboCasting = action;
                _comboCastingSerial = ++_comboCastId;
                var link = ActionSettings().CoopCrossSilk ? WebPartner(ComboWire.Self) : null;
                var input = new ComboInput(action, GuardClock.RunId, _comboCastingSerial, Time.unscaledTime,
                    ComboPoint(SilkHand(hero.gameObject)), hero.cState.facingRight) {
                    LinkPair = link?.Pair, EchoStart = EchoWindup(true)
                };
                _comboSpear = new(input, link, blade);
                return;
            }
            if (clip == Clip.SilkBossNeedleCast && hero.silkSpecialFSM?.ActiveStateName is
                "BossNeedle Antic" or "BossNeedle Cast") {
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

    private void CollectRuneCasts() {
        for (var i = _runeCasts.Count - 1; i >= 0; i--) {
            var cast = _runeCasts[i];
            var elapsed = Time.time - cast.Started;
            ComboEffect? combo = null;
            foreach (var fx in _comboEffects) {
                if (fx.Rune == null || fx.Show.Second != ComboWire.Self || fx.Show.SecondCast != cast.Serial) continue;
                combo = fx;
                break;
            }
            if (!ComboReady || elapsed >= RuneSurge.Wait || combo?.Show.Phase == ComboPhase.Burst ||
                combo == null && elapsed > 2f || !cast.Watch.Started && elapsed > .1f &&
                HeroController.instance.silkSpecialFSM?.ActiveStateName is "Idle" or "Cancel All" or "Cancel Frame") {
                cast.Watch.Dispose();
                _runeCasts.RemoveAt(i);
                if (RuneSurge.CancelWatch(cast.Watch.Started, combo?.Show.Phase)) UpdateCombo(cast.Serial, ComboAction.Cancel);
                continue;
            }
            cast.Watch.Collect(cast.Positions);
            while (cast.Points.Count < cast.Positions.Count)
                cast.Points.Add(new(ComboPoint(cast.Positions[cast.Points.Count]), elapsed));
            if (combo == null || cast.Sent >= cast.Points.Count) continue;
            var report = new RuneReport(combo.Show.Token, cast.Serial, cast.Points.ToArray());
            if (_comboHost) AcceptRunes(ComboWire.Self, report);
            else SendToRoomMembers(report.Packet(_checkKey, _visitRoom, _visit, GuardClock.RunId, Time.unscaledTime));
            cast.Sent = cast.Points.Count;
        }
    }

    private void SampleSpear(ThrownSpear spear, bool close) {
        var input = spear.Input;
        var elapsed = Mathf.RoundToInt((Time.unscaledTime - input.Time) * 1000f);
        var prior = input.Spear ?? Array.Empty<int>();
        close |= elapsed is < 0 or >= SpearFlight.MaxMillis;
        if (!close && spear.Blade != null && spear.Blade.isActiveAndEnabled) {
            var bounds = spear.Blade.bounds;
            var distance = input.Right ? bounds.max.x - input.Position.X : input.Position.X - bounds.min.x;
            var reach = Mathf.RoundToInt(distance * 1000f);
            if (reach > SpearFlight.Reach(spear.Peak) && reach <= SpearFlight.MaxReach) {
                if (spear.Peak == 0) input = input with { Position = new(input.Position.X, bounds.center.y) };
                spear.Peak = SpearFlight.Sample(elapsed, reach);
                if (prior.Length > 0 && reach - SpearFlight.Reach(prior[^1]) < 1000) return;
                close = prior.Length == SpearFlight.Samples - 1;
            } else if (reach == SpearFlight.Reach(spear.Peak)) {
                return;
            } else {
                close = true;
            }
        } else if (!close && spear.Peak == 0) {
            return;
        } else {
            close = true;
        }
        if (close) _comboSpear = null;
        if (spear.Peak != 0) {
            if (prior.Length == 0 || prior[^1] != spear.Peak) prior = [.. prior, spear.Peak];
            spear.Input = input = input with { Spear = close ? [.. prior, 0] : prior };
        }
        PublishCombo(input, spear.Link);
    }

    private void TickComboCasts() {
        if (_comboSpear == null && !_comboNailsPending && _comboCasting is not (ComboAction.Storm or ComboAction.Dart)) return;
        if (!ComboReady) {
            FinishComboCast(ComboAction.Cancel);
            return;
        }
        if (_comboSpear is { } spear) {
            SampleSpear(spear, false);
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
            if (!CrossedComboStorm(previous, current, out _pierceEntry, out _pierceCaster, out _pierceStorm)) return;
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
        if (_comboCasting == ComboAction.Dart && result == ComboAction.Cancel) {
            foreach (var mark in _echoes.Values) mark.Use.CancelPreview();
        }
        var serial = _comboCastingSerial;
        ClearComboCasts();
        UpdateCombo(serial, result);
    }

    private void ClearComboCasts() {
        _comboCasting = null;
        _comboCastingSerial = 0;
        _comboNailsPending = false;
        _comboSpear = null;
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
