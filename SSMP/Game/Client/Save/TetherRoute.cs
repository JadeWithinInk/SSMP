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

    internal static bool InReach(Vector2 from, Vector2 anchor) =>
        Vector2.DistanceSquared(from, anchor) <= TetherSession.Reach * TetherSession.Reach;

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
