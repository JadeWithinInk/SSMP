using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal sealed partial class SilkComboView {
    private static readonly Color StitchInk = new(.036f, .049f, .082f);
    private float _stitchCutAt = float.PositiveInfinity;

    internal void CutDoubleStitch() => _stitchCutAt = Min(_stitchCutAt, Time.time);

    private void DrawDoubleStitch(ComboShow show, Vector2 wind, Vector2 contact, Vector2 flight, Vector2 target,
        float age) {
        if (!Begin((Vector3) contact + Vector3.back * .43f)) return;
        var hit = show.Phase == ComboPhase.Burst;
        var last = show.StitchIndex == 3;
        var side = show.StitchIndex == 2 ? -1f : 1f;
        var axis = (flight + (wind - target).normalized * .65f).normalized;
        var normal = new Vector2(-axis.y, axis.x);
        var pull = hit ? 1f : SmoothStep(0f, 1f, age / show.Duration);
        var pierce = hit ? SmoothStep(0f, 1f, age / .083f) : 0f;
        if (pierce < 1f) {
            var back = (axis + normal * (last ? -.08f : side * .32f)).normalized;
            var rise = normal * side * (1f - pull);
            var tip = (wind - contact) * (.66f * (1f - pull)) + rise * .51f - back * (pierce * 1.33f);
            var length = (.29f + pull * (last ? 1.38f : 1.02f)) * (1f - .36f * pierce);
            var tail = tip + back * length;
            var light = (.47f + .53f * pull) * (1f - pierce);
            var root = wind - contact + normal * (.58f * side);
            StitchStrand(root, tail, normal * side * (.17f + .64f * (1f - pull)), .066f, light);
            StitchStrand(root + axis * .38f, tail, normal * (-.39f * side), .034f, light * .72f);
            StitchNail(tip, tail, back, last ? .116f : .089f, light);
        }
        if (hit) {
            var mark = Vector2.ClampMagnitude(target - contact, .43f);
            var release = last ? age - .015f : Time.time - _stitchCutAt;
            var split = SmoothStep(0f, 1f, release / (last ? .17f : .095f));
            var thread = SmoothStep(0f, 1f, (show.Duration - age) / .105f) * (1f - split);
            var slope = last ? axis : axis * .8f + normal * (.6f * side);
            var bend = new Vector2(-slope.y, slope.x);
            Glint(Vector3.zero, axis, normal, last ? .78f : .56f, White, 1f - SmoothStep(0f, 1f, age / .075f));
            for (var sign = -1; sign <= 1; sign += 2) {
                var outwards = slope * sign;
                var curl = bend * (side * sign);
                var inner = mark + (outwards * .88f + curl * .49f) * split;
                var outer = mark + outwards * (.57f + .17f * pierce + .74f * split);
                StitchStrand(inner, outer, curl * (.059f - .38f * split), .064f, thread, .62f + .38f * split,
                    stitch: true);
                if (last && split > 0f && split < 1f) {
                    var end = outer + curl * (.18f + .53f * split);
                    StitchStrand(end - outwards * .36f, end, curl * -.081f, .044f, Sin(PI * split));
                }
            }
            if (_sounded != true && age < .1f) Chime(show.Form, contact, true, show.StitchIndex);
            _sounded = true;
        }
        Finish();
    }

    private void StitchNail(Vector2 tip, Vector2 tail, Vector2 axis, float width, float light) {
        var normal = new Vector2(-axis.y, axis.x);
        var shoulder = Vector2.Lerp(tip, tail, .76f);
        var ink = StitchInk;
        ink.a = .84f * light;
        var ivory = White;
        ivory.a = light;
        var shade = new Color(.68f, .75f, .84f, light);
        Glow((tip + tail) * .5f, axis, normal, 1.23f, .34f, White, .34f * light);
        for (var side = -1; side <= 1; side += 2) {
            var edge = normal * side;
            var guard = shoulder + edge * width;
            var outer = guard + edge * .039f;
            Triangle(tip - axis * .08f, outer, tail + axis * .05f, ink);
            Triangle(tip, guard, tail, ivory, side > 0 ? ivory : shade, ivory);
            StitchStrand(guard, tail + edge * .17f, -edge * .075f, .062f, light);
        }
    }

    private void StitchStrand(Vector2 from, Vector2 to, Vector2 bow, float width, float alpha, float taper = 1f,
        bool stitch = false) {
        if (alpha <= .001f) return;
        for (var i = 0; i <= 12; i++) {
            var t = i / 12f;
            Path[i] = Vector2.Lerp(from, to, t) + bow * (4f * t * (1f - t));
        }
        Stroke(13, width + (stitch ? .096f : .048f), StitchInk, alpha * (stitch ? .88f : .66f), taper);
        Stroke(13, width, White, alpha, taper);
    }
}
