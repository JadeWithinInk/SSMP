using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal sealed partial class SilkComboView {
    private sealed class TwinStormView(SilkComboView mesh) {
        private const int Steps = 96;
        private const float Tau = PI * 2f;
        private static readonly Color Moon = new(.95f, .97f, .992f);
        private static readonly Color Smoke = new(.071f, .086f, .118f);
        private static readonly Color Ink = new(.017f, .021f, .035f);
        private static readonly (float Width, float Alpha)[] SilkProfile =
            [(6.5f, 0f), (3.2f, .057f), (1.61f, .22f), (.94f, .57f), (.74f, 1f)];
        private static readonly (float Width, float Alpha)[] InkProfile = [(1.14f, 0f), (.8f, 1f)];

        private readonly Vector2[] _path = new Vector2[Steps + 1];
        private readonly float[] _depth = new float[Steps + 1];
        private readonly float[] _weight = new float[Steps + 1];
        private Vector2 _centre, _axis, _normal;
        private float _angle, _half, _radius, _age, _fold, _pulse, _extension, _opacity;

        private float _strike;
        private readonly Vector2[] _spine = new Vector2[Steps + 1];
        private readonly float[] _weights = new float[Steps + 1];
        private readonly float[] _light = new float[Steps + 1];

        internal void Draw(ComboShow show, float age, StormMotion? motion, float fold, float fade,
            float beatAge, Vector2? contact) {
            _axis = mesh._axis;
            _normal = mesh._normal;
            _half = mesh._half;
            _angle = Atan2(_axis.y, _axis.x);
            _centre = Vector2.zero;
            var corridor = show.Form == ComboForm.Corridor;
            if (show.Phase == ComboPhase.Burst) {
                _opacity = 1f;
                _radius = show.Radius;
                Release(corridor, age, age / show.Duration);
                return;
            }

            var now = Time.time;
            _age = age;
            _radius = motion?.Radius(now) ?? show.Radius;
            _fold = fold;
            _opacity = fade * (1f - fold * fold);
            _pulse = motion?.GrowthAge(now) ?? float.PositiveInfinity;
            _extension = 1f - Ease(_pulse / .18f);
            _strike = 1f - Ease(beatAge / .10f);
            var remaining = show.Mask switch { 1 => _half, 2 => -_half, _ => 0f };
            if (corridor) {
                Corridor(remaining);
            } else {
                Vortex(remaining);
            }
            if (contact is { } spot && beatAge < .10f) {
                if (corridor) {
                    var k = 1f - Ease(beatAge / .089f);
                    for (var sign = -1; sign <= 1; sign += 2) {
                        var dir = Dir(_angle + sign * .48f);
                        var v = dir * (_radius * (.52f + .34f * Flow(beatAge / .09f)));
                        var bow = Perp(dir) * .19f;
                        Lash(spot - v, spot - bow, spot + bow, spot + v, .235f * k, k * .88f, true);
                        Lash(spot - v, spot - bow, spot + bow, spot + v, .105f * k, k);
                    }
                } else {
                    var slash = 1f - Ease(beatAge / .10f);
                    for (var sign = -1; sign <= 1; sign += 2) {
                        var v = Dir(_angle + sign * .78f) * (1.4f + .82f * (1f - slash));
                        Lash(spot - v, spot - Perp(v) * .19f, spot, spot + v, .19f * slash, slash);
                    }
                }
                Contact(spot, beatAge);
            }
        }

        private static float Ease(float t) => SmoothStep(0f, 1f, t);
        private static float Flow(float t) => 1f - Pow(1f - Clamp01(t), 3f);
        private static float Seed(int i) => Repeat(Sin(i * 23.41f + 61.21f) * 157.315f, 1f);
        private static float Square(float x) => x * x;
        private static Vector2 Perp(Vector2 v) => new(-v.y, v.x);
        private static Vector2 Dir(float angle) => new(Cos(angle), Sin(angle));
        private Vector2 Local(float x, float y) => _centre + _axis * x + _normal * y;
        private Vector2 Polar(float angle, float r) => Local(Cos(angle) * r, Sin(angle) * r);

        private static Vector2 Bezier(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t) {
            var s = 1f - t;
            return (s * s * s) * a + (3 * t * s * s) * b + (3 * t * t * s) * c + (t * t * t) * d;
        }

        private Color Alpha(Color tint, float alpha) {
            tint.a *= Clamp01(alpha) * _opacity;
            return tint;
        }

        private void Glow(Vector2 p, float width, float height, Color tint, float angle = 0f) {
            var axis = Dir(angle);
            mesh.Glow(p, axis, Perp(axis), width, height, tint, tint.a);
        }

        private void Line(Vector2 a, Vector2 b, float start, float end, Color from, Color to) {
            var n = Perp((b - a).normalized) * .5f;
            mesh.Quad(a - n * start, a + n * start, b + n * end, b - n * end, from, to);
        }

        private void Curve(float width, Color tint, float strength, float softness = 1f, int steps = Steps) {
            if (strength < .004f || width < .0001f) return;
            var profile = softness > 0f ? SilkProfile : InkProfile;
            var columns = profile.Length * 2;
            for (var i = 0; i <= steps; i++) {
                var tangent = _path[Min(steps, i + 1)] - _path[Max(0, i - 1)];
                var offset = Perp(tangent.normalized) * (.5f * width * _weight[i]);
                var opacity = strength * _depth[i];
                for (var j = 0; j < columns; j++) {
                    var band = profile[Min(j, columns - 1 - j)];
                    var distance = j < profile.Length ? band.Width : -band.Width;
                    var alpha = band.Alpha == 1f ? opacity : opacity * band.Alpha * softness;
                    mesh.GridVertex(_path[i] + offset * distance, Alpha(tint, alpha), i, j, columns);
                }
            }
        }

        private void Lash(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float width, float alpha, bool dark = false) {
            if (alpha < .004f) return;
            var steps = dark ? 12 : 48;
            for (var i = 0; i <= steps; i++) {
                var u = i / (float) steps;
                _path[i] = Bezier(a, b, c, d, u);
                _weight[i] = Pow(Max(0f, Sin(PI * u)), .63f) * (.78f + .49f * u);
                _depth[i] = 1f;
            }
            Curve(width, dark ? Ink : White, alpha, dark ? 0f : 1f, steps);
        }

        private void Drop(Vector2 p, Vector2 v, float r, float length, Color c, float alpha) {
            if (r < .002f || alpha < .01f) return;
            var n = Perp(v);
            var last = p + n * r;
            var tint = Alpha(c, alpha);
            for (var i = 1; i <= 12; i++) {
                var a = Tau * i / 12;
                var s = Sin(a);
                var next = p + n * (r * Cos(a) * (1 + .34f * s)) + v * (length * s * (1 - .51f * s));
                mesh.Triangle(p, last, next, tint);
                last = next;
            }
        }

        private void Flick(Vector2 p, Vector2 v, float length, float width, float alpha) {
            if (alpha < .004f) return;
            var n = Perp(v);
            var core = Alpha(White, alpha);
            var tail = Alpha(Moon, alpha * .05f);
            mesh.Triangle(p - v * length, p + n * width, p - n * width, tail, core, core);
            mesh.Triangle(p + v * length * .68f, p + n * width, p - n * width, tail, core, core);
            Glow(p, length * .86f, width * 5f, Alpha(White, .87f * alpha), Atan2(v.y, v.x));
        }

        private void Knot(Vector2 p, float strength, float k) {
            if (strength < .02f) return;
            var v = Dir(_angle + .16f);
            Glow(p, k * 1.66f, k * 1.02f, Alpha(White, .84f * strength), _angle);
            Flick(p, v, k * 1.75f, k * .091f, strength);
            Flick(p, Dir(_angle + 1.85f), k * .75f, k * .043f, strength * .82f);
            for (var i = 0; i < 9; i++) {
                var ray = Dir(i * 2.4f + _angle);
                var end = p + ray * k * (.7f + Seed(i) * 1.23f);
                Line(p, end, .058f * k, 0, Alpha(White, .92f * strength), Alpha(White, .06f * strength));
            }
        }

        private void Contact(Vector2 where, float elapsed) {
            var flash = 1f - Ease(elapsed / .10f);
            var t = Flow(elapsed / .10f);
            var dir = Dir(_angle + .49f);
            Flick(where, dir, 1.55f * (.63f + .55f * t), .102f * flash, flash);
            Flick(where, Dir(_angle - .87f), .94f, .081f * flash, flash);
            for (var i = 0; i < 7; ++i) {
                var ray = Dir(i * 2.39f);
                var u = .3f + Seed(5 + i);
                var p = where + ray * (t * u);
                Line(p, p + ray * (.87f * u), .067f * flash, 0f, Alpha(White, flash), Alpha(Moon, 0));
            }
        }

        private void Blade(float width, float strength, float split, int threads) {
            if (strength < .012f) return;
            for (var i = 0; i <= Steps; ++i) {
                _spine[i] = _path[i];
                _weights[i] = _weight[i];
                _light[i] = _depth[i];
            }
            for (var part = 0; part < threads; ++part) {
                var side = (part == 0 ? 1f : -1f);
                for (var i = 0; i <= Steps; ++i) {
                    var u = i / (float) Steps;
                    var tangent = (_spine[Min(i + 1, Steps)] - _spine[Max(i - 1, 0)]).normalized;
                    var spread = (.07f + Square(1f - u)) * (1f - Ease((u - .81f) / .19f));
                    var lace = .76f + .52f * Sin(7.84f * u + .45f * part + 7f * _age);
                    _path[i] = _spine[i] + Perp(tangent) * (side * split * spread * lace);
                    _depth[i] = _light[i] * (.72f + .28f * u);
                    _weight[i] = Pow(Max(0, Sin(u * PI)), .56f);
                }
                Curve(part == 0 ? .053f : .032f, Moon, strength * (part == 0 ? .88f : .62f));
            }
            for (var i = 0; i <= Steps; ++i) {
                _path[i] = _spine[i];
                _weight[i] = _weights[i];
                _depth[i] = _light[i];
            }
            Curve(width * 1.29f + .021f, Ink, .77f * strength, 0f);
            Curve(width, White, strength, .56f);
            const int head = Steps - 10;
            var axis = (_path[head + 2] - _path[head - 2]).normalized;
            Flick(_path[head], axis, width * 2.54f, width * .24f, strength * .87f);
        }

        private static float Edge(float u) =>
            Pow(Max(0f, Sin(PI * u)), .64f) *
            (.13f + .59f * u + 1.78f * Exp(-Square((u - .79f) * 5.4f)));

        private void Spiral(Vector2 origin, float r, float turn, float tilt, float inclination,
            float arc, float width, float opacity, int threads, float sweep, float hook) {
            var x = Dir(_angle + inclination);
            var y = Perp(x);
            for (var i = 0; i <= Steps; ++i) {
                var u = i / (float) Steps;
                var a = turn - sweep * arc * (1f - u);
                var edge = .985f - hook * Square(1f - u) - .15f * Ease((u - .80f) / .20f);
                var flutter = .044f * Sin(3f * a + 5.5f * _age);
                var lift = tilt * Sin(a) + flutter;
                _path[i] = origin + (x * Cos(a) + y * lift) * (r * edge);
                _weight[i] = Edge(u);
                _depth[i] = (.51f + .49f * Ease(u)) * (.86f + .14f * Sin(a));
            }
            Blade(width, opacity, r * .18f, threads);
        }

        private void Meeting(float span, float r) {
            var t = Clamp01(_age / .155f);
            if (t >= 1f || _fold > 0f) return;
            var strength = 1f - Ease((t - .32f) / .68f);
            for (var i = -1; i <= 1; i += 2) {
                var a = Local(i * span, 0f);
                var b = Local(i * (span + r * .34f), -i * r * .67f);
                var c = Local(-i * .35f * span, -i * r * .29f);
                var tip = Local(-i * span * Flow(t), i * r * .14f);
                Lash(a, b, c, tip, .13f, strength);
                Lash(a, b + _normal * (.24f * i), c, tip, .043f, strength * .76f);
            }
            Knot(_centre, strength, .68f + .39f * Sin(t * PI));
        }

        private void Crescent(float angle, float radius, float arc, float width, float strength) {
            for (var i = 0; i <= Steps; i++) {
                var u = i / (float) Steps;
                var a = angle + arc * (1f - u);
                var taper = Edge(u);
                var sweep = .28f * Square(1f - u) + .14f * Ease((u - .84f) / .16f);
                _path[i] = Polar(a, radius * (1f - sweep) - width * taper * .38f);
                _weight[i] = taper;
                _depth[i] = .44f + .56f * Ease(u * 1.5f);
            }
            Curve(width, White, strength, .55f);
            for (var j = 0; j < 2; j++) {
                for (var i = 0; i <= Steps; i++) {
                    var u = i / (float) Steps;
                    var a = angle + arc * (1f - u) * (1.16f + .18f * j);
                    var hook = .14f * Ease((u - .84f) / .16f);
                    var inset = j == 0 ? .035f * (1f - u) : .44f * Square(1f - u) + .12f * Sin(PI * u);
                    _path[i] = Polar(a, radius * (1f - inset - hook));
                    _weight[i] = Sin(PI * u) * (1.2f - .45f * j);
                }
                Curve(width * .16f, Moon, strength * .9f);
            }
            var head = Polar(angle + .19f * arc, radius * .974f);
            Flick(head, Dir(_angle + angle + .19f * arc - PI * .5f), width * 2.1f, width * .18f, strength);
        }

        private void Vortex(float remaining) {
            var pull = Ease(_fold);
            _centre += _axis * (remaining * pull);
            var open = Flow((_age - .018f) / .082f);
            var r = _radius * (1f - .88f * pull);
            var reach = r * (.32f + .68f * open);
            var spin = Tau * _age;
            var beat = Repeat(_age, SilkCombo.StormInterval) / SilkCombo.StormInterval;
            var surge = Sin(Tau * beat);
            var cut = 1f + .38f * _strike + .24f * _extension;
            Meeting(_half, reach);
            for (var blade = 0; blade < 3; ++blade) {
                var offset = Tau * blade / 3f;
                var angle = offset - 1.72f * spin - .14f * surge - .72f * open;
                Crescent(angle, reach, 1.94f + .27f * _strike, reach * .069f * cut, .62f + .38f * open);
                for (var i = 0; i <= Steps; i++) {
                    var u = i / (float) Steps;
                    var a = offset + 2.26f * spin - 3.55f * (1f - u);
                    var wave = Sin(2f * a - spin * 3f);
                    var distance = .28f + .58f * u + .065f * wave + .065f * _strike;
                    _path[i] = Polar(a, reach * distance);
                    _weight[i] = Edge(u);
                    _depth[i] = .52f + .32f * u + .16f * wave;
                }
                Curve(reach * .028f * cut, Moon, .91f);
                if (_extension > 0f || open < 1f) {
                    var trail = open < 1f ? 1f - open : _extension;
                    var edge = open < 1f ? r : r * (1f + .13f * (1f - trail));
                    for (var i = 0; i <= Steps; i++) {
                        var u = i / (float) Steps;
                        _path[i] = Polar(angle + 2.09f * u, edge * (1f - .05f * u));
                        _weight[i] = Sin(PI * u);
                        _depth[i] = 1f;
                    }
                    Curve(.105f, White, trail);
                }
            }
            for (var sign = -1; sign <= 1; sign += 2) {
                var hand = Local(_half * sign * (1f - pull), 0f);
                var theta = spin * 2.26f + (sign == 1 ? 0f : PI);
                var turn = Polar(theta - 1.92f, reach * .5f);
                var bend = Polar(theta - .94f, reach * .96f);
                var tip = Polar(theta, reach * .80f);
                Lash(hand, turn, bend, tip, .094f * cut, .9f);
                Lash(hand, turn, Vector2.Lerp(_centre, bend, .78f), tip, .045f, .75f);
            }
            Dust(reach, open * (1f - pull));
        }

        private void Corridor(float remaining) {
            var shrink = Ease(_fold);
            _centre += _axis * (remaining * shrink);
            var span = _half * (1f - shrink);
            var rise = Flow(_age / .097f);
            var scale = (.66f + .34f * rise) * (1f - .82f * shrink);
            var strength = (.72f + .28f * rise) * (1f - .55f * shrink);
            var beat = Repeat(_age, .28f);
            var spin = _age * Tau;
            var height = Lerp(2.8f, 4f, InverseLerp(1.65f, 2.7f, _radius)) * scale;
            var snap = _strike * _strike;
            var recoil = Exp(-Square((beat - .090f) / .045f));
            var outer = height * (1f - .38f * snap + .07f * recoil);
            var core = height * (.78f - .62f * snap + .11f * recoil);
            var phase = Tau * (_age * 2.31f + .051f * Sin(Tau * beat / .28f));
            Meeting(span, height * .77f);
            Glow(_centre, span, outer * .84f, Alpha(Smoke, .105f * strength), _angle);
            for (var sign = -1; sign <= 1; sign += 2) {
                var anchor = Local(-sign * span, 0f);
                var angle = spin * 3.91f * sign + .84f * sign;
                var size = 1.40f * Min(2.62f, _radius * scale * (.95f + .089f * Sin(spin * 4.52f) + .12f * _strike));
                Spiral(anchor, size, angle, .88f, .38f * sign, 3.66f, .221f * strength,
                    strength, 1, sign, .48f);
                Spiral(anchor, size * 1.14f, angle + PI, .60f, -.77f * sign, 3.14f, .139f * strength,
                    strength * .84f, 1, sign, .63f);

                for (var i = 0; i <= Steps; ++i) {
                    var u = i / (float) Steps;
                    var envelope = Max(0f, Sin(PI * u));
                    var wave = Sin(Tau * u - phase + .57f * sign);
                    var front = Exp(-Square((u - Repeat(_age * 3.57f + (sign > 0 ? 0f : .33f), 1f)) * 5f));
                    var x = span * (2f * u - 1f) + .22f * size * Sin(Tau * u);
                    var y = outer * (.18f + .79f * Pow(envelope, .65f)) * (.96f + .09f * wave);
                    _path[i] = Local(sign * x, sign * y);
                    _depth[i] = (.72f + .22f * wave) * strength;
                    _weight[i] = Pow(envelope, .46f) * (.56f + .86f * front + .41f * _extension);
                }
                Curve(.195f, Ink, .71f, 0f);
                Curve(.110f, Moon, .99f, .89f);
                for (var i = 0; i <= Steps; ++i) {
                    var u = i / (float) Steps;
                    _path[i] += _normal * (sign * outer * (.065f * Sin(u * 8.4f - phase) - .046f));
                }
                Curve(.038f, White, .73f, .63f);

                for (var i = 0; i <= Steps; ++i) {
                    var u = i / (float) Steps;
                    var theta = Tau * (1.05f * u - .02f) - phase;
                    var depth = Cos(theta) * sign;
                    var x = span * (2f * u - 1f);
                    var envelope = Max(0f, Sin(PI * u));
                    var y = core * (.69f + .31f * envelope) * Sin(theta);
                    _path[i] = Local(x, sign * y);
                    _depth[i] = strength * (.68f + .31f * depth);
                    _weight[i] = Pow(envelope, .42f) * (.95f + .46f * depth);
                }
                Curve(.182f, Ink, .70f, 0f);
                Curve(.098f, White, .93f, .75f);
                for (var k = 0; k < 2; ++k) {
                    var cycle = Repeat(beat + k * .14f + .058f - (sign > 0 ? 0f : .009f), .28f);
                    var tip = cycle / .108f;
                    var tail = Max(0f, tip - .78f);
                    if (tail >= 1f) continue;
                    var end = Min(1f, tip);
                    var fade = Ease((end - tail) / .19f);
                    for (var i = 0; i <= Steps; ++i) {
                        var u = i / (float) Steps;
                        var x = Lerp(tail, end, u);
                        var envelope = .64f + .36f * Sin(PI * x);
                        var curve = Sin(Tau * (x - .016f) + .21f * sign + .25f * Sin(phase));
                        var y = core * (k == 0 ? 1f : -1f) * envelope *
                            (1.08f * curve + .074f * Sin(u * 4.2f + .42f * sign));
                        _path[i] = Local(sign * span * (2 * x - 1f), y);
                        _depth[i] = .68f + .32f * u;
                        _weight[i] = Edge(u);
                    }
                    Blade((.296f + .101f * _strike) * fade, strength * fade, core * .39f, 2);
                }
                var cross = Ease((beat - .061f) / .049f) * (1f - Ease((beat - .156f) / .091f));
                if (cross > .01f) {
                    var left = Local(-span * .87f, -outer * .61f * sign);
                    var right = Local(span * .87f, outer * .61f * sign);
                    var bend = _normal * outer * (.71f + .22f * Sin(beat * 34f)) * sign;
                    Lash(left, left - bend, right + bend, right, .246f, .70f * cross, true);
                    Lash(left, left - bend, right + bend, right, .117f, .94f * cross);
                }
                if (_strike > 0f) {
                    var z = sign * height * (.11f + .64f * (1f - _strike));
                    var a = Local(-sign * (span + .33f * size), z);
                    var d = Local(sign * (span + .33f * size), -z);
                    Lash(a, Local(-sign * span * .35f, .12f * z), Local(sign * span * .35f, -.12f * z), d,
                        .184f * _strike, _strike);
                }
            }
            if (_strike > 0f) Flick(_centre, _axis, span * .93f, _radius * .092f, _strike);
            Dust(outer * .95f, strength, span);
        }

        private void Shear(float age, float fade) {
            var close = Ease(age / .088f);
            var burst = Flow((age - .054f) / .076f);
            var retract = Ease((age - .115f) / .24f);
            var pulse = Exp(-Square((age - .077f) / .047f));
            var height = 4.15f * (1f - close);
            var span = _half + _radius * (.51f + .37f * burst);
            for (var s = -1; s <= 1; s += 2) {
                var bend = height - .67f * burst;
                for (var i = 0; i <= Steps; i++) {
                    var u = i / (float) Steps;
                    var v = Lerp(-1f + 1.87f * retract, 1f, u);
                    var envelope = Max(0f, 1f - v * v);
                    var y = bend * Pow(envelope, .73f) + v * (.45f + .50f * retract);
                    _path[i] = Local(s * span * v, s * y);
                    _weight[i] = Pow(Max(0f, Sin(PI * u)), .56f) * (.58f + .94f * u);
                    _depth[i] = 1f;
                }
                Blade(.31f + .145f * pulse, fade, .96f * (1f - .76f * close), 2);
                var tip = Local(s * span, 0f);
                var foot = Local(s * span * retract, 0f);
                Line(foot, tip, .12f + .72f * pulse, 0, Alpha(Ink, .91f * fade), Alpha(Ink, fade));
                Line(foot, tip, .06f + .39f * pulse, 0, Alpha(White, fade), Alpha(White, fade));
                Flick(foot, _axis, 1.35f * (1f - retract), .126f, fade);
                var width = _normal * s * (height * 1.13f + .88f * burst);
                Lash(foot, foot + width, tip + width * .76f, tip, .091f, fade);
            }
            if (pulse > .01f) Flick(_centre, _axis, span, .26f, pulse);
        }

        private void Dust(float radius, float alpha, float span = 0f) {
            var count = span > 0f ? 32 : 35;
            for (var i = 0; i < count; i++) {
                var spin = i % 3 == 0 ? -1f : 1f;
                var z = Seed(i);
                var k = Repeat(_age * (3.8f + 2.42f * z) + i * .39f, 1);
                var bright = Sin(PI * k) * alpha;
                var edge = .69f + .36f * z + .10f * Sin(_age * 10 + i);
                Vector2 p, v;
                if (span > 0f) {
                    p = Local((2 * k - 1) * span * spin, radius * edge * Sin(i * 1.47f + _age * 6.2f));
                    v = _axis * spin;
                } else {
                    var along = i * 2.39996f + _age * (9f + 8.2f * z) * spin;
                    p = Polar(along, radius * edge);
                    v = Dir(along + PI * .50f * spin + _angle);
                }
                var w = .028f + .048f * Seed(i + 22);
                var length = (.26f + .63f * Seed(i * 7)) * (1 + .54f * _extension);
                var black = span > 0f && i % 4 == 0;
                var tint = black ? Ink : White;
                Drop(p, v, w, w * 1.42f, tint, bright);
                if (black) {
                    var q = p - v * length;
                    Lash(q, v * .18f + q, p + Perp(v) * .16f, p, .067f, bright, true);
                } else {
                    Line(p - v * length, p, 0, w * 1.18f, Alpha(tint, 0), Alpha(tint, bright));
                    if (i % 5 == 0) Glow(p, .38f, .27f, Alpha(tint, .56f * bright));
                }
            }
        }

        private void Release(bool corridor, float age, float progress) {
            _age = age;
            var open = Flow((age - .043f) / .095f);
            var cut = 1f - Ease((age - .030f) / .104f);
            var fade = 1f - Ease((age - .088f) / .293f);
            if (corridor) {
                Shear(age, fade);
            } else {
                var r = _radius * (.78f - .49f * Ease(age / .043f) + .71f * open);
                for (var j = 0; j < 3; ++j) {
                    var start = 1.09f + j * Tau / 3f - open * 1.65f - 4.23f * progress;
                    Crescent(start, r, 2.48f - .82f * progress, r * (.035f + .079f * fade), fade);
                }
                for (var s = -1; s <= 1; s += 2) {
                    var a = Polar(.29f + s * .92f, r);
                    var z = Perp(a) * (.83f * (1f - open) + .10f);
                    Lash(-a, -z, z, a, .32f * cut, cut);
                }
            }
            Knot(_centre, cut, corridor ? 1.02f : 1.54f);
            Scatter(corridor, progress);
        }

        private void Scatter(bool corridor, float progress) {
            for (var i = 0; i < 35; i++) {
                var seed = Seed(i + 19);
                var v = Dir(i * 2.39996f + _angle);
                var u = Clamp01(progress * (1f + .32f * Seed(i + 3)));
                var distance = (.48f + .55f * Flow(u)) * (.58f + .46f * seed) * _radius;
                var point = _centre + v * distance - Vector2.up * (.69f * u * u);
                if (corridor) point += _axis * (_half * (Seed(i + 5) * 2f - 1f));
                var a = 1 - Ease((u - .21f) / .775f);
                if (a <= .001f) continue;
                var e = Perp(v);
                var width = (.035f + .063f * seed) * a;
                var shade = corridor && i % 4 == 0 ? Ink : White;
                Drop(point, v, width, width * (1.2f + .96f * (1 - u)), shade, a);
                var tail = point - (v - e * .4f) * (.17f + .66f * seed) * (1 - u);
                Line(tail, point, 0f, width, Alpha(shade, 0), Alpha(shade, a));
            }
        }
    }
}
