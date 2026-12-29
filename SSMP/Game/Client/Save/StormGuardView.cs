using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal readonly record struct StormGuardPose(Vector2 Wind, Vector2 Pivot, Vector2 Contact, Vector2 Exit,
    Vector2 Target, float Side, float Age, float ClashAge, float DashAge, float CatchAge, float CutAge,
    float CloseAge, bool AtWind, int Cuts);

internal sealed partial class SilkComboView {
    private StormGuardView? _guard;

    internal void DrawStormGuard(GameObject caster, GameObject defender, StormGuardPose pose) {
        if (_failed) return;
        try {
            _guard ??= new StormGuardView(this);
            if (caster == null || defender == null || pose.Age < 0f ||
                !Begin((Vector3) pose.Pivot + Vector3.back * .55f)) {
                _guard.Visibility.Clear();
                Hide();
                return;
            }
            _guard.Draw(pose);
            Finish();
            _guard.Visibility.ApplyGuard(caster, pose);
        } catch (System.Exception error) {
            Fail(error);
        }
    }

    private sealed class StormGuardView(SilkComboView mesh) {
        internal readonly StormVisibility Visibility = new();
        private static readonly Color Silk = new(1f, .995f, .964f);
        private static readonly Color Frost = new(.84f, .907f, .98f);
        private static readonly Color Rim = new(.177f, .215f, .28f);
        private static readonly Color Pearl = new(.91f, .948f, .996f);
        private static readonly float[] Bands = [-4.3f, -1.39f, -.68f, -.33f, .34f, .68f, 1.39f, 4.3f];
        private static readonly float[] Lights = [0f, .095f, .32f, 1f, 1f, .32f, .095f, 0f];
        private static readonly float[] Edge = [-.72f, -.43f, .43f, .72f];
        private readonly Vector2[] _path = new Vector2[65];
        private Vector2 _forward;

        internal void Draw(StormGuardPose pose) {
            _forward = Vector2.right * pose.Side;
            var wind = pose.Wind - pose.Pivot;
            var contact = pose.Contact - pose.Pivot + _forward * (pose.AtWind ? 1.04f : .67f) + Vector2.up * .16f;
            if (pose.CloseAge < .25f) {
                Shelter(wind, contact, pose.Age, pose.CloseAge, pose.ClashAge >= 0f, pose.AtWind);
            }
            if (pose.ClashAge is >= 0f and < .48f) Answer(contact, pose.ClashAge);
            if (pose.DashAge is >= 0f and < .73f) Echoes(wind, pose.Exit - pose.Pivot, pose.DashAge);
            var target = pose.Target - pose.Pivot;
            if (pose.DashAge > .33f && pose.Cuts < 3) Marks(target, pose.DashAge, pose.CatchAge, pose.Cuts);
            if (pose.Cuts > 0 && pose.CutAge is >= 0f and < .38f) Cut(target, pose.CutAge, pose.Cuts);
        }

        private Vector2 Direction(float angle) => _forward * Cos(angle) + Vector2.up * Sin(angle);
        private static float Bell(float a) => Exp(-a * a);
        private static float Taper(float a) => Pow(Max(0, Sin(PI * a)), .68f);
        private static float Ease(float t) => SmoothStep(0f, 1f, t);
        private static float Out(float t) => 1f - Pow(1f - Clamp01(t), 3f);
        private static Vector2 Turn(Vector2 v) => new(-v.y, v.x);
        private static float Seed(int i) => Repeat(Sin(i * 37.83f + 1.32f) * 235.13f, 1f);

        private static Color Tint(Color color, float alpha) {
            color.a = Clamp01(alpha);
            return color;
        }

        private void Glow(Vector2 point, Vector2 axis, float length, float width, float alpha) =>
            mesh.Glow(point, axis, Turn(axis), length, width, Silk, alpha);

