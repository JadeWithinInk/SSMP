using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal sealed partial class SilkComboView() : SilkMesh("SSMP silk resonance", 10) {
    private Vector3 _axis, _normal;
    private float _half;
    private bool? _sounded;
    private bool _failed;
    private TwinStormView? _storm;
    private TwinCocoonView? _cocoon;
    internal CocoonCrack? BrokenShell { get; set; }

    private float _beatAt = float.NegativeInfinity;
    private Vector2? _contact;

    internal void StormBeat(Vector2? point, float age = 0f) {
        _beatAt = Time.time - age;
        _contact = point;
    }

    internal void Draw(ComboShow show, Vector3 a, Vector3 b, Vector3 c, Vector3 d, float age,
        StormMotion? motion = null, Vector2 firstDrift = default, Vector2 secondDrift = default, Vector2 carrier = default) {
        if (_failed) return;
        var form = show.Form;
        var duration = show.Duration;
        var radius = show.Radius;
        var fold = motion?.Fold(Time.time) ?? 0f;
        var burst = show.Phase == ComboPhase.Burst;
        if (age < 0f || age >= duration || fold >= 1f) {
            Hide();
            return;
        }
        try {
            if (form == ComboForm.DoubleStitch) {
                DrawDoubleStitch(show, a, b, c, d, age);
                return;
            }
            if (form == ComboForm.Pierce) {
                _rift ??= new VoidRiftView(this);
                _rift.Draw(a, b, c, burst ? d : b, age + VoidRiftView.TravelTime, age, burst, carrier);
                if (_sounded != burst && age < PierceFlash.ConfirmationWindow) Chime(form, burst ? d : b, burst);
                _sounded = burst;
                return;
            }
            var centre = (a + b) * .5f;
            var span = (Vector2) (b - a);
            if (form == ComboForm.Cross) {
                if (!CoopSave.ComboIntersection(a, b, c, d, out var left, out var right)) {
                    Hide();
                    return;
                }
                centre = (left + right) * .5f;
                span = right - left;
            }
            Orient(span);
            centre.z = a.z - .21f;
            if (!Begin(centre)) return;
            var t = age / duration;
            var fade = SmoothStep(0f, 1f, (duration - age) / .14f);
            var delay = form switch { ComboForm.Cross => .2f, ComboForm.Sever => .08f, _ => 0f };
            if (form is ComboForm.Storm or ComboForm.Corridor) {
                _storm ??= new TwinStormView(this);
                age = motion?.Age(Time.time) ?? age;
                var elapsed = Time.time - _beatAt;
                var beat = elapsed < SilkCombo.StormInterval ? elapsed : Mathf.Repeat(age, SilkCombo.StormInterval);
                var contact = elapsed < StormContact.Lifetime ? _contact - (Vector2) centre : null;
                _storm.Draw(show, age, motion, fold, fade, beat, contact);
            } else if (form == ComboForm.Cocoon) {
                _cocoon ??= new TwinCocoonView(this);
                _cocoon.Draw(show, age, fade, firstDrift, secondDrift);
            } else {
                switch (form) {
                    case ComboForm.Web:
                        HunterString(centre, age, duration - age);
                        break;
                    case ComboForm.Cross:
                        Trace((Vector2) (a - centre), (Vector2) (b - centre), (Vector2) (c - centre),
                            (Vector2) (d - centre), radius, age / delay, t);
                        break;
                    case ComboForm.Sever:
                        Sever(age / delay, t);
                        break;
                }
            }
            Finish();
            if (_sounded != burst && age >= delay) {
                _sounded = burst;
                if (age - delay < .18f) Chime(form, centre, burst);
            }
        } catch (System.Exception error) {
            Fail(error);
        }
    }

    private void Fail(System.Exception error) {
        _failed = true;
        _rift?.Visibility.Clear();
        _lance?.Visibility.Clear();
        _guard?.Visibility.Clear();
        _rune?.Visibility.Clear();
        DisposeMesh();
        SSMP.Logging.Logger.Warn($"Silk resonance display unavailable: {error.Message}");
    }

    private void Orient(Vector2 span) {
        _half = span.magnitude * .5f;
        _axis = _half < .001f ? Vector3.right : (Vector3) span.normalized;
        _normal = new Vector3(-_axis.y, _axis.x);
    }

    private void Thread(int count, float width, Color colour, float alpha, float taper = 1f) {
        Stroke(count, width * 3.7f, colour, .19f * alpha, taper);
        Stroke(count, width, colour, alpha, taper);
    }

    private void Trace(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float radius, float beat, float t) {
        var pull = SmoothStep(0f, 1f, beat);
        var fade = 1f - SmoothStep(0f, 1f, (beat - 1f) / .65f);
        for (var i = 0; i < 2; i++) {
            var start = i == 0 ? a : c;
            var end = i == 0 ? b : d;
            Path[0] = start;
            Path[1] = (start + end) * .5f;
            Path[2] = end;
            Thread(3, .064f, Silver, fade, .45f);
            var target = _axis * Clamp(Vector3.Dot(start, _axis), -_half, _half);
            Glint(Vector3.Lerp(start, target, pull), _axis, _normal, .27f, White, fade);
        }
        var length = _half + radius * (beat < 1f ? .58f * pull : 1f + .28f * (1f - fade));
        var alpha = beat < 1f ? pull : 1f - t * t;
        for (var side = -1; side <= 1; side += 2) {
            var tilt = _half > .01f ? .075f * (1f - pull) : .71f;
            var cut = (_axis * Cos(tilt) + _normal * (side * Sin(tilt))) * length;
            Path[0] = -cut;
            Path[1] = Vector3.zero;
            Path[2] = cut;
            Thread(3, .21f * alpha, Gold, alpha);
            Stroke(3, .078f, White, alpha, 1f);
        }
        Glint(Vector3.zero, _axis, _normal, .78f * alpha, Gold, alpha);
    }

    private void Sever(float beat, float t) {
        var pull = SmoothStep(0f, 1f, beat);
        var release = Clamp01((beat - 1f) / 2.2f);
        var travel = release * (2f - release);
        var recoil = .49f * Sin(PI * release);
        var flash = beat < 1f ? 0f : 1f - SmoothStep(0f, 1f, (beat - 1f) / 1.35f);
        var tension = .48f * (1f - pull);
        var fade = 1f - SmoothStep(0f, 1f, (t - .44f) / .46f);
        var front = beat < 1f ? 1f - .64f * pull : travel;
        var light = beat < 1f ? .65f * (1f - pull) : 4f * travel * (1f - travel);
        for (var side = -1; side <= 1; side += 2) {
            for (var i = 0; i <= 40; i++) {
                var x = i / 20f - 1f;
                var wave = 1f - SmoothStep(0f, 1f, Abs(Abs(x) - .8f * travel) / .48f);
                var bow = (1f - x * x) * (tension + recoil * wave);
                Path[i] = _axis * (x * _half) + _normal * (side * bow);
            }
            Thread(41, .064f, Gold, fade * (.55f + .45f * pull));
            var point = _axis * (side * _half * front);
            Glow(point, _axis, _normal, 1.18f, .35f, Gold, light);
            Glint(point, _axis, _normal, .37f, White, light);
        }
        Path[0] = -_axis * _half;
        Path[1] = Vector3.zero;
        Path[2] = _axis * _half;
        Thread(3, .28f, Gold, flash, .62f);
        Stroke(3, .11f, White, flash, .62f);
    }

    private static void Chime(ComboForm form, Vector3 centre, bool burst, int stitchIndex = 0) {
        if (form == ComboForm.Cocoon) {
            if (burst) RebirthView.PlaySound(centre);
            return;
        }
        try {
            var sound = GlobalSettings.Effects.NailClashParrySound;
            if (sound.Clip == null) return;
            if (form == ComboForm.DoubleStitch) {
                sound.PitchMin = sound.PitchMax = stitchIndex switch { 1 => 1.28f, 2 => 1.43f, _ => 1.02f };
                sound.Volume *= stitchIndex == 3 ? .47f : .29f;
            } else {
                sound.PitchMin = sound.PitchMax = burst ? 1.34f : form switch {
                    ComboForm.Web => 1.49f,
                    ComboForm.Storm or ComboForm.Corridor => .79f,
                    _ => .97f
                };
                sound.Volume *= form == ComboForm.Web ? .24f : .54f;
            }
            sound.SpawnAndPlayOneShot(centre);
        } catch (System.Exception error) {
            SSMP.Logging.Logger.Warn($"Silk resonance sound unavailable: {error.Message}");
        }
    }

    internal void Clear() {
        _rift?.Visibility.Clear();
        _rift = null;
        _lance?.Visibility.Clear();
        _guard?.Visibility.Clear();
        _rune?.Visibility.Clear();
        _lance = null;
        _guard = null;
        _rune = null;
        _cocoon = null;
        BrokenShell = null;
        _stitchCutAt = float.PositiveInfinity;
        _failed = false;
        _sounded = null;
        DisposeMesh();
    }
}
