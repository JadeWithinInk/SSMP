using UnityEngine;
using static UnityEngine.Mathf;
using Object = UnityEngine.Object;

namespace SSMP.Game.Client.Save;

internal sealed class TetherThread {
    private readonly Weave _silk = new();
    private GameObject? _root;
    private Transform? _needle;
    private Bounds _needleBounds;
    private float _side;

    internal void Draw(HeroController hero, GameObject upper, GameObject lower, float frame, float releaseFrame,
        float tilt, float scale, float arrival) {
        if (frame < TetherMotion.Throw || releaseFrame >= TetherMotion.Retract || hero == null) {
            Clear();
            return;
        }
        if (_root == null) {
            if (releaseFrame >= 0f) return;
            Prepare(hero);
        }

        var top = upper.transform.position;
        var waist = lower.transform.position + Vector3.down * .60f;
        var dx = waist.x - top.x;
        if (_side == 0f || frame < TetherMotion.Hit && Abs(dx) > .1f)
            _side = Abs(dx) > .1f ? Sign(dx) : -Sign(upper.transform.lossyScale.x);
        var start = top + new Vector3(_side * .36f, -.91f);
        start.z = waist.z = hero.transform.position.z - .08f;
        var flight = TetherMotion.Flight(frame);
        var since = frame - TetherMotion.Hit;
        var wind = TetherMotion.Launch - TetherMotion.Hit;
        var wrap = Clamp01(since / (wind * .72f));
        var tight = SmoothStep(0f, 1f, (since / wind - .48f) / .52f);
        var release = SmoothStep(0f, 1f, releaseFrame / TetherMotion.Retract);
        var turn = Quaternion.Euler(0f, 0f, tilt);
        var radius = Lerp(.88f, .57f, tight);
        var contact = waist + turn * new Vector3(-_side * radius, -.16f) * scale;
        var delta = contact - start;
        var reach = Clamp01(Abs(delta.x) / 3f);
        var lift = (.16f * (1f - tight) + Min(2.1f, Max(0f, start.y - waist.y - .12f) * .61f)
            * (1f - SmoothStep(0f, 1f, (frame - TetherMotion.Launch) / 6f))) * reach;
        var travel = flight * (1f - release);
        var tip = start + delta * travel + Vector3.up * (4f * lift * travel * (1f - travel));
        var axis = (delta + Vector3.up * (4f * lift * (1f - 2f * travel))).normalized;
        var length = Min((tip - start).magnitude * .72f, Lerp(2.12f, .78f, tight) * scale);
        var eye = tip - axis * (.93f * length);
        if (_needle != null) {
            var size = length / _needleBounds.size.x;
            var rotation = Quaternion.Euler(0f, 0f, Atan2(-axis.y, -axis.x) * Rad2Deg);
            var point = new Vector3(_needleBounds.min.x, _needleBounds.center.y);
            _needle.localScale = Vector3.one * size;
            _needle.SetPositionAndRotation(tip - rotation * (point * size), rotation);
        }

        var fraction = Abs(delta.x) > .1f ? Clamp01((eye.x - start.x) / delta.x) : 0f;
        _silk.Draw(waist, start - waist, eye - waist, tip - waist, axis, turn, _side, frame, wrap,
            radius, tight, lift * fraction * fraction, scale, arrival, release, _needle == null);
    }

    private void Prepare(HeroController hero) {
        _root = new GameObject("Tether silk") { layer = hero.gameObject.layer };
        var clip = hero.GetComponent<tk2dSpriteAnimator>()?.GetClipByName("Harpoon Needle");
        if (!CoopPose.Usable(clip)) return;
        var frame = clip!.frames[^1];
        var needle = new GameObject("Tether needle") { layer = _root.layer };
        needle.transform.SetParent(_root.transform, false);
        var sprite = tk2dBaseSprite.AddComponent<tk2dSprite>(needle, frame.spriteCollection, frame.spriteId);
        _needleBounds = sprite.GetBounds();
        if (_needleBounds.size.x > 0f) {
            _needle = needle.transform;
            needle.GetComponent<Renderer>().sortingOrder = 7;
        } else needle.SetActive(false);
    }

    internal void Clear() {
        if (_root != null) {
            _root.SetActive(false);
            Object.Destroy(_root);
        }
        _silk.Clear();
        _root = null;
        _needle = null;
        _side = 0f;
    }

