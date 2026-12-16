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

        internal void Draw(ComboShow show, float age, StormMotion? motion, float fold, float fade) {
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
            var remaining = show.Mask switch { 1 => _half, 2 => -_half, _ => 0f };
            if (corridor) {
                Corridor(remaining);
            } else {
                Vortex(remaining);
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

        private void Meeting(bool corridor) {
            var t = Clamp01(_age / .178f);
            var intensity = (1 - Ease((_age - .074f) / .11f)) * (1 - _fold);
            if (intensity <= .004f) return;
            var end = .52f + .48f * Flow(t);
            for (var side = -1; side <= 1; side += 2) {
                var from = Local(side * _half, 0);
                var back = Local(side * (_half + 1.65f), -side * 1.81f);
                var over = Local(side * .42f, -side * (corridor ? 2.6f : 2.1f));
                var to = Local(-side * _half, side * .27f);
                for (var i = 0; i <= Steps; i++) {
                    var u = i / (float) Steps;
                    var q = Lerp(.36f * t, end, u);
                    _path[i] = Bezier(from, back, over, to, q);
                    _weight[i] = Pow(Max(0, Sin(PI * u)), .73f);
                    _depth[i] = .81f + .19f * u;
                }
                Curve(.108f, White, intensity);
                var p = _path[Steps - 2];
                Flick(p, (p - _path[Steps - 4]).normalized, .8f, .058f, intensity);
            }
            Knot(_centre, 1 - Ease((_age - .012f) / .09f), .68f);
        }

        private void Vortex(float remaining) {
            var joining = Ease(_age / .122f);
            var fade = 1f - _fold;
            var intensity = .36f + .64f * joining;
            var r = _radius * (.72f + .28f * joining) * (1 - .87f * _fold);
            _centre += _axis * (remaining * Ease((_fold - .62f) / .38f));
            Glow(_centre, r * .94f, r * .85f, Alpha(Smoke, .16f * intensity * fade));
            Meeting(false);
            for (var strand = 0; strand < 3; strand++) {
                Orbit(strand, r, fade, intensity);
            }

            for (var i = 0; i < 2; i++) {
                var s = i == 0 ? 1f : -1f;
                var phase = _age * 9.35f + s * 2.62f;
                var reach = 1.90f + .26f * Sin(_age * 5.32f + i);
                for (var j = 0; j <= Steps; j++) {
                    var u = j / (float) Steps;
                    var a = phase + reach * (u - .5f);
                    var bend = (1 - .25f * Square(1 - u)) * (.987f - .075f * Sin(4.26f * u + _age * 2f));
                    _path[j] = Polar(a, r * bend);
                    _weight[j] = Pow(Max(0, Sin(PI * u)), .92f) * (.49f + u);
                    _depth[j] = 1f;
                }
                Curve(.255f, Ink, intensity * .87f, 0);
                for (var j = 0; j <= Steps; j++) _path[j] = Vector2.Lerp(_path[j], _centre, .018f);
                Curve(.079f, White, intensity * .95f);
            }
            if (_pulse < .18f) {
                var t = _pulse / .18f;
                for (var side = -1; side <= 1; side += 2) {
                    var a = Local(side * _half * fade, 0);
                    var end = Polar((side == 1 ? 0 : PI) + _age * 3.65f, r * .98f);
                    var tangent = Perp((end - _centre).normalized);
                    var bow = (end + _centre) * .5f + tangent * (side * .62f * r);
                    var start = Vector2.Lerp(a, end, Ease(t));
                    var bend = Vector2.Lerp(bow, end, Ease(t));
                    var w = .076f * (1 - t);
                    Lash(start, bend - tangent * .62f, bend + tangent * .32f, end, w, .92f * intensity);
                }
            }
            Dust(r, intensity * fade);
        }

        private void Corridor(float remaining) {
            var merge = Ease(_age / .138f);
            var retract = Ease(_fold);
            var width = _radius * (.43f + .57f * merge) * (1f - .78f * retract);
            var intensity = (.68f + .32f * merge) * (1 - retract * retract);
            var span = _half * (1 - retract);
            Meeting(true);
            _centre += _axis * (remaining * Ease((_fold - .56f) / .44f));
            Glow(_centre, span + width, width, Alpha(Smoke, .19f * intensity), _angle);
            var lead = Flow(_age / .156f);
            for (var s = -1; s <= 1; s += 2) {
                var speed = s == 1 ? 12.78f : 11.54f;
                var beat = _age * speed + (s == 1 ? .35f : 1.83f);
                var sweep = Repeat(beat / Tau, 1f);
                var snap = Ease((sweep - .32f) / .125f) * (1 - Ease((sweep - .48f) / .25f));
                var from = Local(-s * span, 0);
                var to = Local(s * span, 0);
                for (var i = 0; i <= Steps; i++) {
                    var u = i / (float) Steps;
                    var x = Lerp(-s * span, s * span, u * lead);
                    var taper = Max(0f, Sin(PI * u));
                    var envelope = Pow(taper, .58f);
                    var curve = Sin(PI * (u * 1.39f - .18f) + beat) * .94f +
                        .22f * Sin(PI * (u * 2.43f + .06f) - beat * .93f);
                    var y = s * curve * width * envelope * (1f - .84f * snap);
                    _path[i] = Local(x, y);
                    var head = Exp(-Square((sweep * 1.24f - .13f - u) * 6.7f));
                    _depth[i] = .52f + .48f * envelope;
                    _weight[i] = Pow(taper, .41f) * (.62f + 1.46f * head + .74f * snap);
                }
                Curve(.23f, Ink, .5f * intensity, 0f);
                Curve(.107f, White, intensity);
                var index = Clamp((int) (Steps * (sweep * 1.24f - .13f)), 3, Steps - 3);
                var direction = (_path[index + 2] - _path[index - 2]).normalized;
                Flick(_path[index], direction, 1.82f, .072f, intensity * Sin(sweep * PI));
                if (snap > .24f) Glow(_centre, span * .9f, .43f, Alpha(White, .42f * snap * intensity), _angle);
                var w = width * (.92f + .079f * Sin(beat * 1.61f));
                var twist = beat * .64f + s * .41f;
                var drift = Sin(twist) * width * .22f;
                for (var i = 0; i <= Steps; i++) {
                    var u = i / (float) Steps;
                    var edge = Sin(PI * u);
                    var x = Lerp(-span * s, span * s, u) + s * w * .29f * Sin(PI * 2f * u);
                    var y = s * w * (.23f + .70f * edge + .19f * Sin(u * PI * 2.2f + twist) * edge) + drift;
                    _path[i] = Local(x, y);
                    _depth[i] = .74f + .24f * Sin(beat * 1.24f + u * 6.28f);
                    _weight[i] = Pow(Max(0f, edge), .46f) * (.54f + .63f * edge + .61f * _extension);
                }
                Curve(.086f, Moon, intensity);
                var baseY = _normal * (s * w);
                var along = _axis * s * w;
                for (var k = 0; k < 2; k++) {
                    var sign = k == 0 ? 1f : -1f;
                    var launch = to - along * (.32f + .66f * Sin(twist));
                    var thread = Vector2.Lerp(to, from, .32f + .16f * Sin(twist * 1.2f + k));
                    var neck = to + along * (1.31f + .16f * Cos(twist + k)) + baseY * (.93f * sign);
                    var elbow = to + along * .84f - baseY * (1.56f * sign);
                    Lash(launch, neck, elbow, thread, k == 0 ? .10f : .046f, intensity * (k == 0 ? .96f : .70f));
                }
                if (_pulse < .19f) {
                    var u = Flow(_pulse / .19f);
                    var spot = Vector2.Lerp(from, to, u) + baseY * (.48f * Sin(PI * u));
                    Flick(spot, _axis * s, 1.66f, .097f, intensity * (1 - u * u));
                }
            }
            Dust(width, intensity, span);
        }

        private void Dust(float radius, float alpha, float span = 0f) {
            var count = span > 0f ? 27 : 23;
            for (var i = 0; i < count; i++) {
                var spin = i % 3 == 0 ? -1f : 1f;
                var z = Seed(i);
                var k = Repeat(_age * (1.3f + .94f * z) + i * .39f, 1);
                var bright = Sin(PI * k) * alpha;
                var edge = .69f + .36f * z + .10f * Sin(_age * 10 + i);
                Vector2 p, v;
                if (span > 0f) {
                    p = Local((2 * k - 1) * span * spin, radius * edge * Sin(i * 1.47f + _age * 6.2f));
                    v = _axis * spin;
                } else {
                    var along = i * 2.39996f + _age * (3f + 3.6f * z) * spin;
                    p = Polar(along, radius * edge);
                    v = Dir(along + PI * .50f * spin + _angle);
                }
                var w = .028f + .048f * Seed(i + 22);
                var length = (.16f + .38f * Seed(i * 7)) * (1 + .54f * _extension);
                var black = i % 4 == 0;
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
            var light = 1 - Ease((age - .021f) / .113f);
            var fade = 1 - Ease((age - .088f) / .317f);
            var flare = Flow(age / .133f);
            var wind = _axis * Max(.3f, _half * .33f);
            if (corridor) {
                CorridorCut(progress, light, fade, flare);
            } else {
                SpiralCut(progress, light, fade, flare);
            }
            var dark = 1f - Ease(age / .12f);
            var shadow = wind * (corridor ? 1.2f : .97f) + _axis * .36f;
            var height = _normal * .27f * dark;
            var shade = Alpha(Ink, .94f * dark);
            mesh.Quad(_centre - shadow, _centre + height, _centre + shadow, _centre - height, shade, shade);
            Knot(_centre, light, corridor ? 1.15f : 1.54f);
            if (dark > .01f) {
                var slash = _axis * Min(1.34f, _half * .67f) + _normal * .19f;
                var thickness = _normal * (.14f * dark);
                var lc = _centre - slash;
                var rc = _centre + slash;
                var ink = Alpha(Ink, dark);
                mesh.Quad(lc, _centre + thickness, rc, _centre - thickness, ink, ink);
                Lash(lc, _centre + thickness * 1.7f, _centre + thickness * .8f, rc, .064f, dark);
                Lash(lc, _centre - thickness * 1.44f, _centre - thickness * 1.28f, rc, .036f, dark);
            }
            Scatter(corridor, progress);
        }

        private void Orbit(int strand, float radius, float fade, float intensity) {
            var (turn, theta, tilt, scale, reach, width) = strand switch {
                0 => (1.34f + _age * 8.75f, .53f + .52f * Sin(_age * 3f), .87f, 1f, 4.78f, .128f),
                1 => (4.22f - _age * 7.71f, -.81f + .4f * Sin(_age * 3.61f), .63f, .96f, 4.21f, .094f),
                _ => (3.67f + _age * 10.12f, 1.29f - .7f * Sin(_age * 4.2f),
                    .39f + .11f * Sin(_age * 5.37f), .89f, 4.05f, .077f)
            };
            var spin = strand == 1 ? -1f : 1f;
            var x = Dir(_angle + theta);
            var y = Perp(x);
            var rad = radius * scale;
            var anchor = Local(-spin * _half * fade, .16f * Sin(_age * 7f));
            var push = Ease((_age - .011f * strand) / .111f);
            var sweep = turn - spin * reach;
            var pulsePosition = .16f + 4.95f * _pulse;
            for (var i = 0; i <= Steps; i++) {
                var u = i / (float) Steps;
                var a = sweep + spin * reach * u;
                var g = Ease(u / .37f);
                var sway = Sin(2 * a + .87f * strand + _age * 3.55f);
                var arc = _centre + rad * (x * Cos(a) + y * (tilt * Sin(a) + .064f * sway));
                var release = arc + (anchor - arc) * Square(1f - g) * .86f;
                var eye = _centre + (release - _centre) * (.95f + .04f * Cos(a * 3f + _age * 2.6f));
                _path[i] = Vector2.Lerp(anchor, eye, push);
                var front = .5f + .5f * Sin(a);
                var glint = Exp(-Square((u - .82f) * 8f));
                var pulseEdge = _pulse < .25f ? Exp(-Square((u - pulsePosition) * 7.5f)) : 0f;
                _weight[i] = Pow(Max(0, Sin(PI * u)), .54f) * (.38f + .75f * u + glint * .86f + 1.01f * pulseEdge);
                _depth[i] = (.54f + .46f * front) * (.47f + .53f * g);
            }
            if (strand == 1) {
                Curve(.209f, Ink, .49f * intensity, 0f);
            }
            Curve(width, strand == 2 ? Moon : White, intensity * (strand == 2 ? .95f : 1f), 1.08f);
            const int lead = (int) (Steps * .86f);
            var dir = (_path[lead + 1] - _path[lead - 1]).normalized;
            Glow(_path[lead], .86f, .25f, Alpha(White, .62f * intensity), Atan2(dir.y, dir.x));
            if (_pulse < .172f) {
                var index = Clamp((int) (pulsePosition * Steps), 2, Steps - 2);
                var v = (_path[index + 1] - _path[index - 1]).normalized;
                Flick(_path[index], v, 1.32f, .084f, _extension * .96f);
            }
        }

        private void CorridorCut(float progress, float light, float fade, float flare) {
            var reach = _radius + _half;
            var up = _normal * _radius;
            var left = _centre - _axis * reach;
            var end = _centre + _axis * reach;
            Glow(_centre, reach * 1.22f, .96f, Alpha(White, .76f * light), _angle);
            if (light > .001f) {
                var mid = _normal * (.25f + .13f * light);
                var flash = Alpha(White, light);
                mesh.Triangle(left, _centre + mid, _centre - mid, Alpha(Moon, 0), flash, flash);
                mesh.Triangle(end, _centre + mid, _centre - mid, Alpha(Moon, 0), flash, flash);
            }
            for (var s = -1; s <= 1; s += 2) {
                var opening = up * (s * (1.06f + .21f * flare));
                var offset = _axis * (.12f * _half * s);
                var from = Vector2.Lerp(left, end, s < 0 ? .96f : .04f);
                var to = Vector2.Lerp(end, left, s < 0 ? .96f : .04f);
                for (var i = 0; i <= Steps; i++) {
                    var u = i / (float) Steps;
                    var v = Lerp(Ease(progress) * .72f, 1f, u);
                    _path[i] = Bezier(from + opening * .16f, from + offset + opening * .42f,
                        to - offset + opening * 1.67f, to + opening * .06f, v);
                    _weight[i] = Pow(Max(0, Sin(PI * u)), .62f) * (.48f + .73f * u);
                    _depth[i] = 1;
                }
                Curve(.41f, Ink, .88f * light, 0f);
                Curve(.083f + .16f * light, White, fade);
                Lash(from, from + opening * (.20f + .85f * flare), to - opening * (.10f + .95f * flare),
                    to, .102f, fade * (1 - progress));
                Flick(s == 1 ? end : left, _axis, 1.25f, .10f, fade);
            }
        }

        private void SpiralCut(float progress, float light, float fade, float flare) {
            for (var sign = -1; sign <= 1; sign += 2) {
                var phi = _angle + (.56f + progress * 1.79f) + (sign == 1 ? 0f : PI);
                for (var i = 0; i <= Steps; i++) {
                    var u = i / (float) Steps;
                    var v = Lerp(Ease(progress) * .88f, 1f, u);
                    var a = phi + v * PI * .94f;
                    var edge = .61f + .387f * Sin(v * 2.17f) + .026f * flare - .04f * progress;
                    _path[i] = _centre + Dir(a) * _radius * edge;
                    _weight[i] = Pow(Max(0, Sin(u * PI)), .72f) * (.14f + 1.58f * u);
                    _depth[i] = 1;
                }
                Curve(.43f, Ink, .86f * light, 0f);
                Curve(.101f + .14f * light, White, fade);
                for (var i = 0; i <= Steps; i++) _path[i] = Vector2.Lerp(_path[i], _centre, .094f + .094f * flare);
                Curve(.042f, Moon, fade * .72f);
            }
            var extent = _radius * (.46f + .54f * flare);
            for (var s = -1; s <= 1; s += 2) {
                var dir = Dir(_angle + s * .51f);
                var offset = dir * extent;
                var bend = Perp(dir) * (s * extent * (1f - flare * .81f));
                Lash(_centre - offset, _centre - offset * .23f + bend, _centre + offset * .13f - bend,
                    _centre + offset, .21f * light, light);
            }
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
                var shade = i % 4 == 0 ? Ink : White;
                Drop(point, v, width, width * (1.2f + .96f * (1 - u)), shade, a);
                var tail = point - (v - e * .4f) * (.17f + .66f * seed) * (1 - u);
                Line(tail, point, 0f, width, Alpha(shade, 0), Alpha(shade, a));
            }
        }
    }
}
