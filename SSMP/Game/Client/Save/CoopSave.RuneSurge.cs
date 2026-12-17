using System;
using System.Collections.Generic;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private sealed class RuneBattle {
        internal readonly RuneWave Wave = new();
        internal RuneLight[] Lights = [];
        internal RunePoint[]? Candidates;
        internal float Received, GatheredAt;
        internal bool SawWind, WindEnded, Released;
    }

    private bool RuneOpen(ComboCast wind, ComboCast rage) {
        if ((wind.Start.Position - rage.Start.Position).LengthSquared() <= 36f) return true;
        return ActionSettings().CoopCrossSilk && WebPartner(rage.Peer) is { } link &&
            link.Peer == wind.Peer && link.Pair == rage.Start.LinkPair;
    }

    private void AcceptRunes(ushort sender, RuneReport report) {
        if (!_comboHost || IsSceneHost?.Invoke() != true) return;
        foreach (var fx in _comboEffects) {
            var show = fx.Show;
            if (fx.Rune == null || show.Token != report.Token || fx.Pair is not { Cancelled: false }) continue;
            var elapsed = Time.time - fx.Started;
            if (!report.Matches(show, sender, elapsed)) return;
            foreach (var point in report.Points) {
                if ((point.Point - show.B).LengthSquared() > 32f * 32f) return;
            }
            SendCombo(show with { Runes = report.Points, C = new(elapsed, 0f) }, fx.Pair);
            return;
        }
    }

    private static void ApplyRunes(ComboEffect fx, ComboShow show, float started) {
        var battle = fx.Rune!;
        var burst = show.Phase == ComboPhase.Burst;
        var points = show.Runes ?? [];
        if (burst && (fx.Show.Phase != ComboPhase.Burst || battle.Lights.Length == 0))
            fx.Started = started - show.C.Y;
        if (burst || points.Length != battle.Lights.Length) {
            var offset = burst ? RuneSurge.Offset(points, show.A) : 0f;
            battle.Lights = new RuneLight[points.Length];
            for (var i = 0; i < points.Length; i++) {
                var point = points[i];
                battle.Lights[i] = new RuneLight(ComboVector(point.Point), point.At * 60f,
                    burst ? offset + i * 2f * Mathf.PI / points.Length : 0f);
            }
            battle.Received = Time.time;
        }
        battle.WindEnded |= show.Mask == 1;
        fx.Show = show;
    }

    private bool TickRunes(ComboEffect fx, GameObject wind, GameObject caster) {
        var battle = fx.Rune!;
        var show = fx.Show;
        var elapsed = Time.time - fx.Started;
        if (elapsed >= show.Duration) return false;
        if (fx.Pair is { } pair && !battle.Released) {
            if (pair.Cancelled) {
                SendCombo(show with { Phase = ComboPhase.Stop }, null);
                return true;
            }
            var storm = pair.A.Start.Action == ComboAction.Storm ? pair.A : pair.B;
            if (storm.State == ComboAction.StormEnd && show.Mask == 0 && show.Phase == ComboPhase.Live) {
                show = show with { A = storm.End, C = new(elapsed, 0f), Mask = 1 };
                SendCombo(show, pair);
            }
            var correcting = show.Phase == ComboPhase.Burst && show.Mask == 0 &&
                storm.State == ComboAction.StormEnd && storm.Changed <= battle.GatheredAt &&
                elapsed < RuneSurge.Vent / 60f;
            if (correcting || show.Phase == ComboPhase.Live && RuneSurge.CanRecall(show.Runes, elapsed) &&
                Time.time - battle.Received >= .0999f) {
                if (!correcting) {
                    battle.Candidates = show.Runes;
                    battle.GatheredAt = Time.unscaledTime;
                }
                var eye = correcting ? storm.End : show.Mask == 1 ? show.A : ComboPoint(SilkHand(wind));
                var picked = RuneSurge.Select(battle.Candidates!, eye);
                if (picked.Length == 0) {
                    SendCombo(show with { Phase = ComboPhase.Stop }, null);
                    return true;
                }
                show = show with {
                    A = eye,
                    C = correcting ? new(show.C.X, elapsed) : new(elapsed, 0f),
                    Mask = correcting ? 1 : show.Mask,
                    Phase = ComboPhase.Burst,
                    Duration = RuneSurge.Duration,
                    Runes = picked
                };
                SendCombo(show, pair);
                if (!correcting) elapsed = 0f;
            }
        }

        var burst = show.Phase == ComboPhase.Burst;
        var centre = burst || show.Mask == 1 ? ComboVector(show.A) : (Vector2) SilkHand(wind);
        var frame = 60f * (burst ? show.C.X + elapsed : elapsed);
        var age = burst ? 60f * elapsed : -1f;
        var (radius, angle) = RuneSurge.Motion(age);
        if (burst && age >= RuneSurge.Vent) {
            if (!battle.Released) {
                battle.Released = true;
                if (age - RuneSurge.Vent < 8f && Time.time >= _nextImpactShake) {
                    _nextImpactShake = Time.time + .15f;
                    try {
                        var shake = GameCameras.SilentInstance?.cameraShakeFSM;
                        if (shake != null && shake.ActiveStateName == RestingStateName) shake.SendEvent("AverageShake");
                    } catch (Exception error) {
                        Logger.Warn($"Rune impact shake unavailable: {error.Message}");
                    }
                }
            }
            if (_comboHost && battle.Wave.Advance(age, radius))
                StrikeRuneWave(centre, radius, RuneSurge.Damage(battle.Lights.Length), battle.Wave);
        }
        if (!battle.WindEnded) {
            var casting = StillCastingStorm(show.First);
            if (casting) battle.SawWind = true;
            if (!casting && battle.SawWind || show.First == ComboWire.Self && _comboCastingSerial != show.FirstCast ||
                fx.Pair is { } active && !active.A.Storming && !active.B.Storming) battle.WindEnded = true;
        }
        fx.View.DrawRuneSurge(wind, new RunePose(centre, SilkHand(caster), frame, age, radius, angle,
            !battle.WindEnded, burst ? Array.Empty<RuneLight>() : battle.Lights,
            burst ? battle.Lights : Array.Empty<RuneLight>()));
        return true;
    }

    private void StrikeRuneWave(Vector2 centre, float radius, int damage, RuneWave wave) {
        var hero = HeroController.SilentInstance;
        if (hero == null || damage <= 0 || IsSceneHost?.Invoke() != true) return;
        FindComboShapes(centre, centre, radius);
        _comboTargets.Clear();
        foreach (var shape in _comboShapes) {
            if (!ComboEnemy(shape, out var part, out var owner) || !owner.isActiveAndEnabled ||
                owner.isDead || owner.hp <= 0) continue;
            var point = shape.ClosestPoint(centre);
            var path = point - centre;
            if (path.sqrMagnitude > radius * radius || LanceClear(centre, path.normalized, path.magnitude) + .001f < path.magnitude)
                continue;
            if (!_comboTargets.TryGetValue(owner, out var found) || path.sqrMagnitude < (found.Point - centre).sqrMagnitude)
                _comboTargets[owner] = (part, point);
        }
        _comboShapes.Clear();
        foreach (var (owner, hit) in _comboTargets) {
            if (owner == null || owner.isDead || owner.hp <= 0 || hit.Part == null || hit.Part.IsInvincible ||
                !wave.Enter(owner.GetInstanceID())) continue;
            SilkStrike(hero, hit.Part, damage, centre.x);
        }
        _comboTargets.Clear();
    }
}
