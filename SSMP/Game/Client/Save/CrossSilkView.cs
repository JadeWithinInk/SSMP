using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal sealed class CrossSilkView() : SilkMesh("SSMP crossed silk", 8) {
    private SilkLinkTiming _timing;
    private Vector3 _axis, _normal;
    private Vector3 _left, _right, _origin;
    private float _time, _strain, _span, _bow;
    private Color _hue;
    private SilkLinkPhase _phase;
    private float _sparkAt = float.NegativeInfinity;
    private Vector3 _spark;
    private bool _failed;

    internal void Draw(Vector3 a, Vector3 b, ushort peer, bool joined, int pair = 0) {
        if (_failed) return;
        try {
            Render(a, b, peer, joined, pair);
        } catch (System.Exception error) {
            _failed = true;
            DisposeMesh();
            SSMP.Logging.Logger.Warn($"Silk link display unavailable: {error.Message}");
        }
    }

    private void Render(Vector3 a, Vector3 b, ushort peer, bool joined, int pair) {
        _phase = _timing.Sample(peer, pair, joined, Time.time);
        _time = _phase.Elapsed + 1f;
        _origin = a;
        _origin.z -= .16f;
        if (!Begin(_origin)) return;
        var delta = new Vector3(b.x - a.x, b.y - a.y);
        var length = delta.magnitude;
        if (!float.IsFinite(length) || length <= 0f) {
            Finish();
            return;
        }
        _axis = delta / length;
        _normal = new Vector3(-_axis.y, _axis.x);
        var inset = Min(.329f, .22f * length);
        _left = _axis * inset;
        _right = delta - _left;
        _span = length - 2f * inset;
        _strain = Clamp01((length - 3.8f) / 3f + Abs(_axis.y) * .5f);
        _hue = Color.Lerp(Silver, Gold, _phase.Warmth);
        _bow = .105f * _phase.Recoil - .048f * (1f - _strain);
        if (_phase.Join < 1f) {
            Cast(_left, 1f, _phase.Growth);
            Cast(_right, -1f, _phase.Catch);
        }
        if (joined) {
            DrawThread();
            DrawLight();
            if (_phase.Chime) Chime(_origin + Spine(.5f));
        }
        Cuff(_left, 1f, _phase.Growth);
        Cuff(_right, -1f, _phase.Catch);
        if (Time.time - _sparkAt < .18f) {
            var p = _spark - _origin;
            p.z = 0;
            Burst(p, (Time.time - _sparkAt) / .18f);
        }
        Finish();
    }

    private static void Chime(Vector3 point) {
        try {
            var sound = GlobalSettings.Effects.NailClashParrySound;
            if (sound.Clip == null) return;
            sound.PitchMin = sound.PitchMax = 1.45f;
            sound.Volume *= .20f;
            sound.SpawnAndPlayOneShot(point);
        } catch (System.Exception error) {
            SSMP.Logging.Logger.Warn($"Silk chime unavailable: {error.Message}");
        }
    }

    private void Cast(Vector3 origin, float side, float progress) {
        if (progress <= 0f) return;
        var join = _phase.Join;
        var reach = side > 0 ? .32f * progress + .18f * join : .5f * join;
        var arch = (.26f * _phase.Growth + .35f * Sin(PI * join)) * (1f - join);
        var forward = _axis * (side * _span * reach);
        for (var i = 0; i <= 41; i++) {
            var t = i / 41f;
            var lift = side * arch * Sin(PI * t * .94f) - .04f * t +
                .085f * Sin(8f * t - _time * 8f) * t * (1f - join);
            Path[i] = origin + forward * t + _normal * lift;
        }
        Stroke(42, .14f, _hue, .2f * progress);
        Stroke(42, .053f, White, .99f * progress, .64f);
        for (var i = 0; i <= 41; i++) {
            var t = i / 41f;
            Path[i] += _normal * (.09f * Sin(PI * t) * Sin(7f * t + 3f * _time));
        }
        Stroke(42, .025f, White, .83f * progress, 1f);
        Glint(Path[41], _axis, _normal, .125f, _hue, progress);
    }

    private void Cuff(Vector3 p, float side, float growth) {
        if (growth <= 0f) return;
        var axis = _axis * side;
        var up = _normal * side;
        Glow(p, axis, up, .49f, .45f, _hue, .54f * growth);
        for (var k = 0; k < 3; k++) {
            var tilt = (k - 1) * .42f + .05f * Sin(_time * 3f + k);
            var a = axis * Cos(tilt) + up * Sin(tilt);
            var b = up * Cos(tilt) - axis * Sin(tilt);
            var radius = .20f + .043f * k;
            for (var i = 0; i <= 26; i++) {
                var arc = (i / 26f - .48f) * 4.6f;
                Path[i] = p + a * (radius * (Cos(arc) - .95f)) + b * (.136f * Sin(arc));
            }
            Stroke(27, k == 1 ? .052f : .026f, White, growth * (.9f - .07f * k), 1f);
        }
        for (var k = 0; k < 3; k++) {
            if (k == 2 && _phase.Warmth <= 0) break;
            var amp = (k == 0 ? 1 : -1) * (.14f + .04f * Sin(4f * _time + side) + .07f * k);
            var reach = Min(_span * .5f, k == 2 ? .52f : .86f + .16f * Cos(_time * 2f + .9f * k));
            for (var i = 0; i <= 29; i++) {
                var t = i / 29f;
                Path[i] = p + axis * (reach * t) + up * (amp * Sin(t * PI) * Pow(1f - t, .6f));
            }
            Stroke(30, k == 2 ? .018f : .033f, k == 2 ? Gold : White,
                growth * (k == 2 ? .72f * _phase.Warmth : .91f), 1f);
        }
        Glint(p, axis, up, .127f + .035f * Sin(_time * 3.5f), _hue, growth);
    }

    private Vector3 Spine(float t) =>
        Vector3.Lerp(_left, _right, t) + _normal * (Sin(PI * t) * (_bow + .013f * Sin(7f * t - _time * 6f)));

    private void DrawThread() {
        var beam = _phase.Beam;
        var flash = _phase.Flash;
        var wave = (.143f - .076f * _strain + .04f * Sin(_time * 4.2f)) * (1f + .36f * _phase.Knot);
        for (var i = 0; i <= 80; i++) Path[i] = Spine(i / 80f);
        Stroke(81, .15f, new Color(.08f, .04f, .10f), .34f * beam, .5f);
        Stroke(81, .46f, _hue, (.061f + .11f * flash) * beam, .36f);
        Stroke(81, .245f, _hue, (.1f + .21f * flash) * beam, .2f);
        Stroke(81, .117f, _hue, (.43f + .22f * _strain) * beam, .11f);
        Stroke(81, .054f + .017f * _strain + .04f * flash, White, beam, .11f);
        var weave = _phase.Knot;
        var phase = .2f * Sin(_time * 2.1f) * PI - _time * 3.3f;
        for (var strand = 0; strand < (weave > 0 ? 4 : 2); strand++) {
            var shift = strand * PI + (strand >= 2 ? PI * .5f : 0f);
            var loose = .36f * (1f - _phase.Tension) * Cos(shift);
            for (var i = 0; i <= 72; i++) {
                var t = i / 72f;
                var sway = wave * Sin(2.45f * t * PI + shift + phase) +
                    .046f * Sin(PI * t * 5f + shift + _time * 3f) +
                    loose * Sin(6f * t);
                Path[i] = Spine(t) + _normal * (Sin(PI * t) * sway);
            }
            Stroke(73, strand < 2 ? .029f : .017f, strand == 0 ? White : _hue,
                (strand < 2 ? .94f : .70f * _phase.Knot) * beam, .8f);
        }
    }

    private void DrawLight() {
        var roll = _phase.Return;
        var age = _phase.Age;
        for (var i = 0; i < 2; i++) {
            if (roll < 1f) {
                var p = Spine(.5f + (i == 0 ? -1f : 1f) * .49f * roll);
                var strength = (1f - roll) * SmoothStep(0f, 1f, (age - 6f) / 5f);
                Glow(p, _axis, _normal, .96f, .30f, Gold, .98f * strength);
                Glint(p, _axis, _normal, .21f, Gold, strength);
            }
            var t = Repeat(.38f * (age / 60f) + .5f * i, 1f);
            var fade = Sin(PI * t) * _phase.Tension;
            var spot = Spine(t);
            Glow(spot, _axis, _normal, .61f, .126f, _hue, .82f * fade);
            Glint(spot, _axis, _normal, .084f + .035f * _phase.Knot, _hue, fade);
        }
        var mid = Spine(.5f);
        Glow(mid, _axis, _normal, .96f, .94f, _hue, .85f * _phase.Flash);
        Glint(mid, _axis, _normal, .46f, _hue, _phase.Flash);
        if (_phase.Knot > .001f) DrawKnot(mid);
        for (var i = 0; i < 17; i++) {
            var t = Repeat(i * .618f + _time * .057f, 1f);
            var alpha = Clamp01(.38f + .62f * Sin(i * 2.456f + _time * 4.4f)) * Sin(t * PI) * _phase.Beam;
            var p = Spine(t) + _normal * ((.125f + .235f * Sin(i * 3.46f + _time * 1.72f)) * (i % 2 == 0 ? 1 : -1));
            Glint(p, _axis, _normal, .022f + .0095f * (i % 5), _hue, alpha);
        }
        if (age is >= 8f and <= 32f) Burst(mid, (age - 8f) / 24f);
    }

    private void DrawKnot(Vector3 mid) {
        var weave = _phase.Knot;
        var extent = Min(_span * .43f, .76f + .35f * weave);
        var fullness = (.205f + .028f * Sin(.4f * _phase.Age)) * weave;
        Glow(mid, _axis, _normal, 1.35f, .63f, Gold, .72f * weave);
        for (var side = -1; side <= 1; side += 2) {
            for (var i = 0; i <= 50; i++) {
                var t = i / 50f;
                var arch = Sin(t * PI);
                Path[i] = mid + _axis * (extent * (2f * t - 1f)) + _normal * (side * fullness * arch * arch);
            }
            Stroke(51, .052f, Gold, weave, 1f);
            for (var i = 0; i <= 50; i++) {
                var v = Path[i] - mid;
                Path[i] = mid + v * .73f + _axis * (.14f * Vector3.Dot(v, _axis));
            }
            Stroke(51, .021f, White, weave * .91f, 1f);
        }
        Glint(mid, _axis, _normal, .27f * weave, Gold, weave);
    }

    private void Burst(Vector3 centre, float t) {
        for (var i = 0; i < 15; i++) {
            var v = _axis * Cos(i * 2.4f) + _normal * Sin(i * 2.4f);
            Path[0] = centre + v * ((.08f + .95f * t * (2f - t)) * (.58f + i % 4 * .18f));
            Path[1] = Path[0] + v * (.16f * (1f - t));
            Stroke(2, .025f, White, 1f - t);
        }
    }

    internal void CrossFlash(Vector3 position) {
        _sparkAt = Time.time;
        _spark = position;
    }

    internal void Clear() {
        _failed = false;
        _timing = default;
        _sparkAt = float.NegativeInfinity;
        DisposeMesh();
    }
}
