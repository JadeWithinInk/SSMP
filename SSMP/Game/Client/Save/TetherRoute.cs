using System;
using System.Numerics;

namespace SSMP.Game.Client.Save;

internal enum TetherClearance {
    Clear,
    Terrain,
    Forbidden
}

internal enum PullStep {
    Moving,
    Arrived,
    Blocked
}

internal struct TetherRoute {
    private readonly Vector2 _anchor;
    private readonly float _gap;
    private float _best;
    private float _attempted;

    internal TetherRoute(Vector2 from, Vector2 anchor) {
        _anchor = anchor;
        var distance = Vector2.Distance(from, anchor);
        _gap = MathF.Abs(from.Y - anchor.Y) < .1f ? MathF.Min(1.2f, distance * .5f) : 0f;
        _best = distance - _gap;
        _attempted = 0f;
    }

    internal float Remaining(Vector2 position) => Vector2.Distance(position, _anchor) - _gap;

    internal PullStep Step(Vector2 position, float age, float dt, out Vector2 next) {
        next = position;
        var remaining = Remaining(position);
        if (!float.IsFinite(remaining)) return PullStep.Blocked;
        if (remaining <= .075f) return PullStep.Arrived;
        if (_best - remaining >= .025f) {
            _best = remaining;
            _attempted = 0f;
        }
        if (_attempted >= 1f) return PullStep.Blocked;
        var travel = MathF.Min(remaining, MathF.Min(.46f, TetherMotion.PullSpeed(age, remaining) * dt));
        _attempted += travel;
        next += (_anchor - position) * (travel / (remaining + _gap));
        return PullStep.Moving;
    }
}