        private void Stroke(int count, float width, float alpha, bool rim = false, float peak = .78f) {
            if (alpha < .005f || width < .001f) return;
            var bands = rim ? Edge : Bands;
            for (var i = 0; i < count; i++) {
                var tangent = _path[Min(i + 1, count - 1)] - _path[Max(i - 1, 0)];
                var u = i / (float) (count - 1);
                var edge = Pow(Max(0f, Sin(u * PI)), .62f);
                var weight = width * edge * (.6f + .29f * u + .92f * Bell((u - peak) * 7f));
                var normal = Turn(tangent.normalized) * weight;
                for (var j = 0; j < bands.Length; j++) {
                    var tint = rim ? Tint(Rim, j is 0 or 3 ? 0f : alpha) : Tint(Silk, alpha * Lights[j]);
                    mesh.GridVertex(_path[i] + normal * bands[j], tint, i, j, bands.Length);
                }
            }
        }

        private void Arc(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float width, float alpha, bool rim = false) {
            if (alpha < .005f) return;
            for (var i = 0; i <= 32; i++) _path[i] = Cubic(a, b, c, d, i / 32f);
            if (rim) Stroke(33, width * 2.14f, alpha * .77f, true);
            Stroke(33, width, alpha);
        }

        private void Blade(Vector2 a, Vector2 b, float radius, Color color, float alpha, float swell = .30f,
            float curvature = 0f) {
            if (radius < .003f || alpha <= .002f) return;
            var cross = Turn((b - a).normalized);
            var tint = Tint(color, alpha);
            for (var i = 0; i <= 40; i++) {
                var u = i / 40f;
                var shift = Sin(u * PI);
                var w = radius * Pow(Max(0, shift), .76f) * (.7f + .40f * Bell((u - swell) * 5.5f));
                var p = Vector2.Lerp(a, b, u) + cross * (curvature * shift);
                mesh.GridVertex(p + cross * w, tint, i, 0, 2);
                mesh.GridVertex(p - cross * w, tint, i, 1, 2);
            }
        }

        private void Flare(Vector2 p, Vector2 v, float scale, float light) {
            if (light < .008f) return;
            var normal = Turn(v);
            Glow(p, v, scale * 2.4f, scale * .64f, .86f * light);
            Glow(p, normal, scale * 1.72f, scale * .38f, light * .68f);
            Blade(p - v * scale * 1.46f, p + v * scale * 1.11f, scale * .064f, Silk, light, .52f);
            Blade(p - normal * scale * .96f, p + normal * scale * 1.16f, scale * .042f, Silk, light, .49f);
        }

        private static Vector2 Cubic(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float u) {
            var v = 1 - u;
            return a * (v * v * v) + (b * v + c * u) * (3 * v * u) + d * (u * u * u);
        }

