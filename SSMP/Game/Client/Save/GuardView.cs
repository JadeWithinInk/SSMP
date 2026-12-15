using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal sealed class GuardView() : SilkMesh("SSMP shared parry", 9) {
    internal GuardLease Lease { get; private set; }
    private float _started;
    private bool _breaking;
    private Vector3 _centre, _direction;
    private bool _failed;

    internal void Start(GuardLease lease, float now) {
        Lease = lease;
        _started = now;
        _breaking = false;
        _failed = false;
    }

    internal void Break(Vector3 centre, Vector3 direction, float now) {
        Lease = default;
        _started = now;
        _centre = centre;
        _direction = direction;
        _breaking = true;
    }

    internal bool DrawImpact(float now) {
        if (!_breaking || _failed || now >= _started + .2f) return false;
        Draw(_centre, _centre, now);
        return true;
    }

    internal void Draw(Vector3 from, Vector3 to, float now) {
        if (_failed) return;
        try {
            to.z -= .19f;
            if (!Begin(to)) return;
            var elapsed = now - _started;
            if (_breaking) {
                Scatter(elapsed / .2f);
                Finish();
                return;
            }
            var fade = SmoothStep(0f, 1f, (Lease.Until - now) / .15f);
            var light = Clamp01(elapsed / (Lease.Offer.Linked ? .19f : .13f));
            var origin = new Vector3(from.x - to.x, from.y - to.y);
            if (light < 1f && origin.sqrMagnitude > .25f) Transfer(origin, light, fade);
            Shield(elapsed, fade);
            Finish();
        } catch (System.Exception error) {
            _failed = true;
            DisposeMesh();
            SSMP.Logging.Logger.Warn($"Shared parry display unavailable: {error.Message}");
        }
    }

    private void Scatter(float t) {
        var up = new Vector3(-_direction.y, _direction.x);
        var pull = SmoothStep(0f, 1f, t * 4f);
        var split = Clamp01((t - .2f) / .8f);
        var knot = _direction * .68f;
        for (var i = 0; i < 12; i++) {
            var angle = i * PI / 6f;
            var radial = Cos(angle) * _direction + Sin(angle) * up;
            var tip = Vector3.Lerp(radial * .92f, knot, pull);
            var flight = radial * (.55f + .19f * (i % 4)) + _direction * .42f;
            for (var j = 0; j <= 10; j++) {
                var u = j / 10f;
                var tail = (u - 1f) * .42f * (1f - split);
                Path[j] = tip + flight * (split + tail) + up * (Sin(PI * u + angle) * .12f * (1f - pull));
            }
            Stroke(11, i % 2 == 0 ? .048f : .029f, i % 2 == 0 ? White : Gold, 1f - split, 1f);
        }
        Glint(knot, _direction, up, .43f, Gold, 1f - split);
    }

    private void Transfer(Vector3 from, float progress, float fade) {
        var axis = -from.normalized;
        var up = new Vector3(-axis.y, axis.x);
        var gold = Lease.Offer.Linked;
        var tip = SmoothStep(0f, 1f, progress);
        var strength = fade * (1f - SmoothStep(0f, 1f, (progress - .7f) / .3f));
        for (var i = 0; i <= 40; i++) {
            var t = i / 40f * (gold ? 1f : tip);
            var bend = gold ? -.035f : .23f * Sin(4f * t - progress);
            Path[i] = from * (1f - t) + up * (Sin(PI * t) * bend);
        }
        Stroke(41, gold ? .34f : .18f, Gold, .32f * strength, .6f);
        Stroke(41, gold ? .11f : .065f, Gold, strength, .7f);
        Stroke(41, .031f, White, strength, .7f);
        var spot = from * (1f - tip) + up * (Sin(PI * tip) * (gold ? -.035f : .23f * Sin(4f * tip - progress)));
        Glow(spot, axis, up, 1.22f, .38f, Gold, strength);
        Glint(spot, axis, up, .3f, Gold, strength);
    }

    private void Shield(float elapsed, float fade) {
        var rise = SmoothStep(0f, 1f, elapsed / .14f);
        var radius = .83f + .11f * (1f - rise) + .03f * Sin(elapsed * 15f);
        var brightness = (.55f + .45f * rise) * fade;
        for (var side = -1; side <= 1; side += 2) {
            for (var strand = -1; strand <= 1; strand += 2) {
                for (var i = 0; i <= 40; i++) {
                    var t = i / 40f;
                    var arc = (t - .5f) * (2.12f + .74f * rise);
                    var weave = .075f * strand * Sin(3f * PI * t - elapsed * 5f);
                    Path[i] = new Vector3(side * (radius + weave) * Cos(arc), 1.15f * Sin(arc) + .12f);
                }
                Stroke(41, .15f, Gold, .17f * brightness, 1f);
                Stroke(41, strand > 0 ? .045f : .026f, strand > 0 ? White : Gold, brightness, 1f);
                if (strand > 0) Glint(Path[20], Vector3.right, Vector3.up, .15f, Gold, brightness);
            }
        }
    }

    internal void Clear() {
        if (Lease == default && !_breaking) return;
        Lease = default;
        _breaking = false;
        DisposeMesh();
    }
}
