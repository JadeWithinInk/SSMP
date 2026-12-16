using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal sealed partial class SilkComboView() : SilkMesh("SSMP silk resonance", 10) {
    private Vector3 _axis, _normal;
    private float _half;
    private bool? _sounded;
    private bool _failed;
    private TwinStormView? _storm;

    internal void Draw(ComboShow show, Vector3 a, Vector3 b, Vector3 c, Vector3 d, float age,
        StormMotion? motion = null) {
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
            if (form == ComboForm.Pierce) {
                _rift ??= new VoidRiftView(this);
                _rift.Draw(a, b, c, burst ? d : b, age + VoidRiftView.TravelTime, age, burst);
                if (_sounded != burst && age < .18f) Chime(form, burst ? d : b, burst);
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
                _storm.Draw(show, age, motion, fold, fade);
            } else if (burst && form == ComboForm.Cocoon) {
                CocoonWave(radius, t);
            } else {
                switch (form) {
                    case ComboForm.Web:
                        Web(age, fade);
                        break;
                    case ComboForm.Cross:
                        Trace((Vector2) (a - centre), (Vector2) (b - centre), (Vector2) (c - centre),
                            (Vector2) (d - centre), radius, age / delay, t);
                        break;
                    case ComboForm.Sever:
                        Sever(age / delay, t);
                        break;
                    case ComboForm.Cocoon:
                        Cocoon(radius, age, fade);
                        if (show.Mask != 0) {
                            var side = show.Mask == 1 ? -1f : 1f;
                            Glint(_axis * (side * _half) + Vector3.up * .9f, Vector3.right, Vector3.up,
                                .26f + .05f * Sin(age * 12f), Gold, fade);
                        }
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

    private void Web(float age, float fade) {
        var pulse = Repeat(age / .4f, 1f);
        var light = fade * SmoothStep(.35f, 1f, age / .12f);
        for (var strand = -1; strand <= 1; strand++) {
            for (var i = 0; i <= 48; i++) {
                var u = i / 48f;
                var twist = Sin(PI * u) * Sin(u * 16f - age * 11f) * (.12f + .15f * (1f - pulse));
                Path[i] = _axis * ((2f * u - 1f) * _half) + _normal * (strand * twist);
            }
            Thread(49, strand == 0 ? .095f : .037f, Gold, light, .5f);
            if (strand == 0) Stroke(49, .027f, White, light, .5f);
        }
        for (var side = -1; side <= 1; side += 2) {
            var spot = _axis * (side * _half * pulse);
            Glow(spot, _axis, _normal, 1.16f, .36f, Gold, light);
            Glint(spot, _axis, _normal, .24f, White, light);
            Glint(_axis * (side * _half), _axis, _normal, .15f, Gold, light);
        }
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
        var cut = SmoothStep(0f, 1f, (beat - 1f) / 2.1f);
        var flash = 1f - cut;
        for (var side = -1; side <= 1; side += 2) {
            for (var i = 0; i <= 40; i++) {
                var u = i / 40f;
                var bow = Sin(PI * u) * (.34f * (1f - pull) + .46f * cut);
                Path[i] = _axis * ((2f * u - 1f) * _half) + _normal * (side * bow);
            }
            Thread(41, .064f, Gold, 1f - t);
            var front = _axis * (side * _half * cut);
            Glow(front, _axis, _normal, 1.6f, .53f, Gold, 1f - t);
            Glint(front, _axis, _normal, .47f, White, 1f - t);
        }
        Path[0] = -_axis * _half;
        Path[1] = Vector3.zero;
        Path[2] = _axis * _half;
        Thread(3, .28f, Gold, pull * flash, .62f);
        Stroke(3, .11f, White, pull * flash, .62f);
    }

    private void Cocoon(float radius, float age, float fade) {
        var reach = _half + radius;
        var height = radius * 1.14f + .18f * _half;
        var light = .82f + .18f * Cos(age * 10f);
        for (var strand = 0; strand < 9; strand++) {
            var woven = SmoothStep(0f, 1f, (age - strand * .011f) / .18f);
            if (woven <= 0f) continue;
            var rim = strand < 2;
            var slope = rim ? 0f : (strand - 5) * .22f;
            var width = rim ? 1f - .06f * strand : .33f;
            for (var i = 0; i <= 56; i++) {
                var angle = PI * (2f * woven * i / 56f + strand % 2);
                var x = Cos(angle);
                var y = width * Sin(angle) + slope * x;
                Path[i] = _axis * (x * reach * (rim ? 1f : .79f)) + _normal * (y * height);
            }
            var colour = strand % 3 == 0 ? Gold : White;
            Thread(57, rim ? .068f : .029f, colour, fade * light * (rim ? 1f : .78f), 1f - woven);
        }
        for (var side = -1; side <= 1; side += 2) {
            var tip = _normal * (side * height);
            Glint(tip, _axis, _normal, .24f * light, Gold, fade);
        }
    }

    private void CocoonWave(float radius, float t) {
        var fade = 1f - t;
        var reach = radius * (1f - .57f * fade * fade * fade);
        for (var side = -1; side <= 1; side += 2) {
            for (var i = 0; i <= 34; i++) {
                var angle = PI * (i / 34f - .5f);
                Path[i + 1] = side * (_axis * (_half + reach * Cos(angle)) + _normal * (reach * Sin(angle)));
            }
            Path[0] = -_normal * (side * reach);
            Path[36] = -Path[0];
            Thread(37, .14f * fade, White, fade, 0f);
        }
        for (var i = 0; i < 24; i++) {
            var angle = i * 2.4f;
            var dir = _axis * Cos(angle) + _normal * Sin(angle);
            var offset = _axis * (_half * Cos(angle)) + dir * (reach * (.78f + .085f * (i % 5)));
            Path[0] = offset;
            Path[1] = offset + dir * (.32f * fade) + Vector3.up * (.22f * t);
            Stroke(2, .045f, i % 2 == 0 ? White : Gold, fade);
        }
    }

    private static void Chime(ComboForm form, Vector3 centre, bool burst) {
        try {
            var sound = GlobalSettings.Effects.NailClashParrySound;
            if (sound.Clip == null) return;
            sound.PitchMin = sound.PitchMax = burst ? 1.34f : form switch {
                ComboForm.Web => 1.49f,
                ComboForm.Cocoon => 1.17f,
                ComboForm.Storm or ComboForm.Corridor => .79f,
                _ => .97f
            };
            sound.Volume *= form is ComboForm.Web or ComboForm.Cocoon ? .24f : .54f;
            sound.SpawnAndPlayOneShot(centre);
        } catch (System.Exception error) {
            SSMP.Logging.Logger.Warn($"Silk resonance sound unavailable: {error.Message}");
        }
    }

    internal void Clear() {
        _rift?.Visibility.Clear();
        _failed = false;
        _sounded = null;
        DisposeMesh();
    }
}