        private void Shelter(Vector2 wind, Vector2 stop, float age, float closed, bool spent, bool inStorm) {
            var set = Ease(age / .139f);
            var coast = Max(0, closed);
            var open = 1f - Ease(coast / (spent ? .182f : .242f));
            if (open <= .001f) return;
            var inward = spent ? Out(coast / .203f) : Ease(coast / .242f);
            var cast = Vector2.up * .27f + _forward * .34f;
            var axis = (wind - cast).normalized;
            var rise = Turn(axis) * Sign(axis.x);
            var tie = Vector2.Lerp(cast, wind, set);
            var creak = .18f + .47f * Sin(age * 9.3f);
            var light = Ease(age / .07f) * open;
            var tension = spent ? 0f : 1f;
            var strandEnd = Vector2.Lerp(tie, spent ? stop : cast, inward);
            var root = Vector2.Lerp(cast, spent ? stop : cast, inward * .71f);
            var edge = Vector2.Lerp(root, strandEnd, .33f) + rise * (.73f + creak) * tension;
            Arc(root, edge, Vector2.Lerp(root, strandEnd, .71f) - rise * .78f * tension, strandEnd, .071f, light, true);
            if (set < 1f) Flare(tie, axis, .82f, Taper(set));
            var bloom = Ease((age - .055f) / .152f);
            var r = (1.11f + 1.7f * bloom + .09f * Sin(age * 10.3f)) * (spent ? 1f : open);
            var centre = wind + Vector2.up * .19f;
            for (var pass = 0; pass < 2; pass++) {
                var s = pass == 0 ? 1 : -1;
                var tilt = s * (.76f + .083f * Sin(age * 6.8f + pass));
                var major = Direction(tilt);
                var minor = Turn(major);
                var phase = age * (2.79f + .6f * pass) + pass * 2.41f;
                var height = r * (.59f + .03f * Cos(phase * 1.5f));
                for (var limb = -1; limb <= 1; limb += 2) {
                    var omega = phase + limb * 1.57f;
                    for (var i = 0; i <= 64; i++) {
                        var u = i / 64f;
                        var a = omega + 3.48f * (u - .52f);
                        var radial = 1f + .024f * Sin(3 * a + phase);
                        var q = centre + major * (Cos(a) * r * radial * 1.19f) + minor * (Sin(a) * height);
                        var pull = spent ? Ease(inward * (.79f + .21f * u)) : 0f;
                        _path[i] = Vector2.Lerp(q, stop, pull);
                    }
                    var width = limb == s ? .091f : .055f;
                    var alpha = light * bloom * (limb == s ? 1f : .78f);
                    Stroke(65, width * 1.94f, alpha * .70f, true, .54f);
                    Stroke(65, width, alpha, false, .54f);
                    var glint = Bell((Repeat(age * .98f + .13f * pass + .34f * limb, 1f) - .44f) * 7f) * alpha;
                    Flare(_path[36], major, .61f, glint * .83f);
                }
            }
            if (spent) {
                var d = (stop - (inStorm ? wind : cast)).normalized;
                var pulse = 1 - Ease(coast / .171f);
                var w = Out(coast / .14f);
                for (var s = -1; s <= 1; s += 2) {
                    var front = stop + _forward * (.44f + w * .68f);
                    var wing = Vector2.up * s * (s > 0 ? 1f : .68f);
                    var tip = stop - _forward * (.57f + 1.63f * w) + wing * (1.64f + 1.55f * w);
                    Arc(stop - wing * .28f, front + wing * .42f, front + wing * 1.86f, tip, .155f, pulse, true);
                }
                Glow(stop, d, 2.41f, 1.01f, pulse * .61f);
            }
        }

        private void Answer(Vector2 p, float t) {
            var pinch = Out(t / .15f);
            var alpha = 1 - Ease((t - .06f) / .21f);
            if (alpha < .002f) return;
            var normal = (Vector2.up + _forward * .36f).normalized;
            var high = 1.72f + pinch * .67f;
            Blade(p - normal * 1.12f, p + normal * high, .084f, Silk, alpha, .37f);
            Flare(p, _forward, 1.34f, alpha);
            for (var s = -1; s <= 1; s += 2) {
                var up = Vector2.up * s;
                var e = p + up * (.68f + 1.48f * pinch) * (s < 0 ? .44f : 1f) - _forward * pinch;
                Arc(p - _forward * .74f, p + _forward * 1.37f, p + up * 1.76f, e, .102f, alpha);
            }
            var travel = Out(t / .35f);
            var tint = Tint(Silk, alpha);
            for (var i = 0; i < 8; i++) {
                var angle = (Seed(i) - .52f) * 3.53f;
                var d = Direction(angle);
                var tip = p + d * travel * (1.33f + 1.44f * Seed(i + 4));
                var basePoint = tip - d * .54f;
                var middle = tip - d * .19f;
                var edge = Turn(d) * .04f;
                mesh.Triangle(basePoint, middle + edge, tip, tint);
                mesh.Triangle(basePoint, tip, middle - edge, tint);
            }
        }