    private sealed class Weave() : SilkMesh("SSMP tether weave", 8) {
        private static readonly Color Ivory = new(1f, .995f, .95f);

        internal void Draw(Vector3 waist, Vector3 start, Vector3 eye, Vector3 tip, Vector3 axis,
            Quaternion turn, float side, float frame, float wrap, float radius, float tight, float lift,
            float scale, float arrival, float release, bool fallback) {
            if (!Begin(waist)) return;
            var since = frame - TetherMotion.Hit;
            var pull = frame - TetherMotion.Launch;
            var fade = (1f - release) * (1f - .32f * arrival);
            var normal = new Vector3(-axis.y, axis.x);
            if (fallback) Triangle(eye + normal * .067f, eye - normal * .067f, tip, White);
            var span = eye - start;
            var distance = span.magnitude;
            var up = new Vector3(-span.y, span.x).normalized * side;
            var reach = Clamp01(distance / 2.4f);
            var slack = 1f - .86f * tight;
            var thickness = Lerp(.68f, 1f, scale) * (1f - .35f * release);
            for (var strand = 0; strand < 2; strand++) {
                var sign = strand == 0 ? 1f : -1f;
                for (var i = 0; i <= 48; i++) {
                    var t = i / 48f;
                    var bend = 4f * lift * t * (1f - t);
                    var sway = .085f * Sin(7f * t - frame * .26f);
                    var wave = .24f * Sin(6.5f * t - frame * .23f + .85f) + .093f;
                    var offset = slack * (sway + sign * wave - .06f) + sign * .034f;
                    Path[i] = Vector3.Lerp(start, eye, t) + Vector3.up * bend
                        + up * (offset * reach * Sin(PI * t));
                }
                Stroke(49, .094f * thickness, Ivory, .125f * fade, .55f);
                Stroke(49, (strand == 0 ? .041f : .029f) * thickness, Ivory,
                    fade * (strand == 0 ? 1f : .85f), .29f);
                if (strand == 0 && since > 0f && pull < 0f) {
                    var pos = (1f - wrap * .64f - tight * .36f) * 48f;
                    var index = Clamp(FloorToInt(pos), 0, 47);
                    Glint(Vector3.Lerp(Path[index], Path[index + 1], pos - index), axis, normal, .135f,
                        Ivory, .88f * reach);
                }
            }
            if (since < 0f) {
                Glint(tip, axis, normal, .128f, Ivory, .93f);
            } else {
                var flash = 1f - SmoothStep(0f, 1f, since / 4.7f);
                Glint(tip, axis * 1.55f, normal, .39f * flash, Ivory, flash);
                Coils(turn, side, scale, radius, wrap * (1f - release), fade);
                if (pull >= 0f && release <= 0f) {
                    for (var i = 0; i < 5; i++) {
                        var t = Repeat(pull * .073f + i * .41f, 1f);
                        var arc = Sin(t * PI);
                        var p = axis * ((.43f + 1.59f * t) * scale)
                            + normal * ((i % 2 == 0 ? 1f : -1f) * (.36f + .12f * i + .25f * arc) * scale);
                        Path[0] = p;
                        Path[1] = p + axis * .11f + normal * (.024f * arc);
                        Path[2] = p + axis * (.19f + .12f * arc);
                        Stroke(3, .043f * scale, Ivory, arc * (1f - arrival), 1f);
                    }
                }
            }
            Finish();
        }

        private void Coils(Quaternion turn, float side, float scale, float radius, float wrap, float fade) {
            if (wrap <= 0f) return;
            for (var half = 0; half < 4; half++) {
                var progress = Clamp01(wrap * 4f - half);
                if (progress <= 0f) break;
                var front = half % 2 == 0;
                for (var i = 0; i <= 24; i++) {
                    var t = half + progress * i / 24f;
                    var x = -side * radius * Cos(PI * t);
                    var y = -.16f + .105f * t - .15f * Sin(PI * t) + .07f * Sin(PI * t * .5f);
                    Path[i] = turn * new Vector3(x, y) * scale;
                }
                var width = (front ? .057f : .033f) * Sqrt(scale);
                if (front) Stroke(25, width * 2.55f, White, .17f * fade, .48f);
                Stroke(25, width, Ivory, (front ? 1f : .38f) * fade, .26f);
                if (progress < 1f) Glint(Path[24], Vector3.right, Vector3.up, .154f * scale, Ivory, fade);
            }
        }

        internal void Clear() => DisposeMesh();
    }
}
