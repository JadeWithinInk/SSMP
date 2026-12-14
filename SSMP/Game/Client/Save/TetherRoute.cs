using System;
using System.Collections.Generic;
using System.Numerics;

namespace SSMP.Game.Client.Save;

internal enum TetherClearance {
    Clear,
    Terrain,
    Forbidden
}

internal static class TetherRoute {
    private const float MaxLength = 15f;
    private const float LandingGap = 2.1f;

    internal static bool InReach(Vector2 from, Vector2 anchor) =>
        Vector2.DistanceSquared(from, anchor) <= TetherSession.Reach * TetherSession.Reach;

    internal static bool TryApproach(Vector2 from, Vector2 anchor, Func<Vector2, Vector2, TetherClearance> sweep,
        Func<Vector2, bool> supported, List<Vector2> path) {
        if (!TryPlan(from, anchor, sweep, path)) return false;
        var end = path[^1];
        var delta = from.X - anchor.X;
        var gap = MathF.Min(LandingGap, MathF.Abs(delta) * .5f);
        for (; gap >= .55f; gap -= .3f) {
            var beside = end + new Vector2(delta < 0f ? -gap : gap, 0f);
            if (!supported(beside) || sweep(beside, end) != TetherClearance.Clear) continue;
            if (path.Count == 1) {
                if (sweep(from, beside) != TetherClearance.Clear) continue;
            } else {
                var over = new Vector2(beside.X, path[1].Y);
                if (sweep(path[0], over) != TetherClearance.Clear ||
                    sweep(over, beside) != TetherClearance.Clear) continue;
                path[1] = over;
            }
            path[^1] = beside;
            return true;
        }
        if (supported(end)) return true;
        path.Clear();
        return false;
    }

    internal static bool TryPlan(Vector2 from, Vector2 anchor,
        Func<Vector2, Vector2, TetherClearance> sweep, List<Vector2> path) {
        path.Clear();
        if (!InReach(from, anchor)) return false;
        var end = anchor + new Vector2(0f, .08f);
        var direct = sweep(from, end);
        if (direct == TetherClearance.Clear) {
            path.Add(end);
            return true;
        }
        if (direct != TetherClearance.Terrain || anchor.Y - from.Y < .45f ||
            MathF.Abs(anchor.X - from.X) < .1f) return false;

        var over = end + new Vector2(0f, .25f);
        var rise = new Vector2(from.X, over.Y);
        var length = rise.Y - from.Y + MathF.Abs(over.X - rise.X) + over.Y - end.Y;
        if (length > MaxLength || sweep(from, rise) != TetherClearance.Clear ||
            sweep(rise, over) != TetherClearance.Clear || sweep(over, end) != TetherClearance.Clear) return false;

        path.Add(rise);
        path.Add(over);
        path.Add(end);
        return true;
    }
}
