using System.Collections.Generic;
using HutongGames.PlayMaker.Actions;
using SSMP.Util;
using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal readonly record struct RuneLight(Vector2 Point, float At, float Socket);

internal readonly record struct RunePose(Vector2 Centre, Vector2 Hand, float Frame, float Age, float Radius,
    float Angle, bool WindActive, IReadOnlyList<RuneLight> Points, IReadOnlyList<RuneLight> Runes);

internal sealed partial class SilkComboView {
    private RuneSurgeView? _rune;

    internal void DrawRuneSurge(GameObject caster, RunePose pose) {
        if (_failed) return;
        try {
            _rune ??= new RuneSurgeView(this);
            if (pose.Frame < 0f || pose.Age >= RuneSurge.Duration * 60f ||
                !Begin((Vector3) pose.Centre + Vector3.back * .55f)) {
                _rune.Visibility.Clear();
                Hide();
                return;
            }
            _rune.Draw(pose);
            Finish();
            _rune.Visibility.ApplyRuneSurge(caster, pose);
            if (_sounded != true && pose.Age >= RuneSurge.Vent) {
                _sounded = true;
                if (pose.Age - RuneSurge.Vent < 8f) PlayRuneWave(pose.Centre);
            }
        } catch (System.Exception error) {
            Fail(error);
        }
    }

    private static void PlayRuneWave(Vector2 centre) {
        try {
            var hero = HeroController.SilentInstance;
            if (hero == null || hero.silkSpecialFSM == null ||
                hero.silkSpecialFSM.GetStateOrNull("Initial Silk Cost") is not { } state) return;
            foreach (var action in state.Actions) {
                if (action is not PlayAudioEvent sound || sound.audioClip.Value is not AudioClip clip || clip == null)
                    continue;
                new AudioEvent { Clip = clip, PitchMin = 1.18f, PitchMax = 1.18f, Volume = .35f }
                    .SpawnAndPlayOneShot(centre);
                return;
            }
        } catch (System.Exception error) {
            SSMP.Logging.Logger.Warn($"Rune wave sound unavailable: {error.Message}");
        }
    }

    private sealed class RuneSurgeView(SilkComboView mesh) {
        internal readonly StormVisibility Visibility = new();
        private static readonly Color Silk = new(1f, .995f, .964f);
        private static readonly Color Mist = new(.70f, .80f, .94f);
        private static readonly Color Rim = new(.177f, .215f, .28f);
        private static readonly Color Pearl = new(.91f, .948f, .996f);
        private static readonly float[] Bands = [-4.3f, -1.39f, -.68f, -.33f, .34f, .68f, 1.39f, 4.3f];
        private static readonly float[] Lights = [0f, .095f, .32f, 1f, 1f, .32f, .095f, 0f];
        private static readonly float[] Edge = [-.72f, -.43f, .43f, .72f];
        private readonly Vector2[] _path = new Vector2[65];
        private readonly Color32[] _tints = new Color32[Bands.Length];
        private float _windEnded = -1f;

        internal void Draw(in RunePose pose) {
            if (!pose.WindActive && pose.Age < RuneSurge.Pull) Eye(pose);
            if (pose.Frame is >= 56f and < 96f) {
                var t = Clamp01((pose.Frame - 56f) / 39f);
                Thread(pose.Hand - pose.Centre, Vector2.zero, Out(t * 1.72f), Taper(t) * .88f, 0);
            }
            var age = pose.Age;
            if (age < 0f) {
                for (var i = 0; i < pose.Points.Count; i++) {
                    var mark = pose.Points[i];
                    var point = mark.Point - pose.Centre;
                    var t = pose.Frame - mark.At;
                    var visible = Ease((t - 4f) / 9f);
                    Seal(point, .14f * Sin(i + t * .11f), .64f, visible * .88f, i);
                    if (t >= 7f) Thread(Vector2.zero, point, Out((t - 7f) / 15f), visible * .40f, i + 1);
                }
                return;
            }
            var spinAge = age - RuneSurge.Pull;
            if (spinAge < 0f) {
                for (var i = 0; i < pose.Runes.Count; i++) {
                    var rune = pose.Runes[i];
                    Recall(rune.Point - pose.Centre, rune.Socket, i, age);
                }
                if (spinAge >= -6f) {
                    for (var i = 0; i < 3; i++) {
                        Curl(i * 2.094f - .91f, 2.64f, pose.Radius, .16f, .064f, Ease((spinAge + 6f) / 6f), i);
                    }
                }
                return;
            }
            if (age >= RuneSurge.Vent) {
                Wave(age - RuneSurge.Vent, pose.Radius);
                return;
            }
            var turn = Clamp01(spinAge / RuneSurge.Spin);
            var squeeze = Clamp01((spinAge - RuneSurge.Spin) / RuneSurge.Collapse);
            var held = Clamp01((spinAge - RuneSurge.Spin - RuneSurge.Collapse) / RuneSurge.Pause);
            if (squeeze < 1f) Wheel(spinAge, pose.Angle, pose.Radius, turn, squeeze, pose.Runes);
            Knot(spinAge, squeeze, held);
        }

