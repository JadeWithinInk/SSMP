using System.Collections.Generic;
using GlobalEnums;
using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal sealed partial class SilkComboView {
    private SpiralLanceView? _lance;

    internal static void PlayLanceBreak(Vector2 contact) {
        try {
            var sound = GlobalSettings.Effects.NailClashParrySound;
            if (sound.Clip == null) return;
            sound.PitchMin = sound.PitchMax = .92f;
            sound.Volume *= .46f;
            sound.SpawnAndPlayOneShot(contact);
        } catch (System.Exception error) {
            SSMP.Logging.Logger.Warn($"Lance breakthrough sound unavailable: {error.Message}");
        }
    }

    internal void LanceHit(Vector2 point, float elapsed) {
        if (_failed || elapsed >= SpiralLanceView.HitLife) return;
        _lance ??= new SpiralLanceView(this);
        _lance.Hit(point, Time.time - Max(0f, elapsed));
    }

    internal void DrawLance(GameObject spear, GameObject caster, LancePose pose) {
        if (_failed) return;
        try {
            _lance ??= new SpiralLanceView(this);
            if (pose.Age < 0f || !Begin((Vector3) pose.Origin + Vector3.back * .55f)) {
                _lance.Visibility.Clear();
                Hide();
                return;
            }
            _lance.Draw(pose);
            Finish();
            _lance.Visibility.ApplyLance(spear, caster, pose.Age, pose.Pause);
        } catch (System.Exception error) {
            Fail(error);
        }
    }

    private sealed class SpiralLanceView(SilkComboView mesh) {
        internal const float HitLife = .225f;
        internal readonly StormVisibility Visibility = new();
        private static readonly Color Silk = new(1f, .995f, .964f);
        private static readonly Color Frost = new(.84f, .907f, .98f);
        private static readonly Color Rim = new(.46f, .54f, .62f);
        private static readonly Color Ink = new(.017f, .021f, .035f);
        private static readonly Color Pearl = new(.91f, .948f, .996f);
        private static readonly float[] Bands = [-4.3f, -1.39f, -.68f, -.33f, .34f, .68f, 1.39f, 4.3f];
        private static readonly float[] Lights = [0f, .095f, .32f, 1f, 1f, .32f, .095f, 0f];
        private static readonly float[] Edge = [-.72f, -.43f, .43f, .72f];
        private readonly (Vector2 Point, float At)[] _hits = new (Vector2, float)[4];
        private readonly Vector2[] _path = new Vector2[121];
        private readonly float[] _depth = new float[121];
        private readonly List<RaycastHit2D> _ground = new(4);
        private int _next, _count;
        private Vector2 _origin, _eye, _axis, _normal, _tip, _tail;
        private float _age, _drive, _head, _back, _length, _hold, _fade, _build, _phase, _press, _taut;
        private float _shedFrom = float.NaN;
        private float _floorReach = -1f;

        internal void Hit(Vector2 point, float at) {
            _hits[_next] = (point, at);
            _next = (_next + 1) % _hits.Length;
            _count = Min(_count + 1, _hits.Length);
        }

        internal void Draw(LancePose pose) {
            _origin = pose.Origin;
            _eye = pose.Eye - _origin;
            _axis = pose.Axis;
            _normal = Turn(_axis) * Sign(_axis.x);
            _tip = pose.Tip - _origin;
            _tail = pose.Tail - _origin;
            _age = pose.Age;
            _drive = pose.Drive;
            _head = Vector2.Dot(_tip, _axis);
            _back = Vector2.Dot(_tail, _axis);
            _length = _head - _back;
            _hold = Max(0f, _drive - pose.Duration);
            _fade = 1f - Ease((_hold - .159f) / .204f);
            _build = Ease((_age - .025f) / .137f);
            var windUp = Min(_age, SpiralLance.Focus);
            _phase = 14f * windUp + 60f * windUp * windUp + 28f * Clamp(_drive, 0f, pose.Duration)
                + 14f * _hold + 1.16667f * (1f - Exp(-12f * _hold)) + 41f * pose.Pause + 92f * pose.Pause * pose.Pause;
            var drilling = pose.DrillAge >= 0f && pose.ReleaseAge < 0f;
            _press = drilling ? Ease((pose.DrillAge + .023f) / .137f) : 0f;
            _taut = pose.ReleaseAge >= 0f && pose.Steps == 4 ? 1f - Ease((pose.ReleaseAge - .017f) / .063f) : 0f;
            if (_hold <= .092f || float.IsNaN(_shedFrom)) _shedFrom = _back;
            if (_age < .35f) Wind(pose.Entry - _origin);
            if (_hold < .381f) Wake();
            if (_length > .11f && _fade > .002f) {
                Helix(false);
                Spine();
                Helix(true);
                if (!drilling && _drive > .002f) BreakAir();
                if (pose.Locked && _drive < .074f && pose.DrillAge < 0f) Sight();
            }
            if (_hold > 0f) Unravel(pose.Solid);

            var now = Time.time;
            var newest = pose.DrillAge >= 0f ? now - pose.DrillAge : float.NegativeInfinity;
            for (var i = 0; i < _count; i++) newest = Max(newest, _hits[i].At);
            for (var i = 0; i < _count; i++) {
                var (point, at) = _hits[i];
                if (now - at < HitLife) Impact(point - _origin, now - at, at < newest ? .22f : .83f);
            }
            if (drilling) Bite(_tip, pose.DrillAge, pose.PulseAge, pose.Steps);
            else if (pose.Steps == 4) PierceOut(pose.Contact - _origin, pose.ReleaseAge);
        }

        private Vector2 Lift(Vector2 p) {
            const float floor = -1.34f;
            if (_axis.y > 0f && p.y < floor + .47f) p.y = floor + .47f * Exp((p.y - floor - .47f) / .47f);
            return p;
        }

        private Vector2 Along(float x, float y = 0f) => _axis * x + _normal * y;
        private Vector2 Polar(float a) => _axis * Cos(a) + _normal * Sin(a);
        private static float Bell(float a) => Exp(-a * a);
        private static float Taper(float a) => Pow(Max(0, Sin(PI * a)), .66f);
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

        private void Fleck(Vector2 start, Vector2 middle, Vector2 tip, Vector2 offset, Color color, float tail, float alpha) {
            var bright = Tint(color, alpha);
            var dim = Tint(color, tail);
            mesh.Triangle(start, middle + offset, tip, dim, bright, bright);
            mesh.Triangle(start, tip, middle - offset, dim, bright, bright);
        }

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
            for (var i = 0; i <= 32; ++i) {
                var u = i / 32f;
                var s = 1f - u;
                _path[i] = a * (s * s * s) + (b * s + c * u) * (3f * s * u) + d * (u * u * u);
            }
            if (rim) Stroke(33, width * 2.14f, alpha * .77f, true);
            Stroke(33, width, alpha);
        }

        private void Blade(Vector2 a, Vector2 b, float radius, Color color, float alpha, float swell = .30f, float curvature = 0f) {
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

        private void Wind(Vector2 entryPoint) {
            var catchUp = Out(_age / .10f);
            var slack = 1f - Ease((_age - .08f) / .15f);
            var tighten = Ease(_age / .114f);
            var intake = Vector2.Lerp(entryPoint, _axis * .84f, tighten);
            var dest = Vector2.Lerp(intake, _axis * (Max(0, _head) * .54f), Ease(_drive / .091f));
            var flame = Ease(_age / .041f) * (1 - Ease((_age - .110f) / .141f));
            for (var j = 0; j < 3; j++) {
                var a = j * 2.094f + catchUp * 2.42f + _age * 6.5f;
                for (var i = 0; i <= 56; i++) {
                    var u = i / 56f;
                    var phi = a - 3.53f * (1 - u);
                    var r = (2.6f + .42f * Sin(a + .87f)) * (1 - .58f * tighten) * (.81f + .21f * u + .062f * Sin(phi * 3.29f));
                    var curled = _eye + Polar(phi) * r;
                    var extrude = Ease((u - .31f) / .69f) * catchUp;
                    _path[i] = Vector2.Lerp(curled, dest, extrude);
                }
                Stroke(57, .173f, flame * .70f, true, .53f);
                Stroke(57, .092f + .054f * tighten, flame, false, .54f);
            }
            for (var s = -1; s <= 1; s += 2) {
                var basePt = entryPoint + Vector2.left * (_axis.x * 3.67f);
                var bend = _normal * s * (.44f + .77f * slack);
                Arc(basePt, entryPoint + bend * 1.65f, _eye + bend, _axis * 1.04f, .057f, slack * .92f);
                Arc(_eye - _axis * 1.19f + bend, _eye - _axis * 1.67f - bend, _eye + _axis * .36f - bend, _axis * .79f, .091f, flame * .86f, true);
            }
            if (_drive >= 0) {
                var blast = 1 - Ease(_drive / .10f);
                Glow(_axis * .86f, _axis, 3.3f, 1.18f, .65f * blast);
                Shards(Vector2.zero, -_axis, _drive / .24f, 8, 2.47f, .82f);
            }
        }

        private void Sight() {
            var glint = Bell((_age - .102f) / .024f);
            var fold = Ease((_age - .023f) / .063f) * (1f - Ease(_drive / .052f));
            if (fold < .001f) return;
            var front = _tip + _axis * .13f;
            for (var k = -1; k <= 1; k += 2) {
                var b = _normal * k;
                var shoulder = front - _axis * 1.9f + b * (1.15f - .53f * fold);
                Arc(shoulder - b * .43f, shoulder + b * .46f, front - _axis * .78f + b * .14f, front, .076f, .92f * fold, true);
            }
            Blade(front - _axis * .43f, front + _axis * (.25f + 1.58f * glint), .065f, Silk, fold);
            Flare(front, _axis, .68f + .44f * glint, glint);
            Glow(front, _axis, 1.4f, .56f, fold * .51f);
        }

        private static float Width(float u) {
            var shaft = .163f - .038f * u;
            var eyeBulge = .126f * Bell((u - .128f) * 15.8f);
            var blade = .19f * Bell((u - .665f) * 9.4f);
            var taper = Pow(1f - Clamp01((u - .69f) / .31f), 1.22f);
            if (u > .665f) blade = .19f;
            return (shaft + eyeBulge + blade) * Ease(u / .078f) * taper;
        }

        private void Spine() {
            var weight = Lerp(.35f, 1f, _build) * (1f - .72f * Ease((_hold - .112f) / .166f));
            var a = _fade;
            var w = Min(1f, _length / 5.8f) * weight;
            var glow = 1 - Ease((_hold - .009f) / .142f);
            Glow(Along(_back + _length * .58f), _axis, _length * .69f, .86f * w, .31f * glow);
            for (var sign = -1; sign <= 1; sign += 2) {
                var outward = _normal * sign;
                for (var i = 0; i <= 144; i++) {
                    var u = i / 144f;
                    var r = w * Width(u);
                    var hole = Taper(Clamp01((u - .052f) / .155f));
                    var gap = .148f * w * hole;
                    var q = Along(Lerp(_back, _head, u), .012f * Sin(5.15f * u) * Taper(u));
                    var rim = Min(r * .42f, .026f * w * Taper(u));
                    var side = sign > 0 ? Silk : Frost;
                    mesh.GridVertex(q + outward * gap, Tint(Pearl, a), i, 0, 8);
                    mesh.GridVertex(q + outward * (gap + rim * .52f * hole), Tint(Rim, a * .93f), i, 1, 8);
                    mesh.GridVertex(q + outward * Lerp(gap, r, .19f), Tint(Silk, a), i, 2, 8);
                    mesh.GridVertex(q + outward * Lerp(gap, r, .77f), Tint(side, a), i, 3, 8);
                    mesh.GridVertex(q + outward * r, Tint(side, a), i, 4, 8);
                    mesh.GridVertex(q + outward * (r + rim * .26f), Tint(Rim, a * .91f), i, 5, 8);
                    mesh.GridVertex(q + outward * (r + rim), Tint(Rim, a * .77f), i, 6, 8);
                    mesh.GridVertex(q + outward * (r + rim * 1.58f), Tint(Rim, 0), i, 7, 8);
                }
            }
            Blade(Along(_back + .202f * _length), Along(_head - .085f * _length), .018f * w, Rim, a * .88f, .6f, .014f * w);
            Blade(Along(_back + .41f * _length, .052f * w), Along(_head - .053f * _length, .013f * w), .028f * w, Color.white, a, .41f);
            var spool = 1f - Ease((_hold - .068f) / .147f);
            var cord = Along(_back + _length * .182f);
            for (var j = 0; j < 3; j++) {
                var k = j == 0 ? 1f : j == 1 ? -.85f : .52f;
                var shift = _phase * .34f + j * 2.22f;
                var span = (4.04f - .59f * j) * (.71f + .29f * _build);
                var opening = k * (1.06f + .34f * Sin(shift)) * (1f - .39f * _press);
                var end = Lift(_tail - _axis * span + _normal * (.65f * Sin(shift - .77f) + k * .72f));
                var control1 = Lift(cord + _normal * opening * 1.12f - _axis * (_length * .091f));
                var control2 = Lift(_tail - _axis * (span * .49f) - _normal * opening * 1.32f);
                Arc(end, control2, control1, cord, j == 0 ? .109f : j == 1 ? .071f : .044f, a * spool * (1f - .18f * j), j == 0);
            }
            Glow(_tip, _axis, 1.71f, .254f * w, a * .69f);
            Glow(Along(_head - .32f * _length), _axis, 1.63f, .52f * w, a * .18f);
        }

        private void Helix(bool front) {
            var active = Ease(_age / .089f) * _fade;
            if (active < .006f || _length < .36f) return;
            var drive = 1f - Ease((_hold - .101f) / .194f);
            var turns = Min(1.26f, .27f + .057f * _length) + _press * .72f;
            var radius = Min(1f, .29f + .12f * _length) * (.51f + .52f * _build) * drive * (1f - .86f * _taut);
            for (var j = 0; j < 3; j++) {
                var off = j == 0 ? 0f : j == 1 ? 2.97f : 4.80f;
                var pitch = turns * (j == 2 ? .81f : 1f);
                var width = j == 0 ? .148f : j == 1 ? .093f : .046f;
                var feather = j == 0 ? 1f : j == 1 ? .94f : .74f;
                for (var i = 0; i <= 120; i++) {
                    var u = i / 120f;
                    var theta = pitch * 2f * PI * u + off - _phase + .26f * Sin(6.7f * u + _phase * .22f + j);
                    var envelope = Ease(u / .192f) * (1f - Ease((u - .61f) / .39f));
                    var r = radius * (.76f + .37f * Sin(u * PI) + .14f * Sin(_phase * .55f + u * 6.7f + j)) * (j == 0 ? 1f : j == 1 ? .83f : 1.24f);
                    var wound = u + _press * .59f * u * (1f - u);
                    var along = Lerp(_back - .54f + _press * .18f * _length, _head - (j == 0 ? .095f : j == 1 ? .139f : .046f) * _length, wound);
                    _path[i] = Lift(Along(along + .3f * r * Cos(theta) * envelope, Sin(theta) * r * envelope * (1f + .17f * _press)));
                    _depth[i] = Cos(theta);
                }
                if (!front) {
                    Stroke(121, width * 1.44f, active * .33f * feather, true, .46f);
                    Stroke(121, width * .71f, active * .7f * feather, false, .46f);
                    continue;
                }
                for (var k = 0; k < 3; k++) {
                    for (var i = 0; i <= 120; i++) {
                        var u = i / 120f;
                        var z = _depth[i];
                        var window = Ease((z + .18f) / .4f) * Ease(u / .082f) * (1f - Ease((u - .72f) / .28f));
                        var size = width * (.50f + .57f * z) * .56f * (k == 0 ? 1.79f : k == 1 ? 4.3f : 1f) * window;
                        var perp = Turn((_path[Min(i + 1, 120)] - _path[Max(i - 1, 0)]).normalized);
                        var alpha = active * window * feather * (k == 0 ? .88f : k == 1 ? .12f : 1f);
                        var col = k == 0 ? Rim : j == 1 ? Pearl : Silk;
                        var tint = Tint(col, alpha);
                        mesh.GridVertex(_path[i] + perp * size, tint, i, 0, 2);
                        mesh.GridVertex(_path[i] - perp * size, tint, i, 1, 2);
                    }
                }
            }
        }

        private void Wake() {
            if (_drive < 0) return;

            var loose = 1f - Ease((_hold - .05f) / .28f);
            var show = Ease(_drive / .08f) * loose * (1f - .78f * _taut);
            for (var strand = 0; strand < 3; strand++) {
                var sign = strand % 2 == 0 ? 1 : -1;
                var shift = Seed(strand + 3);
                var radius = sign * (.6f + shift * 1.5f);
                var far = Min(_head, 19f);
                var start = Along(-3.24f + shift * 3.1f + 11.9f * _hold, radius * (.42f + .47f * shift));
                var finish = Along(far * (.46f + .19f * shift), radius * .08f);
                var a = Along(far * .13f, radius * (1f + .72f * Sin(shift + _phase * .46f)));
                var b = Along(far * .48f, -radius * (.4f + .96f * Cos(_phase * .28f + strand)));
                Arc(Lift(start), Lift(a), Lift(b), finish, strand < 2 ? .052f : .031f, show * (strand < 2 ? .73f : .45f), strand == 0);
            }
            for (var i = 0; i < 16; i++) {
                var seed = Seed(i);
                var u2 = Repeat(1.38f * _age + Seed(i + 3), 1f);
                var s = i % 2 == 0 ? 1 : -1;
                var x = Min(_head, (_head + 3f) * u2 - 3f);
                var y = s * (.57f + .93f * seed + _hold * (4f + seed)) * Sin(PI * u2);
                var p = Lift(Along(x, y + .51f * Sin(i + 4f * u2)));
                var v = (_axis + _normal * (.14f * s * Cos(i + u2 * 14f))).normalized;
                var z = show * Taper(u2);
                var color = i % 4 == 0 ? Frost : Silk;
                var w = .026f + .04f * seed;
                Fleck(p - v * (.31f + .94f * seed), p, p + v * .11f, _normal * w, color, .01f, z);
            }
        }

        private void BreakAir() {
            var drive = Ease(_drive / .066f) * (1f - Ease(_hold / .121f));
            if (drive <= .001f) return;
            var glint = Bell((_hold - .042f) / .025f) * Ease((_drive - .066f) / .065f);
            Glow(_tip, _axis, 1.86f, .31f, glint);
            Blade(_tip - _normal * .48f * glint, _tip + _normal * .61f * glint, .034f * glint, Silk, glint, .5f);
            var wave = Out((_drive - .031f) / .147f);
            for (var sign = -1; sign <= 1; sign += 2) {
                var up = _normal * sign;
                var shoulder = _tip - _axis * (.29f * _length) + up * .71f;
                var k = sign > 0 ? 1f : .73f;
                var end = _tip - _axis * (1.78f + wave * 4.57f) * k + up * (.54f + wave * 1.69f) * k;
                Arc(_tip - _axis * .08f, _tip - _axis * 1.46f + up * .86f, end + _axis * 1.55f, end, .049f, drive * .76f);
                Blade(shoulder - _axis * 2.12f + up * .32f, shoulder + _axis * .12f, .029f, Silk, drive * .69f, .72f);
            }
        }

        private void Shards(Vector2 p, Vector2 v, float u, int count, float reach, float width) {
            if (u < 0 || u >= 1) return;
            var norm = Turn(v);
            for (var i = 0; i < count; i++) {
                var k = Seed(i + 11);
                var q = Clamp01(u * (1f + .52f * Seed(i)));
                var angle = (Seed(i + 3) - .5f) * width * 2f;
                var ray = v * Cos(angle) + norm * Sin(angle);
                var extent = Out(q) * (.35f + .70f * k) * reach;
                var at = p + ray * extent - Vector2.up * (.82f * q * q);
                var col = i % 3 == 0 ? Frost : Silk;
                var size = (.045f + .09f * k) * (1f - .52f * q);
                var opacity = Ease(q / .113f) * (1f - Ease((q - .34f) / .66f));
                Fleck(at - ray * (.68f + .86f * k) * (1f - q), at, at + ray * size * 1.4f, Turn(ray) * size * .66f, col, opacity * .04f, opacity);
            }
        }

        private void Bite(Vector2 p, float age, float last, int count) {
            var squeeze = Ease(age / .145f);
            var fresh = 1f - Ease(last / .048f);
            var length = 3.6f - 1.08f * squeeze - .58f * fresh;
            var reach = 2.22f - .66f * squeeze + .28f * fresh;
            for (var i = 0; i < 2; i++) {
                var phi = _phase + i * PI;
                for (var j = 0; j <= 52; j++) {
                    var u = j / 52f;
                    var a = phi - 3.26f * (1 - u);
                    var rad = reach * (.23f + .77f * (1f - u));
                    var distance = (1 - u) * length;
                    _path[j] = p - _axis * (distance + Cos(a) * rad * .31f) + _normal * (Sin(a) * rad);
                }
                var w = i == 0 ? .122f : .077f;
                Stroke(53, w * 1.69f, .67f, true, .53f);
                Stroke(53, w, .94f, false, .54f);
            }
            var normal = (_normal + _axis * (count % 2 == 0 ? -.61f : .5f)).normalized;
            Glow(p, _axis, 1.26f, .58f, .38f + .41f * fresh);
            var start = p - normal * 1.14f;
            var end = p + normal * (1.56f + .20f * squeeze);
            Blade(start, end, .125f, Ink, .86f * fresh * fresh, .46f);
            Blade(start, end, .075f, Silk, fresh, .46f);
            for (var i = 0; i < count; i++) {
                var u = (age - SpiralLance.Interval * i) / .104f;
                if (u < 0 || u >= 1) continue;
                for (var j = 0; j < 6; j++) {
                    var sign = j % 2 == 0 ? -1 : 1;
                    var r = Seed(i * 11 + j);
                    var d = (-_axis * (.26f + r) + _normal * sign * (1.32f - r * .83f)).normalized;
                    var at = p + d * (.32f + Out(u) * (1.31f + r * 1.37f));
                    var col = j % 3 == 0 ? Frost : Silk;
                    Blade(at - d * (.31f + r * .77f) * (1 - u), at, .032f + .046f * r, col, 1 - Ease(u), .58f, .078f * sign);
                }
            }
        }

        private Vector2 SweepFloor(Vector2 p, Vector2 point) {
            if (_axis.y >= -.08f) return point;
            if (_floorReach < 0f) {
                _floorReach = 7f;
                var filter = new ContactFilter2D { useTriggers = false };
                filter.SetLayerMask(1 << (int) PhysLayers.TERRAIN);
                Physics2D.Raycast(_origin + p, Vector2.down, filter, _ground, _floorReach);
                foreach (var hit in _ground) {
                    if (hit.collider != null && !hit.collider.CompareTag("Piercable Terrain"))
                        _floorReach = Min(_floorReach, hit.distance);
                }
                _ground.Clear();
            }
            var y = p.y - _floorReach + .09f;
            if (point.y >= y + .46f) return point;
            var loss = y + .46f - point.y;
            point.y = y + .46f * Exp(-loss / .46f);
            point.x += Sign(_axis.x) * .71f * loss;
            return point;
        }

        private void PierceOut(Vector2 p, float dt) {
            if (dt < 0 || dt > .22f) return;
            var flare = 1f - Ease((dt - .012f) / .055f);
            var z = Out(dt / .098f);
            var flash = (_normal + _axis * .33f).normalized;
            var lower = _axis.y > .08f ? 2.67f : 1.93f;
            Glow(p, _axis, 4.92f, 1.93f, .78f * flare);
            Glow(p, flash, 4.38f, .78f, .58f * flare);
            Blade(p - flash * lower, p + flash * 4.12f, .143f, Silk, flare, .43f);
            Blade(p - _axis * 3.14f, SweepFloor(p, p + _axis * 6.29f), .172f, Silk, flare, .4f);
            var bloom = 1f - Ease((dt - .018f) / .117f);
            for (var s = -1; s <= 1; s += 2) {
                var up = _normal * s;
                var k = s > 0 ? 1f : _axis.y > .08f ? .68f : .43f;
                var sweep = s > 0 ? 1f : 1.28f;
                var lift = (1.22f + z * 3.46f) * k;
                var end = p + _axis * (.64f + z * 2.74f) * sweep + up * lift;
                var bend = p + _axis * (.46f + z * 2.46f) * sweep;
                var near = p - _axis * (.64f + 1.56f * z);
                var slope = bend + up * (.91f + z * 1.56f) * k;
                var flick = bend + up * lift * .48f;
                if (s < 0) {
                    end = SweepFloor(p, end);
                    slope = SweepFloor(p, slope);
                    flick = SweepFloor(p, flick);
                }
                Arc(near, bend - up * .56f, slope, end, .17f, bloom, true);
                var feather = end - _axis * (.82f + z * .73f) - up * .19f;
                Arc(near - _axis * .61f, bend - _axis * .22f, flick, feather, .067f, .76f * bloom);
                var edge = p + _axis * (2.23f + z * 4.46f) * sweep + up * (.58f + z * 1.69f) * k;
                if (s < 0) edge = SweepFloor(p, edge);
                Blade(p + _axis * z, edge, .117f, Silk, 1f - Ease(dt / .09f), .32f, .16f * s);
                var outwards = (up * .86f - _axis * .56f).normalized;
                var chip = p + outwards * (1.78f + 2.07f * z) * k;
                Blade(p + outwards * .49f, chip, .079f, Pearl, bloom * .92f, .21f, s * .10f);
            }
            Shards(p, _axis, dt / .214f, 16, 5.58f, 1.06f);
            Shards(p, -_axis, dt / .161f, 8, 3.54f, 1.25f);
        }

        private void Impact(Vector2 p, float dt, float gain) {
            var u = dt / HitLife;
            var shift = Out(u);
            var flare = (1f - Ease((dt - .009f) / .052f)) * gain;
            var slash = (_normal + _axis * .51f).normalized;
            var height = 2.38f + .69f * shift;
            Glow(p, _axis, 3.16f, 1.26f, .68f * flare);
            Blade(p - slash * height * .65f, p + slash * height, .103f, Silk, flare, .46f);
            Blade(p - _axis * 2.25f, p + _axis * 3.47f, .103f, Silk, flare, .44f);
            var echo = (1f - Ease(u / .53f)) * gain;
            var r = .58f + shift * 2.73f;
            for (var sign = -1; sign <= 1; sign += 2) {
                var up = sign * _normal;
                var k = sign > 0 ? 1f : .59f;
                var start = p - up * .43f - _axis * .74f;
                var end = p + up * (r * 1.18f * k) + _axis * (r * .29f * sign);
                var bend = p + _axis * r * (sign > 0 ? .64f : .30f);
                Arc(start, bend, bend + up * r * .75f, end, .102f, echo, true);
                Blade(p + up * .16f, p + up * r * .62f + _axis * (1.44f + r * k), .065f, Silk, .79f * echo);
            }
            Shards(p, _axis, u, 12, 4.46f, 1.03f);
            Shards(p, -_axis, u, 6, 2.69f, 1.1f);
        }

        private void Unravel(bool wall) {
            if (wall && _hold < .19f) Shards(_tip, -_axis, _hold / .19f, 11, 2.48f, 1.14f);
            if (_hold < .092f) return;
            for (var i = 0; i < 11; i++) {
                var u = (i + .16f) / 11f;
                var release = .092f + .234f * (.5f - Sin(Asin(1f - 2f * u) / 3f));
                var v = (_hold - release) / .174f;
                if (v <= 0f || v >= 1f) continue;
                var speed = Out(v);
                var a = Taper(v);
                var s = Seed(i * 11);
                var sign = i % 2 == 0 ? 1 : -1;
                if (wall && u > .74f && _axis.y < 0f) sign = 1;
                var x = Lerp(_shedFrom, _head, u);
                var run = Min(2.48f + 1.18f * s, _head - x);
                var start = Along(x - .23f + run * .46f * speed, .11f * sign);
                var end = Along(x + run * (.32f + speed * .67f), sign * (.32f + (1.22f + s * .62f) * speed));
                var curl = _normal * sign * (.71f + .72f * s + .28f * speed);
                var mid = Vector2.Lerp(start, end, .53f);
                Arc(start, mid + curl, mid - curl * .69f, end, .044f + .023f * s, .82f * a);
                Glow(end, _axis, .46f, .23f, a * .48f);
                if (i % 3 == 0) Shards(start, _axis, v, 3, 1.18f, 1.15f);
            }
        }
    }
}