        private void Echoes(Vector2 wind, Vector2 end, float t) {
            var span = end.magnitude;
            var z = Ease((t - .043f) / .139f);
            if (t < .45f) {
                var after = Ease((t - .16f) / .29f);
                var a = _forward * (span * after * .7f);
                var b = _forward * (span * z) + Vector2.up * (.40f * z);
                if (z > .08f) {
                    Blade(a, b, .088f, Pearl, (1 - after) * .88f, .67f, .024f);
                    Glow(b, _forward, 2.4f, .33f, Taper(z));
                }
            }
            for (var j = 0; j < 2; j++) {
                var shift = t - (j == 0 ? 0f : .057f);
                var u = Clamp01(shift / .397f);
                var opacity = Ease(shift / .076f) * (1 - Ease((shift - .32f) / .174f));
                if (opacity <= .004f) continue;
                var high = j == 0;
                var d = high ? 1f : -1f;
                var b = wind + Vector2.up * (high ? 1f : -.71f);
                var windAhead = wind.x * _forward.x > 0;
                var h1 = (windAhead ? wind + _forward * .82f : -_forward * 1.3f) + Vector2.up * (high ? 4.34f : -.34f);
                var h2 = end * .60f + Vector2.up * (high ? 2.56f : 1.93f);
                var e = end + _forward * .49f + Vector2.up * (high ? .56f : .33f);
                var travel = Ease(u);
                var tail = Clamp01((shift - .118f) / .38f);
                var from = Min(travel, Ease(tail));
                var at = Cubic(b, h1, h2, e, travel);
                var axis = (Cubic(b, h1, h2, e, Min(1f, travel + .023f)) -
                    Cubic(b, h1, h2, e, Max(0f, travel - .023f))).normalized;
                var up = Turn(axis) * _forward.x;
                for (var i = 0; i < 3; i++) {
                    for (var k = 0; k <= 52; k++) {
                        var v = k / 52f;
                        var x = Lerp(from, travel, v);
                        var wave = .19f * Sin(x * 11.4f + shift * 16f + i * .97f) * d;
                        var off = ((i == 0 ? 0f : i == 1 ? -.26f : .24f) + wave) * Taper(v);
                        _path[k] = Cubic(b, h1, h2, e, x) + Vector2.up * off;
                    }
                    if (i == 0) Stroke(53, .179f, .43f * opacity, true, .86f);
                    Stroke(53, i == 0 ? .09f : .037f, (i == 0 ? .94f : .65f) * opacity, false, .83f);
                }
                var glow = opacity * (1 - Ease((shift - .31f) / .136f));
                Glow(at, axis, 1.94f, .84f, glow * .68f);
                Blade(at - axis * 2.28f - up * .27f, at + axis * 1.67f + up * .06f, .043f, Silk, glow, .76f);
                var a = at - axis * .13f + up * .35f;
                Blade(a - axis * 1.28f, a + axis * .60f, .345f, Frost, .33f * glow, .71f, -.056f);
                for (var c = -1; c <= 1; c += 2) {
                    var dir = up * c;
                    Arc(a - axis * 1.19f + dir * .72f + up * .17f, a - axis * .22f + dir * .24f,
                        a + axis * .33f + dir * .35f, a + axis * .59f - up * .05f, .125f, .92f * glow);
                    Blade(a - axis * .43f + dir * .16f, a + axis * .50f, .106f, Silk, .41f * glow, .64f, c * .083f);
                    var heel = at - axis * (2.66f + .53f * c) + dir * .47f;
                    Arc(heel, heel + axis * .63f - up * .76f, at - axis * .79f + dir * .27f,
                        at + axis * .22f, .16f, .64f * glow);
                }
            }
        }

        private void Marks(Vector2 p, float t, float release, int step) {
            var settle = Clamp01(release / .15f);
            var pulled = Ease(settle);
            var fade = 1f - Ease(release < 0f ? (t - .75f) / .14f : (release - .25f) / .12f);
            if (fade <= .001f) return;
            for (var i = 0; i < 4; i++) {
                var a = i switch { 0 => .71f, 1 => -.53f, 2 => .29f, _ => -1.04f };
                var d = Direction(a);
                var bent = Turn(d) * _forward.x;
                var u = Ease((t - .33f - i * .045f) / .13f);
                var alpha = u * fade * (step == 0 ? .91f : .38f);
                var k = Seed(i + 21);
                var r = (1.84f + k * 1.55f) * (.84f + pulled * .16f);
                var sign = i % 2 == 0 ? 1 : -1;
                var origin = p + bent * (sign * (.72f - .38f * pulled) + .13f * i - .18f);
                var b = origin + d * (r * sign);
                var to = Vector2.Lerp(b, origin - d * (r * sign), u);
                var h = (.44f - .42f * pulled) * -sign;
                Arc(b, Vector2.Lerp(b, to, .31f) + bent * h, Vector2.Lerp(b, to, .74f) - bent * h * .33f,
                    to, .039f + pulled * .024f, alpha, true);
                if (u < 1f) Flare(to, d, .47f, Taper(u) * .75f * fade);
                var glint = Bell((settle - .78f - i * .041f) / .155f) * alpha;
                Flare(origin + d * (r * (i % 2 == 0 ? -.67f : .57f)), d, .65f, glint);
            }
        }

