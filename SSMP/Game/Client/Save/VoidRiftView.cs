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
            _rift.Draw(entry, tip, storm, tip, age, -1f, false, tip);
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
        private static readonly Color Pearl = new(.89f, .94f, 1f);
        private static readonly Color Ink = new(.009f, .012f, .024f);
        private PierceFlash _flash;

        internal void Draw(Vector2 entry, Vector2 tip, Vector2 storm, Vector2 impact, float age, float closing,
            bool struck, Vector2 carrier) {
            var delta = tip - entry;
            var length = delta.magnitude;
            var axis = length > .001f ? delta / length : Vector2.right;
            var normal = new Vector2(-axis.y, axis.x);
            if (normal.y < 0f) normal = -normal;
            if (!mesh.Begin((Vector3) entry + Vector3.back * .55f)) return;
            if (closing < .19f && length > .001f) {
                var centre = storm - entry;
                var reach = Clamp(Vector2.Dot(centre, axis), 0f, SilkCombo.StormRadius);
                var bend = Clamp(Vector2.Dot(centre, normal), -1.6f, 1.6f);
                var open = SmoothStep(0f, 1f, (age + .015f) / .068f);
                var advance = length;
                Split(axis, normal, advance, reach, bend, open, closing, true);
                Split(axis, normal, advance, reach, bend, open, closing, false);
            }
            if (closing >= PierceSpin.PassInterval && closing < 3 * PierceSpin.PassInterval && length > .001f) {
                var second = closing < 2 * PierceSpin.PassInterval;
                var t = closing / PierceSpin.PassInterval - (second ? 1f : 2f);
                var side = normal * ((second ? 1f : -1f) * PierceSpin.PathRadius);
                var bow = side * (1.25f - 1.6f * t);
                var from = delta * (.7f * t);
                Arc(from, Vector2.Lerp(from, delta, .24f) + bow, Vector2.Lerp(from, delta, .76f) + bow,
                    delta, .075f, second ? Pearl : White, (1f - t) * .9f);
            }
            var pickup = closing < 0f ? SmoothStep(0f, 1f, length / 3.1f) : 1f;
            if (pickup > 0f) Orbit(carrier - entry, delta.x >= 0f, pickup, closing);
            var elapsed = struck && closing >= 0f ? _flash.Age(closing) : -1f;
            if (elapsed is >= 0f and < PierceFlash.Duration) {
                var point = impact - entry;
                var cut = normal * .79f - axis * .61f;
                var t = elapsed / PierceFlash.Duration;
                var fade = 1f - SmoothStep(0f, 1f, t);
                var start = point - cut * (.90f - .74f * t);
                var end = point + cut * (1.68f + .36f * t);
                Arc(start, point - axis * .14f, point - axis * .24f, end, .18f * fade, White, fade, outline: true);
            }
            mesh.Finish();
        }

        private void Orbit(Vector2 centre, bool right, float pickup, float age) {
            var fade = 1f - SmoothStep(0f, 1f, (age - PierceSpin.Window) / (RiftDuration - PierceSpin.Window));
            var alpha = pickup * fade;
            if (alpha <= .001f) return;
            var direction = right ? 1f : -1f;
            var angle = PierceSpin.Angle(age) - (1f - pickup) * 1.35f;
            var radius = PierceSpin.Radius * (.64f + .36f * pickup);
            const int steps = 48;
            for (var i = 0; i <= steps; i++) {
                var u = i / (float) steps;
                var t = angle + PI * (.5f - (1f - u) * (.6f + .4f * pickup) * fade);
                var radial = new Vector2(direction * Cos(t), Sin(t));
                var point = centre + radial * radius;
                mesh.Path[i] = point;
                // A tapered blade and a soft fringe share one open silhouette.
                var w = .112f * Pow(Max(0f, Sin(PI * u)), .62f) * (.16f + 1.58f * u * u) * alpha;
                for (var j = 0; j < 5; j++) {
                    var tint = j == 2 ? White : Pearl;
                    tint.a = j == 2 ? alpha : j is 1 or 3 ? .68f * alpha : 0f;
                    var offset = (j - 2) * (j is 0 or 4 ? 1.65f : .62f);
                    mesh.GridVertex(point + radial * (offset * w), tint, i, j, 5);
                }
            }
            mesh.Stroke(steps + 1, .056f, White, alpha, 1f);
        }

        private void Split(Vector2 axis, Vector2 normal, float advance, float reach, float bend, float open,
            float closing, bool upper) {
            var side = upper ? 1f : -1f;
            var back = SmoothStep(0f, 1f, closing / (upper ? .19f : .145f));
            var rest = axis * reach + normal * bend;
            var height = PierceSpin.PathRadius * (upper ? 1.35f : 1.16f) * open;
            var n = normal * side;
            var lead = advance * (upper ? 1f : .82f);
            var root = n * (.12f + .35f * open);
            var knee = axis * (.14f * lead) + n * height;
            var shoulder = axis * (.68f * lead) + n * (height * .92f);
            var end = axis * lead + n * (.08f + .11f * open);

            // Turn both arcs around the storm centre, keeping their ends in the same order.
            var angle = back * .86f;
            var tangent = axis * Cos(angle) + normal * Sin(angle);
            var radial = (normal * Cos(angle) - axis * Sin(angle)) * side;
            root = Vector2.Lerp(root, rest - tangent * 1.8f + radial * .54f, back);
            knee = Vector2.Lerp(knee, rest - tangent * 1.36f + radial * 2.24f, back);
            shoulder = Vector2.Lerp(shoulder, rest + tangent * 1.44f + radial * 2.06f, back);
            end = Vector2.Lerp(end, rest + tangent * 1.85f + radial * .18f, back);
            Arc(root, knee, shoulder, end, upper ? .076f : .061f, upper ? White : Pearl,
                (.45f + .55f * open) * (1f - back * back));
        }

        private void Arc(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float width, Color tint, float alpha,
            bool outline = false) {
            if (alpha <= .001f) return;
            const int steps = 36;
            for (var i = 0; i <= steps; i++) {
                var t = i / (float) steps;
                var s = 1f - t;
                mesh.Path[i] = a * (s * s * s) + b * (3f * t * s * s) + c * (3f * t * t * s) + d * (t * t * t);
            }
            mesh.Stroke(steps + 1, width * 2.8f, tint, alpha * .14f, 1f);
            if (outline) mesh.Stroke(steps + 1, width * 1.48f, Ink, alpha * alpha * .82f, 1f);
            mesh.Stroke(steps + 1, width, tint, alpha, 1f);
        }
    }
}
