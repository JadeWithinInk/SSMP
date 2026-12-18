using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal sealed class StormEchoView() : SilkMesh("SSMP storm echo", 9) {
    private const int Steps = 40;
    private static readonly Color Pearl = new(.90f, .94f, .99f);
    private static readonly Color Ink = new(.042f, .052f, .077f);
    private static readonly float[] Bands = [-2.4f, -.92f, -.47f, -.29f, .29f, .47f, .92f, 2.4f];
    private static readonly float[] Lights = [0f, .10f, .50f, 1f, 1f, .50f, .10f, 0f];
    private bool _failed;

    internal void Antic(Vector3 from, Vector3 to, float fraction) {
        if (fraction is <= 0f or >= 1f) {
            Hide();
            return;
        }
        var span = to - from;
        span.z = 0f;
        var dir = span.normalized;
        from.z -= .19f;
        if (!Begin(from)) return;
        var end = Ease(fraction / .77f);
        var start = Ease((fraction - .23f) / .77f);
        var opacity = Pow(Sin(PI * fraction), .6f);
        for (var strand = 0; strand < 2; ++strand) {
            for (var i = 0; i <= Steps; ++i) {
                var t = Lerp(start, end, i / (float) Steps);
                var bow = Sin(t * PI);
                var bend = Sin(t * 7.2f - fraction * 2.9f) * (.21f + .03f * span.magnitude);
                Path[i] = span * t + Vector3.up * (bow * (.53f + (strand == 0 ? bend : -bend)));
            }
            var width = strand == 0 ? .041f : .029f;
            Stroke(Steps + 1, width * 3f, Ink, opacity * .31f, 1f);
            Stroke(Steps + 1, width * 1.9f, Pearl, opacity * .25f, 1f);
            Stroke(Steps + 1, width, White, opacity * .91f, 1f);
        }
        var tip = .15f + .20f * Ease((fraction - .50f) / .28f);
        Glint(Path[Steps], dir * 1.35f, Perp(dir), tip, Pearl, opacity);
        Finish();
    }

    internal void Draw(Vector3 centre, float age, float remaining, bool primed, float consumedAge = -1f) {
        if (_failed) return;
        var caught = consumedAge >= 0f;
        if (age < 0f || consumedAge >= .16f || (!caught && !primed && remaining <= 0f)) {
            Hide();
            return;
        }
        try {
            centre.z -= .22f;
            if (!Begin(centre)) return;
            var pull = Clamp01(consumedAge / .16f);
            var drift = caught || primed ? 0f : 1f - Ease(remaining / .21f);
            var light = caught || primed ? .98f : .77f + .19f * Exp(-6f * age);
            var spin = 3.32f * age + 1.15f * (1f - Exp(-5.6f * age));
            var alpha = light * (1f - drift) * (1f - Ease((pull - .40f) / .60f));
            for (var i = 0; i < 3; i++) Curl(i, spin, age, drift, pull, alpha);
            Wisps(spin, age, drift, pull, alpha);
            Finish();
        } catch (System.Exception error) {
            _failed = true;
            DisposeMesh();
            SSMP.Logging.Logger.Warn($"Storm echo display unavailable: {error.Message}");
        }
    }

    private static float Ease(float t) => SmoothStep(0f, 1f, t);
    private static Vector3 Dir(float angle) => new(Cos(angle), Sin(angle));
    private static Vector3 Perp(Vector3 v) => new(-v.y, v.x);

    private void Curl(int strand, float spin, float age, float drift, float pull, float alpha) {
        var (phase, span, radius, width) = strand switch {
            0 => (.43f, 2.02f, .98f, .086f),
            1 => (3.04f, 1.64f, .95f, .076f),
            _ => (4.95f, 1.22f, .81f, .056f)
        };
        var sway = 5.8f * age + phase;
        var turn = spin + phase + .14f * Sin(sway);
        var sweep = span * (1f + .10f * Cos(sway) - .32f * drift);
        for (var i = 0; i <= Steps; i++) {
            var u = i / (float) Steps;
            var tip = Ease((u - .76f) / .24f);
            var take = Ease((pull - .33f * (1f - u) - .045f * strand) / .57f);
            var angle = turn + sweep * (u - .5f) - .39f * tip + 1.45f * take;
            var edge = radius - .22f * (1f - u) * (1f - u) - .19f * tip + .042f * Sin(6f * u - sway);
            Path[i] = Dir(angle) * (SilkCombo.StormRadius * (edge + .13f * drift) * (1f - take));
        }

        var strength = strand == 2 ? alpha * .77f : alpha;
        Stroke(Steps + 1, width * 1.46f, Ink, strength * .32f, 1f);
        for (var i = 0; i <= Steps; i++) {
            var u = i / (float) Steps;
            var taper = Pow(Max(0f, Sin(PI * u)), .63f);
            var tangent = Path[Min(i + 1, Steps)] - Path[Max(i - 1, 0)];
            var normal = Perp(tangent.normalized) * (width * taper * (.52f + .94f * u));
            var tint = Color.Lerp(Pearl, White, Ease(u * 1.55f));
            var opacity = strength * (.54f + .46f * Ease(u * 1.7f));
            for (var j = 0; j < Bands.Length; j++) {
                tint.a = Lights[j] * opacity;
                GridVertex(Path[i] + normal * Bands[j], tint, i, j, Bands.Length);
            }
        }
        if (strand == 2) return;
        for (var i = 0; i <= Steps; i++) {
            var u = i / (float) Steps;
            Path[i] *= .936f + .10f * Sin(u * 5.2f + sway * .61f);
        }
        Stroke(Steps + 1, .032f, Pearl, strength * .64f, 1f);
    }

    private void Wisps(float spin, float age, float drift, float pull, float alpha) {
        for (var i = 0; i < 12; i++) {
            var seed = Repeat(.618f * i + .23f, 1f);
            var wave = age * (6f + 3f * seed) + i * 1.73f;
            var radial = Dir(i * 2.4f + spin * (.80f + .44f * seed) + 1.56f * pull);
            var radius = 1.64f + .84f * seed + .17f * Sin(wave) + .45f * drift;
            var take = Ease((pull - seed * .24f) / .75f);
            var point = radial * (radius * (1f - take));
            var along = (Perp(radial) - radial * (1.8f * take + .22f * Cos(wave))).normalized;
            var side = Perp(along) * (.015f + .015f * seed);
            var tail = along * (.10f + .13f * seed + .36f * Sin(PI * take));
            var tint = White;
            tint.a = alpha * (.57f + .37f * Sin(wave));
            var end = Pearl;
            end.a = 0f;
            Triangle(point - tail, point + side, point - side, end, tint, tint);
            Triangle(point + tail * .38f, point + side, point - side, end, tint, tint);
        }
    }

    internal void Clear() {
        DisposeMesh();
        _failed = false;
    }
}
