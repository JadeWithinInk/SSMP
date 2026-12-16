using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal sealed partial class SilkComboView {
    private HunterStringView? _hunter;

    private void HunterString(Vector2 centre, float age, float remaining) {
        _hunter ??= new HunterStringView(this);
        _hunter.Draw(centre, age, remaining);
    }

    internal void WebHit(Vector2 point, float elapsed = 0f) {
        if (_failed || elapsed >= HunterStringView.HitLife) return;
        _hunter ??= new HunterStringView(this);
        _hunter.Hit(point, Time.time - Max(0f, elapsed));
    }

    private sealed class HunterStringView(SilkComboView mesh) {
        internal const float HitLife = .32f;
        private static readonly Color Ink = new(.009f, .012f, .024f);
        private static readonly Color Pearl = new(.92f, .94f, .985f);
        private readonly (Vector2 Point, float At)[] _hits = new (Vector2, float)[4];
        private int _next, _count;
        private Vector2 _axis, _up;
        private float _reach;

        internal void Hit(Vector2 point, float at) {
            _hits[_next] = (point, at);
            _next = (_next + 1) % _hits.Length;
            _count = Min(_count + 1, _hits.Length);
        }

        private static float Ease(float t) => SmoothStep(0f, 1f, t);
        private static float Unwind(float t) => 1f - Pow(1f - Clamp01(t), 3f);
        private static float Seed(int n) => Repeat(Sin(n * 53.47f + 8.71f) * 647.13f, 1f);
        private static Vector2 Normal(Vector2 v) => new(-v.y, v.x);
        private Vector2 Along(float x, float y) => _axis * x + _up * y;

        internal void Draw(Vector2 centre, float age, float remaining) {
            _axis = mesh._axis;
            _up = mesh._normal;
            _reach = mesh._half - Min(.29f, mesh._half * .26f);
            var now = Time.time;
            var last = _hits[(_next + _hits.Length - 1) % _hits.Length];
            var since = _count == 0 ? HitLife : now - last.At;
            var flash = 1f - Ease((since - .019f) / .079f);
            var birth = 1f - Ease(age / .16f);
            var fade = Ease(remaining / .084f);
            var snap = 1f - Ease(remaining / .16f);
            if (_reach > .004f) {
                var origin = Clamp(Vector2.Dot(last.Point - centre, _axis), -_reach, _reach);
                var taut = Max(flash, birth);
                if (snap < .015f) {
                    Spine(origin, since, taut, age);
                    Wrap(age, taut, birth);
                } else {
                    Recoil(snap, fade);
                }
                for (var side = -1; side <= 1; side += 2) {
                    Cuff(side, age, taut, fade);
                    if (since < HitLife && snap < .015f) Echo(origin, side, since);
                }
            }
            for (var i = 0; i < _count; i++) {
                var time = now - _hits[i].At;
                if (time is >= 0f and < HitLife) Strike(_hits[i].Point - centre, time, i, fade);
            }
        }

        private void Spine(float origin, float since, float taut, float age) {
            var wave = since < HitLife ? .18f * Sin(PI * since / HitLife) * (1f - taut) : 0f;
            var speed = Max(_reach * 2f, 8f) / .27f;
            for (var i = 0; i <= 80; i++) {
                var t = i / 80f;
                var x = (2f * t - 1f) * _reach;
                var tremor = .022f * Sin(7.2f * t + 12f * age) * (1f - taut);
                if (wave > 0f) {
                    var d = (Abs(x - origin) - speed * since) / Max(.73f, _reach * .18f);
                    tremor += wave * Sin(d * 3.3f) * Exp(-d * d);
                }
                mesh.Path[i] = Along(x, Sin(PI * t) * tremor);
            }
            mesh.Stroke(81, .36f, Pearl, .066f + .19f * taut, .4f);
            mesh.Stroke(81, .145f, Pearl, .87f, .37f);
            mesh.Stroke(81, .096f, Ink, 1f, .39f);
            mesh.Stroke(81, .029f + .045f * taut, White, taut, .72f);
        }

        private void Arc(Vector2 start, Vector2 a, Vector2 b, Vector2 end, float width, float alpha,
            bool dark = false) {
            if (alpha < .005f || width < .001f) return;
            for (var i = 0; i <= 32; i++) {
                var t = i / 32f;
                var s = 1f - t;
                mesh.Path[i] = s * s * s * start + 3f * s * t * (s * a + t * b) + t * t * t * end;
            }
            if (dark) {
                mesh.Stroke(33, width, Ink, alpha, 1f);
            } else {
                mesh.Stroke(33, width * 5.5f, Pearl, .082f * alpha, 1f);
                mesh.Thread(33, width, White, alpha);
            }
        }

        private void Wrap(float age, float taut, float birth) {
            var slack = Min(_reach, 1f) * Lerp(.93f, .51f, Ease((_reach - 2f) / 6f));
            var open = slack * (1f - .91f * taut + 2.3f * birth);
            for (var side = -1; side <= 1; side += 2) {
                var left = -_axis * _reach * side;
                var right = -left;
                var bend = Sin(age * 4.61f + 1.76f * side);
                var knot = Along(_reach * (.28f * bend - .19f * side), .035f * side);
                var arch = _up * (side * open);
                var draw = .56f + .28f * Sin(age * 6.17f + side);
                Arc(left, left * .83f + arch * (1.2f + bend * .38f), knot * draw + arch * .32f,
                    knot, .046f + .023f * birth, .98f);
                Arc(knot, knot - arch * .47f, right * draw - arch * (1.02f - .4f * bend),
                    right, .035f, .80f);
                var hook = left * (.48f + .12f * bend);
                Arc(left, left * .6f - arch * .57f, hook * .7f - arch * .13f, knot, .024f, .69f);
                mesh.Glow(knot, _axis, _up, .63f, .25f, White, .4f + .18f * bend);
            }
        }

        private void Cuff(int side, float age, float taut, float fade) {
            var p = _axis * (_reach * side);
            var size = Min(1f, _reach);
            var n = _up * (side * size);
            var v = _axis * (-side * size);
            var travel = .92f + .17f * Sin(age * 5.71f + side);
            var tip = p + v * (1.73f * travel);
            var loop = n * (.54f + .41f * taut);
            Arc(p, p - v * .22f + loop, p + v * .57f + loop * .46f, tip, .12f, fade, true);
            Arc(p, p - v * .32f + loop, p + v * .75f + loop * .74f, tip, .052f, fade);
            Arc(p + v * .55f, p - v * .18f - loop, p - v * .37f - loop * .42f,
                p + v * .91f, .036f, .9f * fade);
            mesh.Glow(p, v, n, .77f, .42f, White, (.66f + .31f * taut) * fade);
        }

        private void Echo(float origin, int side, float time) {
            var dist = time * Max(_reach * 2f, 8f) / .27f;
            var extent = _reach - side * origin;
            if (dist > extent || extent < .01f) return;
            var p = _axis * (origin + side * dist);
            var width = Min(dist, 1.65f);
            var v = _axis * (width * side);
            var amp = Sin(PI * dist / extent);
            var bow = _up * (.49f * amp * side);
            Arc(p - v, p - v * .49f + bow, p - v * .14f + bow * .28f, p, .071f, amp);
            Arc(p - v * 1.34f, p - v * .7f - bow * .18f, p - v * .28f - bow, p, .038f, amp);
            mesh.Glow(p, _axis, _up, 1.52f, .4f, White, .85f * amp);
        }

        private void Strike(Vector2 hit, float time, int index, float fade) {
            var flash = (1f - Ease((time - .035f) / .109f)) * fade;
            var sweep = Unwind(time / .123f);
            var dir = new Vector2(index % 2 == 0 ? .62f : -.62f, .785f);
            var n = Normal(dir);
            var start = hit - dir * (1.64f - .93f * sweep);
            var end = hit + dir * (1.64f + 1.55f * sweep);
            var bow = n * (.35f - .24f * sweep);
            Arc(start, hit + bow * .45f, end - dir * .87f, end, .34f * flash, .96f * flash, true);
            Arc(start, hit - bow * .23f, end - dir * .67f, end, .16f * flash, flash);
            Arc(start + n * .24f, hit + n * .21f, hit + dir, end, .052f, flash);
            mesh.Glow(hit, dir, n, 1.83f, .78f, White, .89f * flash);
            mesh.Glow(hit, _axis, _up, 2.09f, .38f, White, .85f * flash);
            Scatter(hit, time / HitLife, index, fade);
        }

        private void Scatter(Vector2 origin, float t, int seed, float fade) {
            for (var i = 0; i < 16; i++) {
                var jitter = Seed(23 * seed + i);
                var progress = Clamp01(t * (1f + .42f * Seed(i + 3)));
                var opacity = Ease(progress / .11f) * (1f - Ease((progress - .4f) / .6f)) * fade;
                if (opacity < .01f) continue;
                var angle = i * 2.39996f + 1.05f * jitter;
                var v = new Vector2(Cos(angle), Sin(angle));
                var p = origin + v * (.16f + (.86f + 1.44f * jitter) * Unwind(progress)) -
                    Vector2.up * (.92f * progress * progress);
                var ink = i % 3 != 1;
                var r = (.032f + .063f * jitter) * (1f - progress * progress);
                var n = Normal(v) * r;
                var tail = p - v * ((.13f + .37f * Seed(i + 17)) * (1f - progress) + r);
                var tint = ink ? Ink : White;
                tint.a = opacity;
                var last = tail;
                for (var j = 0; j <= 8; j++) {
                    var a = PI * j / 8f;
                    var q = p + n * Cos(a) + v * (r * Sin(a));
                    mesh.Triangle(p, last, q, tint);
                    last = q;
                }
                mesh.Triangle(p, last, tail, tint);
            }
        }

        private void Recoil(float t, float fade) {
            var gap = Unwind(t);
            var curl = Sin(PI * gap) * Min(1f, _reach);
            for (var side = -1; side <= 1; side += 2) {
                var start = _axis * (_reach * side);
                var bow = _up * (side * curl);
                var tip = start * gap - bow * .74f;
                var a = start * .71f + bow * 1.38f;
                var b = tip - _axis * (side * curl) + bow * .32f;
                Arc(start, a, b, tip, .18f, fade, true);
                Arc(start, a + bow * .17f, b + bow * .14f, tip, .061f, fade);
                Arc(start, a - bow * 1.77f, b - bow * .85f, tip + bow * .46f, .036f, fade);
            }
            Scatter(Vector2.zero, t, 5, fade);
        }
    }
}
