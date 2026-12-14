using System;

namespace SSMP.Game.Client.Save;

internal struct SilkLinkTiming {
    private (ushort Peer, int Pair)? _key;
    private float _start;
    private float? _joined;
    private bool _sounded;

    internal SilkLinkPhase Sample(ushort peer, int pair, bool joined, float now) {
        if (_key != (peer, pair) || !joined && _joined.HasValue) {
            _key = (peer, pair);
            _start = now;
            _joined = null;
            _sounded = false;
        }
        if (joined) _joined ??= now;
        var age = _joined is { } at ? (now - at) * 60f : -1f;
        var chime = !_sounded && age is >= 8f and < 18f;
        if (age >= 8f) _sounded = true;
        return new SilkLinkPhase(now - _start, age, chime);
    }
}

internal readonly record struct SilkLinkPhase(float Elapsed, float Age, bool Chime) {
    private static float Ease(float x) {
        var t = System.Math.Clamp(x, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    internal bool Linked => Age >= 0f;
    internal float Growth => Ease(MathF.Max(Elapsed * 6f, Age / 9f));
    internal float Catch => Ease((Age + 1f) / 6f);
    internal float Join => Ease(Age / 9f);
    internal float Tension => Ease((Age - 7f) / 11f);
    internal float Warmth => Ease((Age - 3f) / 7f) * (1f - Ease((Age - 21f) / 18f));
    internal float Knot => Ease((Age - 6f) / 6f) * (1f - Ease((Age - 22f) / 15f));
    internal float Flash => Age < 6f ? 0f : MathF.Exp(-MathF.Abs(Age - 10f) * .21f);
    internal float Return => System.Math.Clamp((Age - 9f) / 19f, 0f, 1f);
    internal float Beam => .21f + .79f * Ease((Age - 3f) / 6f);
    internal float Recoil => Age < 8f ? 0f : MathF.Sin((Age - 8f) * .55f) * MathF.Exp(-(Age - 8f) * .13f);
}
