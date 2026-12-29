using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal sealed partial class SilkComboView {
    internal void DrawBindCue(Vector3 from, Vector3 to, float age, float remaining) {
        if (_failed) return;
        try {
            if (age < 0f || remaining <= 0f) {
                Hide();
                return;
            }
            Orient(to - from);
            from.z -= .21f;
            if (!Begin(from)) return;
            _cocoon ??= new TwinCocoonView(this);
            _cocoon.Cue(age, remaining);
            Finish();
        } catch (System.Exception error) {
            Fail(error);
        }
    }

    private sealed class TwinCocoonView(SilkComboView mesh) {
        private static readonly Color Ink = new(.022f, .024f, .049f);
        private static readonly Color Pearl = new(.89f, .94f, .98f);
        private static readonly Color SilkBlue = new(.25f, .78f, 1f);
        private static readonly Color DeepBlue = new(.05f, .36f, .88f);
        private static readonly Vector2 Centre = Vector2.up * .22f;
        private Vector2 _axis, _normal;
        private float _half;

        private static float Ease(float t) => SmoothStep(0f, 1f, t);
        private static float Unwind(float t) => 1f - Pow(1f - Clamp01(t), 3f);
        private static float Seed(int n) => Repeat(Sin(n * 18.71f + 4.23f) * 571.17f, 1f);
        private static Vector2 Perp(Vector2 v) => new(-v.y, v.x);
        private Vector2 Local(float x, float y) => Centre + _axis * x + _normal * y;

        internal void Cue(float age, float remaining) {
            var reach = Max(1.1f, mesh._half * 1.52f) * Unwind(age / .24f);
            var fade = Ease(age / .12f) * Ease(remaining / .55f);
            for (var i = -1; i <= 1; i++) {
                var phase = age * 5.2f + i * 2.1f;
                var length = reach * (1f - .14f * Abs(i) + .06f * Sin(phase));
                var alpha = fade * (i == 0 ? .92f : .68f);
                for (var j = 0; j <= 24; j++) {
                    var t = j / 24f;
                    var wave = .19f * Sin(phase - t * 6.7f) + i * (.32f * t - .09f);
                    mesh.Path[j] = mesh._axis * (length * t) + mesh._normal * wave +
                        Vector3.up * (.22f + .48f * Sin(PI * t) + .34f * t);
                }
                Strand(25, (i == 0 ? .047f : .032f) * Lerp(.25f, 1f, remaining), alpha, true);
                var drift = Repeat(age * 1.32f + i * .33f, 1f);
                var k = Min(23, (int) (drift * 24f));
                var point = Vector3.Lerp(mesh.Path[k], mesh.Path[k + 1], drift * 24f - k);
                mesh.Glow(point, mesh._axis, mesh._normal, .48f, .21f, Pearl, alpha * Sin(PI * drift));
            }
        }

        internal void Draw(ComboShow show, float age, float fade, Vector2 firstDrift, Vector2 secondDrift) {
            _axis = mesh._axis;
            _normal = mesh._normal;
            _half = mesh._half;
            var since = Time.time - (mesh.BrokenShell?.At ?? float.PositiveInfinity);
            if (show.Phase == ComboPhase.Burst) {
                var t = age / show.Duration;
                Open(t, show.Radius, show.CocoonBlock != 0);
                if (mesh.BrokenShell is { } crack && since is >= 0f and < CocoonCrack.Duration) {
                    Crack(show.CocoonBlock == 1 ? -1 : 1, crack.Radius, since / CocoonCrack.Duration);
                }
                if ((show.Mask & 1) != 0) Transfer(-1, t, false, firstDrift);
                if ((show.Mask & 2) != 0) Transfer(1, t, show.Mask == 3, secondDrift);
                return;
            }

            var shell = 1f - Ease(since / .12f);
            var weave = Unwind(age / .20f);
            if (age < .20f && _half > .12f) {
                var slack = 1f - Unwind(age / .09f);
                var bow = Vector2.up * (.75f * slack);
                Arc(Local(-_half, 0f), Local(-_half * .4f, .38f * slack) + bow,
                    Local(_half * .4f, -.38f * slack) + bow, Local(_half, 0f),
                    .045f + .025f * (1f - slack), 1f - Ease((age - .09f) / .11f), true);
            }
            var breath = Sin(age * 8f);
            var radius = show.Radius * (.84f + .16f * weave + .025f * breath);
            var light = (.80f + .20f * shell) * fade;
            mesh.Glow(Centre, _axis, _normal, _half + radius, radius * 1.3f, Ink, .30f * light);
            for (var side = -1; side <= 1; side += 2) {
                if (shell > 0f) Mantle(side, radius, age, weave, fade * shell, 0f);
                Wrap(side, age, weave, light);
                Tie(side, age, weave, light);
            }
            if (since is >= 0f and < CocoonCrack.Duration) {
                Crack(show.Mask == 1 ? -1 : 1, radius, since / CocoonCrack.Duration);
            }
        }

        private void Strand(int count, float width, float alpha, bool outline = false) {
            if (outline) mesh.Stroke(count, width * 1.85f, Ink, .83f * alpha, 1f);
            mesh.Stroke(count, width * 5.1f, Pearl, .10f * alpha, 1f);
            mesh.Thread(count, width, White, alpha);
        }

        private void Arc(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float width, float alpha, bool outline = false) {
            if (alpha < .005f) return;
            for (var i = 0; i <= 24; i++) {
                var t = i / 24f;
                var s = 1f - t;
                mesh.Path[i] = a * (s * s * s) + (b * s + c * t) * (3f * s * t) + d * (t * t * t);
            }
            Strand(25, width, alpha, outline);
        }

        private static readonly (float Edge, float Strength)[] Brush = [
            (-3.7f, 0f), (-1.15f, .14f), (-.54f, .41f), (-.31f, 1f), (.24f, .98f), (.57f, .29f),
            (1.6f, .09f), (3.5f, 0f)
        ];

        private void Mantle(int side, float radius, float age, float weave, float alpha, float split) {
            var phase = age * 5.4f + side * 1.07f;
            var wave = Sin(phase);
            var reach = _half + radius * (1.13f + .038f * wave);
            var height = radius * 1.32f + .076f * _half;
            var lift = Vector2.up * 1.11f;
            var sweep = .31f + .80f * weave - .71f * split + .045f * wave;
            var start = -.078f + .034f * Cos(phase) + .25f * split;
            const int steps = 64;
            for (var i = 0; i <= steps; i++) {
                var u = i / (float) steps;
                var angle = PI * (start + sweep * u);
                var x = Cos(angle);
                var y = Sin(angle);
                var irregular = Sin(3.7f * angle + phase) + .43f * Sin(7f * angle - phase * .62f);
                var span = reach * x + _half * .32f * x * y * y + .071f * irregular;
                var arch = height * y * (.988f + .061f * x + .032f * irregular);
                var curl = split * Sin(5f * u + side) * height;
                mesh.Path[i] = lift + Local(side * (span + .26f * curl), side * (arch + .4f * curl));
            }
            mesh.Stroke(steps + 1, .082f, Ink, .40f * alpha, .98f);
            var tint = White;
            for (var i = 0; i <= steps; i++) {
                var u = i / (float) steps;
                var tangent = (Vector2) (mesh.Path[Min(i + 1, steps)] - mesh.Path[Max(i - 1, 0)]);
                var crest = Sin(phase * .58f + u * 9.1f);
                var front = (u - .87f + .044f * wave) * 10.7f;
                var weight = (.048f + .026f * crest + .098f * Exp(-front * front)) *
                    Ease(u / .18f) * Ease((1f - u) / .085f);
                var offset = Perp(tangent.normalized) * weight;
                for (var j = 0; j < Brush.Length; j++) {
                    var band = Brush[j];
                    tint.a = alpha * band.Strength * (.91f + .09f * crest);
                    mesh.GridVertex(mesh.Path[i] + (Vector3) (offset * band.Edge), tint, i, j, Brush.Length);
                }
            }
            var tip = (Vector2) mesh.Path[56];
            var direction = (Vector2) (mesh.Path[57] - mesh.Path[55]).normalized;
            var normal = Perp(direction);
            var startWisp = (Vector2) mesh.Path[40];
            var tail = (Vector2) mesh.Path[60];
            mesh.Glow(tip, direction, normal, 1.47f, .52f, White, .82f * alpha);
            Arc(startWisp, tip - direction * 1.74f + normal * (.41f + .33f * wave),
                tip - direction * .54f + normal * .14f, tail, .037f, alpha * .78f);
            Arc(tip, tip + direction * .67f - normal * .21f, tail + direction * .74f - normal * .01f,
                tail + direction * .49f + normal * (.45f + .16f * wave), .044f, alpha * .91f);
            for (var j = 0; j < 10; j++) {
                var k = j + side * 13;
                var t = Repeat(age * (.71f + .35f * Seed(k)) + Seed(k + 7), 1f);
                var p = tip - direction * (Seed(k * 3) * 1.61f + .6f * t) +
                    normal * ((Seed(k + 5) - .5f) * 1.31f * t) + Vector2.up * (.46f * t * t);
                var v = (direction + normal * (.8f * Sin(t * 5.3f + j))).normalized;
                var length = (.053f + Seed(k + 9) * .22f) * (1f - t * .71f);
                mesh.Path[0] = p - v * length;
                mesh.Path[1] = p + Perp(v) * (.11f * length);
                mesh.Path[2] = p + v * length * .36f;
                mesh.Stroke(3, .026f + .023f * Seed(k + 12), Pearl, Sin(PI * t) * alpha, 1f);
            }
        }

        private void Wrap(int side, float age, float weave, float alpha) {
            if (side == 1) alpha *= Ease(_half / .82f);
            if (alpha < .005f) return;
            var p = Local(side * _half, 0f);
            var outward = _axis * side;
            var up = Vector2.up;
            var wave = Sin(age * 6.84f + side);
            var reach = 1.21f + .23f * wave;
            var low = p - up * (.55f + .13f * wave);
            var tip = p + outward * reach + up * (1.0f + .51f * wave);
            var hook = p - outward * (.72f + .50f * weave) + up * (.39f + .46f * wave);
            Arc(hook, low - outward * 1.3f - up * .42f, low + outward * 1.62f - up * .48f,
                tip, .062f, alpha * .93f, true);
            Arc(tip - up * .98f, low + outward * 2.05f, tip + up * .97f,
                tip - outward * .38f + up * .69f, .031f, alpha * .74f);
            Arc(p + outward * 1.59f + up * .27f, p + outward * .83f - up * .71f,
                low - outward * 1.42f, hook + up * .88f, .038f, alpha * .72f);
        }

        private void Tie(int side, float age, float weave, float alpha) {
            var opening = Min(1f, _half / 1.44f) * weave;
            if (opening < .01f) return;
            var tension = Sin(age * 6.7f + side * 1.83f);
            var along = _axis * side;
            var up = Vector2.up;
            var start = Local(side * (_half + .66f), 0f) - up * (.22f + .31f * tension);
            var knot = Local(.25f * tension - .13f, .17f * side) + up * (.22f + .25f * weave);
            var bow = _normal * (side * .79f + .31f * tension);
            var strength = alpha * opening;
            Arc(start, start - along * .54f - up * .91f, knot + along * .84f - bow * .79f, knot,
                .058f, strength, true);
            Arc(knot - along * .25f, knot - along * .72f + bow, start - along * 1.81f - up * .42f,
                start + along * .13f, .028f, .74f * strength);
            if (side < 0) {
                Arc(knot + along * .57f, knot + up * .87f, knot - along * 1.22f + up * .32f,
                    knot - along * .28f - up * .41f, .039f, .82f * strength);
            }
            mesh.Glow(knot, _axis, _normal, 1.30f, .82f, White, strength * .95f);
        }

        private void Crack(int side, float radius, float progress) {
            var spot = Local(side * (_half + radius * .85f), 0f);
            var fade = 1f - Ease(progress);
            var split = Unwind(progress * 1.8f);
            var inward = -_axis * side;
            mesh.Glow(spot, inward, _normal, 1.44f, 2.42f, White, fade);
            for (var i = -2; i <= 2; i++) {
                var v = inward * Cos(i * .73f) + _normal * Sin(i * .73f);
                var n = Perp(v);
                var ray = v * ((.27f + split) * (.82f + .89f * Seed(i)));
                mesh.Path[0] = spot + ray * progress * .51f;
                mesh.Path[1] = spot + ray * .36f + n * .09f;
                mesh.Path[2] = spot + ray * .53f - n * .085f;
                mesh.Path[3] = spot + ray;
                Strand(4, .106f * fade, fade, true);
            }
            Scatter(spot, progress, 13, 1.7f, side);
        }

        private void Open(float t, float radius, bool broken) {
            var flash = 1f - Ease(t / .30f);
            var split = Unwind(t / .64f);
            mesh.Glow(Centre, _axis, _normal, _half + radius, 1.3f, White, flash * .67f);
            for (var side = -1; side <= 1; side += 2) {
                var p = Local(_half * side, 0f);
                mesh.Glow(p, Vector2.right, Vector2.up, 1.42f, 2.94f, White, flash);
                if (!broken && t < .64f) Mantle(side, Lerp(1.45f, radius, split), 0f, 1f, 1f - Ease(t / .64f), split);
                for (var i = 0; i < 5; i++) {
                    var u = Clamp01((t - .027f * i) / .77f);
                    if (u is <= 0f or >= 1f) continue;
                    var pull = Unwind(u);
                    var twist = Sin(i * 2.35f + u * 6.18f);
                    var lift = Vector2.up * (.94f + 2.12f * Seed(i + 2)) * pull;
                    var reach = _axis * side * (.72f + i * .54f) * pull;
                    var wave = _normal * (.6f + .38f * pull) * twist;
                    var tip = p + reach + lift + wave * .27f - Vector2.up * (u * u);
                    Arc(Vector2.Lerp(p, tip, u * u), p + wave + lift * pull, tip - wave - reach * .34f,
                        tip, .036f + .042f * Seed(i), 1f - Ease(u));
                }
                Scatter(p, t, 24, radius, side);
            }
        }

        private void Scatter(Vector2 p, float t, int count, float reach, int side) {
            for (var i = 0; i < count; i++) {
                var seed = Seed(i + side * 17);
                var u = Clamp01(t * (1f + .34f * seed));
                if (u >= 1f) continue;
                var angle = i * 2.4f + seed * .56f + .33f * side;
                var drift = new Vector2(Cos(angle), Sin(angle) * .64f + .54f);
                var extent = reach * (.48f + .77f * Seed(i + 3));
                var point = p + drift * (Unwind(u) * extent) - Vector2.up * (1.12f * u * u);
                var v = (drift + Vector2.right * (.39f * Sin(i + u * 11f)) - Vector2.up * u).normalized;
                var length = (.10f + .32f * seed) * (1f - u * .71f);
                mesh.Path[0] = point - v * length;
                mesh.Path[1] = point + Perp(v) * (.17f * length);
                mesh.Path[2] = point + v * (.49f * length);
                mesh.Stroke(3, .018f + .066f * seed, White, 1f - u * u, 1f);
            }
        }

        private void Transfer(int side, float t, bool lower, Vector2 drift) {
            var u = Ease((t - .10f) / .62f);
            var trail = Ease((t - .35f) / .51f);
            var fade = Ease(t / .13f) * (1f - Ease((t - .76f) / .24f));
            var lift = (lower ? -.83f : 1.12f + _half * .39f) * Sign(_normal.y);
            for (var i = 0; i <= 32; i++) {
                var q = Lerp(trail, u, i / 32f);
                var arc = Sin(PI * q);
                mesh.Path[i] = Local(side * (_half * (2f * q - 1f) + .37f * Sin(q * 2f * PI)), lift * arc) +
                    Vector2.up * (.36f * arc) + drift * q;
            }
            mesh.Stroke(33, .31f, DeepBlue, fade * .52f, 1f);
            mesh.Stroke(33, .116f, SilkBlue, fade, 1f);
            mesh.Stroke(33, .036f, White, fade, 1f);
            var head = mesh.Path[32];
            var pulse = .77f + .69f * Sin(PI * Ease((t - .63f) / .37f));
            mesh.Glow(head, Vector2.right, Vector2.up, 1.21f * pulse, 1.58f * pulse, DeepBlue, fade);
            mesh.Glow(head, Vector2.right, Vector2.up, .77f * pulse, .92f * pulse, SilkBlue, fade);
            mesh.Glow(head, Vector2.right, Vector2.up, .33f * pulse, .51f * pulse, White, fade);
        }
    }
}