        private void Cut(Vector2 p, float t, int count) {
            if (count < 3) {
                var d = Direction(count == 1 ? .36f : -.49f);
                var src = p + Vector2.up * (count == 1 ? -.31f : .43f);
                var bright = 1f - Ease(t / .082f);
                var half = 2.42f + .88f * Out(t / .065f);
                var start = src - d * half;
                var end = src + d * half;
                Glow(src, d, 3.07f, .60f, .69f * bright);
                Blade(start, end, .145f, Rim, .88f * bright * bright, .62f);
                Blade(start, end, .087f, Silk, bright, .62f);
                for (var i = -1; i <= 1; i += 2) {
                    var h = d * i;
                    Blade(src + h * 1.21f + Vector2.up * .17f, src + h * (half + .65f) + Vector2.up * .23f,
                        .026f, Silk, bright, .26f);
                }
                return;
            }
            var flare = 1 - Ease((t - .021f) / .055f);
            var silk = 1 - Ease((t - .042f) / .142f);
            var k = Out(t / .093f);
            var shrink = Ease((t - .066f) / .127f);
            Glow(p, _forward, 3.4f, 2.43f, .68f * flare);
            for (var i = 0; i < 2; i++) {
                var a = i == 0 ? .78f : -.606f;
                var axis = Direction(a);
                var normal = Turn(axis) * _forward.x;
                var end = i == 0 ? 4.13f : 3.57f;
                var sign = i == 0 ? 1 : -1;
                var scale = .87f + .17f * k;
                var start = p - axis * (i == 0 ? 2.83f : 4.44f) * scale;
                var dest = p + axis * end * scale;
                var strength = silk * (i == 0 ? 1f : .90f);
                Glow(p, axis, 5.26f, .61f, .78f * flare);
                Blade(start, dest, .191f, Rim, .71f * strength, .56f);
                Blade(start, dest, .143f, Silk, strength, .53f);
                for (var j = -1; j <= 1; j += 2) {
                    var outer = j < 0 ? start : dest;
                    var to = outer + axis * j * (.55f + .83f * k);
                    var u = Vector2.Lerp(p, to, shrink * .79f);
                    Blade(u, to, .086f, Silk, 1 - Ease((t - .044f) / .139f), .34f);
                    var shift = normal * sign * j;
                    Arc(p + axis * j * .28f, Vector2.Lerp(p, to, .46f) + shift * .085f,
                        to + shift * (.21f + .53f * k) - axis * j * .73f, to + shift * .22f, .053f, .94f * silk);
                    Flare(Vector2.Lerp(p, to, .71f + .16f * k), axis, .67f, .78f * flare);
                }
            }
            for (var j = 0; j < 19; j++) {
                var v = Clamp01(t / (.21f + .16f * Seed(j + 15)));
                if (v >= 1f) continue;
                var size = Seed(j + 6);
                var d = Direction(Seed(j * 17 + 10) * 2f * PI);
                if (d.y < -.51f) d.y *= -.75f;
                var offset = Turn(d);
                var q = p + d * (.57f + Out(v) * (1.52f + size * 2.61f)) - Vector2.up * (v * v * .82f);
                var m = (.31f + size * .64f) * (1f - v);
                var alpha = Taper(v);
                if (j % 4 == 0) Arc(q - d * m * 1.44f, q + offset * .56f - d * m, q - offset * .32f, q, .061f, alpha);
                else Blade(q - d * m, q, .026f + .041f * size, j % 3 == 1 ? Frost : Silk, alpha, .77f, size * .047f);
            }
        }
    }
}