        private void Eye(in RunePose pose) {
            if (_windEnded < 0f) _windEnded = pose.Frame;
            var elapsed = pose.Frame - _windEnded;
            var fade = Ease(elapsed / 30f);
            var handoff = Ease((pose.Age - RuneSurge.Pull + 6f) / 6f);
            var light = (.63f - .31f * fade) * (1f - handoff);
            for (var i = 0; i < 3; i++) {
                var start = i * 2.094f - .91f + elapsed * .041f;
                Curl(start, 2.64f, RuneSurge.Rim * (.84f - .13f * fade), .16f, .069f, light, i);
            }
        }

        private static Vector2 Direction(float angle) => new(Cos(angle), Sin(angle));
        private static Vector2 Socket(float angle, float radius) => Direction(angle) * radius;
        private static float Bell(float a) => Exp(-a * a);
        private static float Taper(float a) => Pow(Max(0, Sin(PI * Clamp01(a))), .68f);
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
            for (var j = 0; j < bands.Length; j++) {
                _tints[j] = rim ? Tint(Rim, j is 0 or 3 ? 0f : alpha) : Tint(Silk, alpha * Lights[j]);
            }
            for (var i = 0; i < count; i++) {
                var tangent = _path[Min(i + 1, count - 1)] - _path[Max(i - 1, 0)];
                var u = i / (float) (count - 1);
                var edge = Pow(Max(0f, Sin(u * PI)), .62f);
                var weight = width * edge * (.6f + .29f * u + .92f * Bell((u - peak) * 7f));
                var normal = Turn(tangent.normalized) * weight;
                for (var j = 0; j < bands.Length; j++) {
                    mesh.GridVertex(_path[i] + normal * bands[j], _tints[j], i, j, bands.Length);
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
            Color32 fill = tint;
            for (var i = 1; i < 40; i++) {
                var u = i / 40f;
                var shift = Sin(u * PI);
                var w = radius * Pow(Max(0, shift), .76f) * (.7f + .40f * Bell((u - swell) * 5.5f));
                var p = Vector2.Lerp(a, b, u) + cross * (curvature * shift);
                var left = p + cross * w;
                var right = p - cross * w;
                if (i == 1) mesh.Triangle(a, right, left, tint);
                mesh.GridVertex(left, fill, i - 1, 0, 2);
                mesh.GridVertex(right, fill, i - 1, 1, 2);
                if (i == 39) mesh.Triangle(left, right, b, tint);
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

        private void Seal(Vector2 p, float tilt, float size, float alpha, int i) {
            if (alpha < .008f || size < .03f) return;
            var y = Direction(PI * .5f + tilt);
            var x = new Vector2(y.y, -y.x);
            var u = x * size;
            var v = y * size;
            Glow(p, x, 1.48f * size, 1.38f * size, .41f * alpha);
            var cap = p + v * .53f;
            var foot = p - v * .80f;
            Blade(p - v * .91f, p + v * .78f, .058f * size, Pearl, alpha, .58f);
            for (var s = -1; s <= 1; s += 2) {
                var a = u * s;
                var left = p + a * .40f - v * .025f;
                Arc(foot, p - v * .38f + a * .05f, left - v * .015f, left, .077f * size, alpha, true);
                Arc(left, left + v * .29f, p + a * .12f + v * .48f, cap, .066f * size, alpha, true);
                var horn = cap + a * (i % 2 == 0 ? .55f : .36f) + v * (i % 2 == 0 ? .23f : .38f);
                Arc(left - v * .32f, p + a * .76f + v * .04f, horn - v * .06f, horn, .047f * size, alpha * .93f);
                Blade(left - v * .12f, left + v * .15f, .065f * size, Silk, alpha, .65f);
                for (var j = 0; j <= 24; j++) {
                    var t = j / 24f;
                    var theta = (t * .77f - .43f) * PI;
                    _path[j] = p + (.72f + .047f * Sin(t * PI)) * (a * Cos(theta) + v * Sin(theta));
                }
                Stroke(25, .048f * size, alpha * .88f, false, s == 1 ? .69f : .31f);
            }
            Blade(p - u * .24f, p + u * .24f, .044f * size, Silk, alpha, .5f);
            Blade(p - v * .23f, p + v * .23f, .096f * size, Silk, alpha, .5f);
            Glow(p, x, .52f * size, .61f * size, alpha * .61f);
        }

        private void Curl(float start, float sweep, float r, float pulse, float width, float alpha, int k,
            bool rim = false) {
            if (alpha < .008f || width < .003f) return;
            for (var i = 0; i <= 64; i++) {
                var t = i / 64f;
                var a = start + sweep * t;
                var d = r + pulse * (.48f * Sin(a * 3.07f + k * 1.47f) + .52f * Cos(a * 2.17f + k * 3.13f));
                _path[i] = Socket(a, d);
            }
            if (rim) Stroke(65, width * 1.87f, alpha * .53f, true, .54f);
            Stroke(65, width, alpha, false, .55f);
        }

        private void Thread(Vector2 a, Vector2 b, float u, float alpha, int i) {
            if (alpha < .005f) return;
            var axis = (b - a).normalized;
            var curl = Turn(axis);
            var reach = Min(4.24f, (b - a).magnitude * .45f);
            var first = Vector2.Lerp(a, b, .29f) + curl * reach;
            var last = Vector2.Lerp(a, b, .74f) - curl * reach * .36f;
            for (var j = 0; j <= 48; j++) _path[j] = Cubic(a, first, last, b, u * j / 48f);
            Stroke(49, .116f, alpha * .48f, true, .60f);
            Stroke(49, .065f, alpha, false, .60f);
            var glow = .86f * Taper(u) * alpha;
            Flare(_path[48], axis, .72f, glow);
            if (i % 2 == 0) Arc(a, first - curl * .44f, last + curl * .32f, b, .038f, alpha * .59f);
        }

        private void Recall(Vector2 a, float phi, int i, float age) {
            var b = Socket(phi, RuneSurge.Rim);
            var u = Clamp01((age - .95f * i) / (RuneSurge.Pull - 5f));
            var v = Ease(u);
            var lift = 1 - Ease((u - .45f) / .55f);
            var normal = Turn((b - a).normalized);
            var reach = Min(4.17f, (b - a).magnitude * .53f + .23f);
            var first = Vector2.Lerp(a, b, .38f) + normal * reach * .94f + Vector2.up * .42f;
            var last = b - Turn(Direction(phi)) * reach * .84f;
            var p = Cubic(a, first, last, b, v);
            var end = Max(0f, u - .38f);
            var glow = Taper(u);
            if (u < .95f) {
                Thread(Vector2.zero, a, Out(age / 9f), lift * .74f, i);
                Glow(a, Vector2.up, .93f, .63f, lift * .4f);
            }
            for (var n = 0; glow > 0f && n < 2; n++) {
                for (var j = 0; j <= 42; j++) {
                    var t = j / 42f;
                    var w = Ease(Lerp(end, u, t));
                    _path[j] = Cubic(a, first, last, b, w) + normal * n * Sin(PI * t) * (.21f + .19f * Sin(12f * w));
                }
                Stroke(43, n == 0 ? .097f : .034f, (n == 0 ? .87f : .6f) * glow, false, .70f);
            }
            Seal(p, .62f * Sin(phi + PI * u) * glow, .62f + .12f * v + .22f * glow, .97f, i);
            Glow(p, Vector2.right, .89f, .64f, glow * .64f);
        }

        private void Wheel(float age, float angle, float r, float spin, float squeeze, IReadOnlyList<RuneLight> runes) {
            var enter = Ease((age + 6) / 10f);
            var arcLight = enter * (.58f + .24f * squeeze);
            var rotation = angle - .31f;
            for (var i = 0; i < 3; i++) {
                var a = rotation + 2.0944f * i;
                var q = Sin(a + age * .19f);
                Curl(a - .78f, 2.86f, r * (.96f + .038f * q), .25f * (1 - squeeze), .127f, arcLight * .91f, i, true);
                Curl(a - .82f, 2.23f, r * (1.09f + .065f * q), .16f, .048f, arcLight * .61f, i + 4);
                Curl(a + .07f, 1.96f, r * (.83f + .057f * q), .36f * (1 - squeeze), .071f, arcLight * .72f, i + 7);
            }
            var extent = .74f * (1 - Ease((squeeze - .23f) / .77f));
            var light = 1f - Ease((squeeze - .58f) / .42f);
            var reach = (.63f + .99f * squeeze) * enter;
            for (var i = 0; i < runes.Count; i++) {
                var phase = runes[i].Socket + angle;
                var v = Direction(phase);
                var p = v * r;
                for (var k = 0; k < 2; k++) {
                    for (var j = 0; j <= 32; j++) {
                        var f = j / 32f;
                        var a = phase - reach * (1 - f);
                        var radius = r + (.31f + k * .36f + 2.18f * squeeze) * (1 - f) * (1 - f);
                        _path[j] = Socket(a, radius);
                    }
                    Stroke(33, k == 0 ? .134f : .055f, enter * (k == 0 ? .57f : .42f) * light, false, .78f);
                }
                var tilt = Sin(phase) * .22f * enter + .14f * Sin(age * .18f + i);
                Seal(p, tilt, extent * (1 + .12f * enter + .16f * Sin(phase * 2f + .35f)), light, i);
                var glint = Bell((Repeat(spin * 2f + i * .177f, 1) - .45f) * 7f);
                Flare(p, Turn(v), .77f, light * glint * .81f);
            }
            for (var i = 0; i < 19; i++) {
                var a = rotation * (1f + Seed(i) * .36f) + Seed(i + 8) * 2 * PI;
                var at = Socket(a, r * (.65f + .63f * Seed(i + 30)));
                var v = Turn(Direction(a));
                var glint = arcLight * (.4f + .47f * Sin(i + age * .35f));
                Blade(at - v * .48f, at + v * .10f, .038f, Pearl, glint, .73f, .09f);
            }
        }

        private void Knot(float t, float squeeze, float held) {
            var u = Ease(squeeze);
            var charge = Ease((squeeze - .08f) / .64f);
            var tiny = Ease(held);
            var spin = t * .32f;
            var core = (1.04f - .40f * tiny) * charge;
            if (charge < .01f) return;
            for (var i = 0; i < 6; i++) {
                var a = spin + i * PI / 3f;
                var extent = (1f - u) * 4.53f + .63f;
                for (var j = 0; j <= 44; j++) {
                    var w = j / 44f;
                    _path[j] = Socket(a - 3.45f * w, (.12f + extent * w) * (.91f + .1f * Sin(i + w * 5)));
                }
                Stroke(45, .089f, charge * (1f - tiny) * .97f, false, .36f);
            }
            for (var i = 0; i < 3; i++) {
                Curl(spin * 1.37f + 2.094f * i, 3.97f, core * (.85f + .19f * i), .126f, .094f, charge, i);
            }
            Glow(Vector2.zero, Vector2.right, 2.74f, 2.74f, charge * .9f);
            Glow(Vector2.zero, Vector2.right, 1.37f, 1.37f, charge);
            Blade(-Vector2.up * core, Vector2.up * core, .64f * core, Silk, charge, .5f);
            Flare(Vector2.zero, Vector2.right, .91f + tiny * 1.84f, charge * (.57f + .43f * tiny));
            for (var i = 0; i < 14; i++) {
                var a = Seed(i) * PI * 2 + spin * .09f;
                var d = Direction(a);
                var p = d * (.41f + 4f * Pow(1f - Repeat(t * .048f + Seed(i + 3), 1f), 3));
                Blade(p, p + d * (.37f + Seed(i + 4) * .81f), .035f, Silk, charge * (1 - tiny), .26f);
            }
        }

        private void Wave(float t, float distance) {
            const float max = RuneSurge.Range;
            var flash = 1 - Ease((t - .32f) / 4.81f);
            var rim = 1 - Ease((t - 10f) / 8.3f);
            var wave = 1 - Ease((t - 6f) / 12.3f);
            var fan = 1 - Ease((t - 3f) / 15f);
            var launch = Out(t / 11f);
            var close = Ease((t - 5f) / 14f);
            Glow(Vector2.zero, Vector2.right, 11.1f, 5.28f, .64f * flash);
            Glow(Vector2.zero, Vector2.up, 4.2f, 1.61f, .93f * flash);
            Flare(Vector2.zero, Vector2.right, 3.62f, flash);
            if (rim > .002f) {
                for (var i = 0; i < 6; i++) {
                    var a = i * PI / 3 + .31f;
                    Curl(a - .86f, 1.65f, distance, .09f, .23f, rim * .95f, i, true);
                    Curl(a - .83f, 1.44f, distance * (.88f + .026f * Sin(i)), .29f, .073f, wave * .88f, i + 7);
                    Curl(a - .24f, 1.13f, distance * .76f, .26f, .048f, wave * .63f, i + 3);
                }
            }
            for (var i = 0; fan > 0f && i < 12; i++) {
                var a = i * PI / 6 + .10f + .08f * Sin(i * 2.73f);
                var d = Direction(a);
                var perp = Turn(d);
                var size = Seed(i + 4);
                var reach = (i % 2 == 0 ? .97f : .71f) * (.84f + .12f * size);
                var r = Min(max, distance + .47f + 1.2f * flash) * reach;
                var tip = d * r;
                var foot = d * r * (.038f + close * .88f);
                var side = perp * (.58f + size * .67f) * (1f - close);
                var k = i % 2 == 0 ? 1f : .60f;
                var m = Vector2.Lerp(foot, tip, .58f);
                var alpha = fan * k;
                Blade(foot, tip, .105f * k, Silk, alpha, .42f, (.94f - .55f * launch) * (1f - close));
                Arc(foot, foot + side * 1.72f + d * .7f, m + side, tip, .112f * k, alpha * .93f);
                Arc(foot, m - side * .78f, tip - side * .98f - d * .52f, tip, .048f * k, alpha * .83f);
                if (i % 2 == 0) {
                    var front = Socket(a + .06f, Min(max, distance * .96f));
                    Flare(front, d, .72f + .57f * size, wave * .83f * Taper(t / 15f));
                }
            }
            if (t > 4f && t < 38f) {
                for (var i = 0; i < 6; i++) {
                    var a = i * PI / 3 + .14f;
                    var u = Ease((t - 3f) / 33f);
                    var dir = Direction(a);
                    var start = dir * (.54f + u * 4.88f);
                    var tip = Socket(a + .42f, 6.51f + 2.34f * u);
                    var mid = Socket(a + .71f, 3.8f + u * 2.14f);
                    Arc(start, mid, tip - Turn(dir) * (2.94f + u * 2.8f), tip, .074f, Taper(u) * .86f);
                }
            }
            for (var i = 0; i < 68; i++) {
                var q = Clamp01((t - .7f - Seed(i + 3) * 6f) / (26f + Seed(i + 21) * 29f));
                if (q <= 0 || q >= 1) continue;
                var a = Seed(i + 59) * 2 * PI + .22f * Sin(q * 3 + i);
                var d = Direction(a);
                var r = Out(q) * (.18f + .76f * Seed(i + 2)) * max;
                var p = d * r - Vector2.up * (1.34f * q * q);
                var drift = Turn(d) * Sin(7f * q + i) * .45f;
                var v = (d * (1f - q) - Vector2.up * .21f + drift).normalized;
                var length = .14f + (.21f + Seed(i + 82) * .58f) * (1 - q);
                var glow = Taper(q);
                if (i % 6 == 0) {
                    Arc(p - v * length * 1.48f, p + Turn(v) * .48f, p - Turn(v) * .29f, p, .052f, .87f * glow);
                } else {
                    Blade(p - v * length, p + v * .12f, .027f + Seed(i) * .047f, i % 3 == 0 ? Mist : Silk,
                        glow, .64f, .112f * Sin(i * .6f + q * 7f));
                }
            }
        }
    }
}
