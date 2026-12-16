using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal sealed partial class SilkComboView {
    internal const float RiftDuration = .57f;
    private VoidRiftView? _rift;

    internal void DrawPierceTrail(GameObject dart, GameObject caster, Vector2 entry, Vector2 tip,
        Vector2 storm, float age) {
        if (_failed) return;
        try {
            _rift ??= new VoidRiftView(this);
            _rift.Draw(entry, tip, storm, tip, age, -1f, false);
            _rift.Visibility.ApplyRift(dart, caster, age);
        } catch (System.Exception error) {
            Fail(error);
        }
    }

    internal void SetRiftVisibility(GameObject dart, GameObject caster, float age) {
        if (!_failed) _rift?.Visibility.ApplyRift(dart, caster, age + VoidRiftView.TravelTime);
    }

    private sealed class VoidRiftView(SilkComboView mesh) {
        internal const float TravelTime = .1f;
        internal readonly StormVisibility Visibility = new();
        private Vector2 _tip, _storm, _impact;
        private float _age;

        internal void Draw(Vector2 entry, Vector2 tip, Vector2 storm, Vector2 impact, float age, float closing,
            bool struck) {
            var mirror = tip.x < entry.x;
            if (!mesh.Begin((Vector3) entry + Vector3.back * .55f, mirror)) return;
            Vector2 Local(Vector2 position) {
                var point = position - entry;
                if (mirror) point.x = -point.x;
                return point;
            }

            _tip = Local(tip);
            _storm = Local(storm);
            _impact = Local(impact);
            _age = age;
            SilkRift(closing, struck);
            mesh.Finish();
        }

        private static Color Alpha(Color color, float factor) {
            color.a *= Clamp01(factor);
            return color;
        }

        private static Vector2 Dir(float angle) => new(Cos(angle), Sin(angle));

        private static Vector2 Bezier(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t) {
            var s = 1f - t;
            return a * (s * s * s) + b * (3f * t * s * s) + c * (3f * t * t * s) + d * (t * t * t);
        }

        private void Stroke(Vector2[] path, float width, Color color, float taper) {
            for (var i = 0; i < path.Length; i++) mesh.Path[i] = path[i];
            mesh.Stroke(path.Length, width, color, 1f, taper);
        }

        private void Glow(Vector2 p, float width, float height, Color tint, float angle = 0f) {
            var axis = Dir(angle);
            mesh.Glow(p, axis, Perp(axis), width, height, tint, tint.a);
        }

        private void Line(Vector2 a, Vector2 b, float width, Color tint) {
            var offset = Perp((b - a).normalized) * (.5f * width);
            mesh.Quad(a - offset, a + offset, b + offset, b - offset, tint, tint);
        }

        private static readonly Color Abyss = new(.008f, .011f, .023f);
        private static readonly Color Rim = new(.076f, .086f, .12f);
        private static readonly Color Pearl = new(1f, .995f, .964f);
        private static readonly Color Haze = new(.81f, .858f, .89f);
        private readonly Vector2[] _upperLip = new Vector2[81];
        private readonly Vector2[] _lowerLip = new Vector2[81];
        private readonly Vector2[] _spine = new Vector2[81];
        private readonly Vector2[] _filament = new Vector2[45];

        private static float Ease(float v) => SmoothStep(0, 1, v);

        private static float EaseOut(float v) => 1 - Pow(1 - Clamp01(v), 3f);

        private static Vector2 Perp(Vector2 v) => new(-v.y, v.x);

        private static float Seed(int i) => Repeat(Sin(1.47f + i * 43.24f) * 713.96f, 1f);

        private void SilkRift(float closing, bool struck) {
            var h = Max(0f, closing);
            var draw = EaseOut(_age / .096f);
            var end = closing < 0 ? _tip : Vector2.Lerp(_tip, _impact, .54f);
            var a = new Vector2(-.59f, -.62f) * draw;
            var b = end + new Vector2(.46f + .94f * draw, (.74f + .30f * EaseOut(h / .134f)) * draw);
            var dir = (b - a).normalized;
            var n = Perp(dir);
            var release = Ease((h - .135f) / .14f);
            var shut = Ease((h - .21f) / .117f);
            var alive = 1 - Ease((h - .256f) / .097f);
            var swell = (.51f + .49f * draw) * (1 + .18f * Sin(PI * Clamp01(h / .107f)));
            var open = 1 - Ease((h - .152f) / .135f);
            if (alive > 0f) {
                for (var i = 0; i < _spine.Length; i++) {
                    var u = i / 80f;
                    var lip = Max(0, Sin(PI * u));
                    var at = Vector2.Lerp(a, b, u);
                    var curve = (-.27f * lip - .075f * Sin(6.3f * u + 5.2f * h) * lip +
                        .20f * Ease((u - .84f) / .16f)) * draw;
                    var pull = Ease((h - .148f - .078f * u) / .077f);
                    var quiver = Sin((h - .23f) * 47f) * .074f * release * (1 - shut);
                    var p = at + n * (curve * (1 - .77f * pull) + quiver * lip);
                    _spine[i] = p;
                    var veil = .88f + .20f * Sin(u * 11.6f + h * 9f) + .13f * Sin(u * 27.3f - 12 * h) + .039f * Cos(u * 47f);
                    var gap = Pow(lip, .80f) * (.46f + .73f * u) * swell * (1 - pull) * veil *
                        (1 - .55f * Ease((u - .72f) / .28f));
                    var wave = .126f * Sin(11f * u + h * 14f) + .047f * Sin(28f * u - h * 11f);
                    _upperLip[i] = p + n * gap * (.54f + wave + .08f * Sin(5.44f * u));
                    _lowerLip[i] = p - n * gap * (.57f - .5f * wave + .09f * Sin(10.13f * u));
                }
                if (closing < .30f) {
                    Wake(dir, n, h, alive);
                    VoidTendril(h, open);
                    InkTrail(dir, n, h, open);
                    if (closing > 0f) CatchThread(h, alive, true);
                    Cut(alive);
                }
                if (_age < .18f) HookStorm(a, b);
                if (closing >= 0f) {
                    CatchThread(h, alive, false);
                    if (struck && closing < .111f) StrikeLight(_impact, dir, h);
                } else {
                    var p = b - dir * .31f;
                    var u = EaseOut(_age / .049f);
                    NeedleFlare(p, dir, 1.74f * u, .13f, u);
                    Glow(p, .92f, .49f, Alpha(White, .65f * u));
                }
            }
            if (closing < 0) return;
            if (h > .186f) PullTight(a, b, dir, n, h);
            if (struck) Scatter(dir, n, h);
        }

        private void Cut(float alpha) {
            var core = Alpha(Abyss, alpha);
            var edge = Alpha(Rim, alpha * .73f);
            for (var i = 1; i < _spine.Length; i++) {
                var u = i / 80f;
                var p = _upperLip[i - 1];
                var q = _upperLip[i];
                var r = _lowerLip[i - 1];
                var s = _lowerLip[i];
                var p0 = Vector2.Lerp(p, _spine[i - 1], .30f);
                var q0 = Vector2.Lerp(q, _spine[i], .30f);
                var r0 = Vector2.Lerp(r, _spine[i - 1], .44f);
                var s0 = Vector2.Lerp(s, _spine[i], .44f);
                mesh.Quad(p, q, q0, p0, edge, core);
                mesh.Quad(p0, q0, s0, r0, core, core);
                mesh.Quad(r0, s0, s, r, core, edge);
                var f = Sin(PI * u) * alpha;
                var v = Perp((q - p).normalized) * (.11f * f);
                mesh.Quad(p, q, q + v, p + v, Alpha(Pearl, .35f * f), Alpha(Pearl, 0));
            }
            Stroke(_upperLip, .135f, Alpha(White, .13f * alpha), 1f);
            Stroke(_upperLip, .029f, Alpha(Pearl, .70f * alpha), 1f);
            Stroke(_lowerLip, .085f, Alpha(Abyss, alpha), 1f);
            Stroke(_lowerLip, .036f, Alpha(Haze, .84f * alpha), .99f);
            for (int i = 0; i < 3; i++) {
                var lo = 8 + i * 21;
                var hi = lo + 13;
                var lens = _lowerLip[lo];
                var half = _lowerLip[(lo + hi) / 2];
                Arc(lens, half - Vector2.up * .085f, half - Vector2.up * .046f, _lowerLip[hi], .041f, White, alpha * .95f);
            }
        }

        private void InkTrail(Vector2 dir, Vector2 n, float h, float f) {
            if (f < .004f) return;
            float onset = EaseOut(_age / .115f);
            var v = onset * (1f - Ease((h - .040f) / .153f));
            var a = _spine[5];
            var b = _spine[49];
            var tip = Vector2.Lerp(a, b, 1 - v);
            var start = tip - dir * 1.57f * v;
            Blade(start, tip - dir * 1.1f * v + n * .04f, _spine[38] - n * .25f, b, .083f, Abyss, v);
            Arc(start, tip - dir * .68f * v, _spine[38] - n * .12f, b, .038f, Pearl, v);
            for (int i = 0; i < 8; i++) {
                float off = Seed(i + 6);
                var dir0 = n * (i % 2 == 0 ? 1 : -1);
                var t = Clamp01((_age - .084f * off) / (.089f + .089f * Seed(i + 31)));
                var head = _spine[12 + i * 7] + dir0 * ((.53f + off * .84f) * EaseOut(t));
                var dp = head - dir * (.40f + 1.7f * off) * EaseOut(t) - Vector2.up * (t * t * .74f);
                InkDrop(dp, (-dir + dir0 * .31f).normalized, .035f + off * .067f,
                    .065f + off * (1 - t) * .14f, Abyss, f * (1 - t * t));
            }
        }

        private void VoidTendril(float h, float opacity) {
            float t = _age - .007f;
            float life = EaseOut(t / .095f) * (1 - Ease((h - .031f) / .119f));
            if (life < .004f) return;
            var a = Vector2.Lerp(_lowerLip[27], _spine[27], .4f);
            var reach = 2.54f * life;
            var b = a + new Vector2(-.32f, -.24f) * reach;
            var c = a + new Vector2(-.86f, -.53f) * reach;
            var end = a + new Vector2(-1.01f, -.20f - .04f * Sin(t * 23f)) * reach;
            var l = a;
            var z = a;
            for (int j = 1; j <= 36; j++) {
                float u = j / 36f;
                var pos = Bezier(a, b, c, end, u);
                var slope = (b - a) * (1 - u) * (1 - u) + 2 * (c - b) * u * (1 - u) + (end - c) * u * u;
                var normal = Perp(slope.normalized) * ((.098f * (1 - u) * (1 - u) + .014f) * life);
                var ink = Alpha(Abyss, opacity);
                mesh.Quad(l, z, pos - normal, pos + normal, ink, ink);
                if (j < 31) Line(l, pos + normal, .013f, Alpha(Haze, .31f * life));
                l = pos + normal;
                z = pos - normal;
            }
            InkDrop(end, (end - c).normalized, .036f * life, .064f * life, Abyss, life);
            for (int k = 0; k < 5; k++) {
                float u = Clamp01((_age - .014f * k) / .179f);
                var v = new Vector2(-.89f, .21f + Seed(k) * .76f).normalized;
                var s0 = _upperLip[21 + 10 * k];
                var tip = s0 + v * ((.77f + .73f * Seed(9 + k)) * EaseOut(u));
                float r = (.038f + Seed(k) * .069f) * (1 - u * u);
                InkDrop(tip, v, r, r * (1.15f + .95f * (1 - u)), Abyss, opacity);
            }
        }

        private void InkDrop(Vector2 p, Vector2 v, float radius, float length, Color color, float alpha) {
            if (alpha < .01f || radius < .002f) return;
            var normal = Perp(v);
            var last = p + normal * radius;
            var ca = Alpha(color, alpha);
            int steps = radius < .042f ? 9 : 16;
            for (int i = 1; i <= steps; i++) {
                var t = i * PI * 2 / steps;
                var st = Sin(t);
                var point = p + normal * (radius * Cos(t) * (1 + .24f * st)) + v * (length * st * (1 - .36f * st));
                mesh.Triangle(p, point, last, ca);
                last = point;
            }
        }

        private void Arc(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float width, Color col, float alpha, float taper = 1f) {
            if (alpha <= .001f || width < .0001f) return;
            for (int i = 0; i < _filament.Length; i++) _filament[i] = Bezier(a, b, c, d, i / 44f);
            if (col.r > .60f) {
                Stroke(_filament, width * 4.4f, Alpha(col, .117f * alpha), taper);
                Stroke(_filament, width * 2.13f, Alpha(col, .25f * alpha), taper);
            }
            Stroke(_filament, width, Alpha(col, alpha), taper);
        }

        private void Blade(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float w, Color color, float alpha) {
            var l = a;
            var r = a;
            var tint = Alpha(color, alpha);
            for (int i = 1; i <= 24; i++) {
                var t = i / 24f;
                var p = Bezier(a, b, c, d, t);
                var v = (b - a) * (1 - t) * (1 - t) + 2f * t * (1 - t) * (c - b) + (d - c) * t * t;
                var n = Perp(v.normalized) * (w * Pow(Max(0f, Sin(PI * t)), .79f) * (1f - .73f * t));
                mesh.Quad(l, r, p - n, p + n, tint, tint);
                l = p + n;
                r = p - n;
            }
        }

        private void HookStorm(Vector2 a, Vector2 b) {
            var walk = Clamp01(_age / .182f);
            var fade = (1 - Ease((_age - .05f) / .13f));
            var wind = _storm + new Vector2(1.24f, 1.14f);
            for (int k = 0; k < 2; k++) {
                var sign = k == 0 ? 1 : -1;
                var root = wind + new Vector2(-.36f * k, -.55f * k);
                var outer = _storm + new Vector2(-.62f, 2.06f * sign);
                var knee = _storm + new Vector2(-3.92f, 1.34f * sign);
                var tip = Vector2.Lerp(a, b, .46f + .4f * walk);
                for (int j = 0; j < 45; j++) {
                    float u = walk + (1f - walk) * j / 44f;
                    _filament[j] = Bezier(root, outer, knee, tip, u);
                }
                Stroke(_filament, .165f, Alpha(Pearl, .25f * fade), 1f);
                Stroke(_filament, k == 0 ? .058f : .037f, Alpha(Pearl, .92f * fade), 1f);
            }
        }

        private void Wake(Vector2 dir, Vector2 n, float h, float alpha) {
            var f = (1 - EaseAfter(h, .01f, .16f)) * alpha;
            if (f < .001f) return;
            for (int sign = -1; sign <= 1; sign += 2) {
                var line = sign > 0 ? _upperLip : _lowerLip;
                var p = line[3] + n * (.23f * sign) - dir * (.86f + _age * 2.4f);
                var q = line[58] + n * (.025f * sign);
                Arc(p, line[14] + n * (.43f * sign), line[30] + n * (.14f * sign), q, .042f, White, f * .85f);
                var root = line[sign > 0 ? 59 : 48];
                Blade(root, root - dir * .77f, root - dir * 1.98f + n * (.53f * sign), root - dir * 2.74f + n * (.62f * sign),
                    .057f, Pearl, f * .89f);
            }
        }

        private static float EaseAfter(float t, float delay, float length) => Ease((t - delay) / length);

        private void CatchThread(float h, float alpha, bool behind) {
            float progress = Clamp01((h + .008f) / .194f) * 6;
            float slack = 1f - Ease((h - .102f) / .119f);
            float a = alpha * (1 - Ease((h - .184f) / .081f));
            float leap = Sin(PI * Clamp01(h / .195f)) * slack;
            var down = Vector2.down;
            var up = Vector2.up;
            var left = Vector2.left;
            var right = Vector2.right;
            var p0 = _lowerLip[7] - up * .43f * slack + left * .24f;
            var p1 = _lowerLip[19] + down * .74f * slack;
            var p2 = _upperLip[25] + up * (.13f + 1.21f * slack);
            var p3 = _lowerLip[41] - up * .38f * slack;
            var p4 = _upperLip[55] + up * (.11f + 1.33f * slack);
            var p5 = _lowerLip[58] + down * (.07f + .83f * slack);
            var p6 = _upperLip[67] + up * (slack * .31f);
            SilkPass(0, p0, p0 + left * (.82f * slack) + down * .42f * slack,
                p1 + left * .62f + down * .18f * slack, p1, .034f);
            SilkPass(1, p1, p1 + right * (.20f + 1.13f * slack) + up * .18f, p2 + right * (.88f * slack), p2, .065f);
            SilkPass(2, p2, p2 + left * (1.72f * slack), p3 + left * (1.77f * slack) + up * .34f, p3, .048f);
            SilkPass(3, p3, p3 + right * (1.91f * slack) + down * (.31f * slack),
                p4 + right * (1.81f * slack) + up * .17f, p4, .079f);
            SilkPass(4, p4, p4 + left * (1.47f * slack), p5 + left * (.68f * slack) + down * .066f, p5, .046f);
            SilkPass(5, p5, p5 + right * (.42f + 1.92f * slack) + down * (.56f * leap),
                p6 + right * (2.17f * slack) + up * (.41f * slack), p6, .053f);

            void SilkPass(int k, Vector2 from, Vector2 c1, Vector2 c2, Vector2 to, float width) {
                var back = k % 2 == 0;
                float advance = Clamp01(progress - k);
                if (advance <= 0 || back != behind) return;
                float taut = EaseAfter(h, .146f, .093f);
                for (int i = 0; i <= 44; i++) {
                    float u = i * advance / 44f;
                    var p = Bezier(from, c1, c2, to, u);
                    _filament[i] = p;
                }
                var alphaNow = a * Min(1f, advance * 4f) * (back ? .81f : 1f);
                if (!back) {
                    Stroke(_filament, .13f, Alpha(Abyss, .53f * alphaNow), .52f);
                    Stroke(_filament, width * 4.4f, Alpha(White, .17f * alphaNow), .52f);
                }
                Stroke(_filament, width * 2.2f, Alpha(White, .34f * alphaNow), .38f);
                Stroke(_filament, width * (1 + .16f * taut), Alpha(Pearl, alphaNow), .25f);
                if (advance < 1) {
                    var p = _filament[44];
                    var v = (p - _filament[43]).normalized;
                    NeedleFlare(p, v, .47f, .037f, a);
                    Glow(p, .376f, .35f, Alpha(White, .76f * a));
                }
            }
        }

        private void NeedleFlare(Vector2 p, Vector2 v, float len, float width, float alpha) {
            if (len <= 0f || alpha <= .004f) return;
            var n = Perp(v);
            var a = p - v * (len * 1.24f);
            var b = p + v * (len * .81f);
            var gleam = Alpha(Pearl, alpha);
            mesh.Triangle(p + n * width, a, p - n * width, gleam);
            mesh.Triangle(p + n * width, b, p - n * width, gleam);
            Glow(p, len * 1.34f, width * 5f, Alpha(White, .77f * alpha), Atan2(v.y, v.x));
        }

        private void StrikeLight(Vector2 p, Vector2 dir, float h) {
            var f = 1 - Ease((h - .008f) / .084f);
            var path = dir * 1.47f;
            var n = Perp(dir);
            NeedleFlare(p, dir, 3.9f, .18f * f, f);
            var outward = .08f + .6f * EaseOut(h / .096f);
            var start = p + dir * outward;
            var upper = start + path * .43f + n * 1.98f;
            var lower = start - path * .56f - n * 1.78f;
            Blade(lower, p + n * .28f + path * .12f, start - n * .28f + path * .11f, upper, .256f * f, White, f);
            Arc(lower - n * .41f, p + path * .38f, start - n * .24f + path * .34f, upper + dir * .2f, .064f * f, White, f);
            Glow(p, 2.24f, 2.05f, Alpha(Pearl, f * .91f));
            Glow(p, 1.31f, 1.3f, Alpha(White, f));
            for (int k = 0; k < 6; k++) {
                var v = Dir(-1.57f + .72f * k + .28f * Seed(k));
                var q = p + v * (.56f + Seed(k) * 1.37f + outward);
                var edge = Perp(v) * (.057f * f);
                mesh.Quad(p - edge, p + edge, q, q, Alpha(White, f), Alpha(White, .45f * f));
            }
        }

        private void PullTight(Vector2 a, Vector2 b, Vector2 dir, Vector2 n, float h) {
            var t = h - .186f;
            var r = EaseOut(t / .091f);
            var tail = Ease((t - .066f) / .165f);
            var fade = 1 - Ease((t - .065f) / .094f);
            var from = Vector2.Lerp(a - dir * .98f, b, tail);
            var to = Vector2.Lerp(a, b + dir * .68f, r);
            var mid = Vector2.Lerp(from, to, .46f);
            float twang = .30f * Sin(t * 37f) * fade;
            if (fade > .001f) {
                var p = mid + n * twang;
                var q = Vector2.Lerp(p, to, .47f);
                Arc(from, p, q, to, .23f * fade, White, .43f * fade);
                Blade(from, p, q, to, .124f * fade, Pearl, .96f * fade);
                Arc(from, p, q, to, .075f, White, fade);
                Glow(to, .43f, .36f, Alpha(Pearl, fade));
            }
            var drift = Ease((t - .046f) / .295f);
            if (drift < 1f) {
                var start = Vector2.Lerp(mid, b, drift);
                var tip = b + dir * (.17f + 1.69f * drift);
                var flex = Sin(drift * PI);
                Arc(start, b + n * (1.32f * flex), tip + n * (.84f * flex), tip - n * .33f * flex, .046f, Pearl, flex * .86f);
            }
        }

        private void Scatter(Vector2 dir, Vector2 n, float h) {
            for (int i = 0; i < 25; i++) {
                var side = i % 2 == 0 ? 1f : -1f;
                var k = Seed(i + 4);
                var delayed = i >= 10;
                var start = delayed ? .161f + k * .099f : Seed(i) * .033f;
                var t = (h - start) / (delayed ? .19f + .136f * Seed(i + 1) : .265f + Seed(i + 9) * .121f);
                if (t < 0f || t >= 1f) continue;
                var p = delayed ? _impact * k : _impact;
                var v = delayed ? (dir * (k - .52f) + n * (side * (.72f + Seed(i)))) : Dir(side * (.15f + 1.61f * k));
                var span = delayed ? 1.05f : 1.53f + Seed(i + 17) * 1.69f;
                var pos = p + v * (span * EaseOut(t)) + Vector2.down * (1.26f * t * t);
                var vel = (v * (1.8f * (1 - t) * (1 - t)) + Vector2.down * (.82f * t)).normalized;
                var width = (.042f + .085f * Seed(i + 18)) * (1 - .73f * t);
                var extent = width * (1 + 2.23f * (1 - t) * (1 - t));
                var f = 1 - Ease((t - .38f) / .62f);
                var tint = i % 3 == 0 && (delayed || k > .56f) ? Pearl : Abyss;
                if (!delayed && t > .15f && pos.x < _tip.x + 1.16f && pos.y > _tip.y - .45f && pos.y < _tip.y + 1.14f) continue;
                InkDrop(pos, vel, width, extent, tint, f);
                if (tint.r > .75f) Glow(pos, .31f, .24f, Alpha(White, .54f * f));
                var satellite = pos - vel * (extent * 1.8f) + Perp(vel) * (.23f * k);
                InkDrop(satellite, vel, width * .42f, width * .56f, tint, .85f * f);
            }
        }
    }
}
