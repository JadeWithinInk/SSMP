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
    private const float LandingGap = 1.2f;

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

    internal static bool TryPull(Vector2 from, Vector2 anchor, Func<Vector2, Vector2, TetherClearance> sweep,
        Func<Vector2, bool> supported, List<Vector2> path, bool grab) {
        if (!TryApproach(from, anchor, sweep, supported, path)) return false;
        var end = path[^1];
        var gap = from.X - anchor.X;
        if (!grab && MathF.Abs(gap) > 3.8f) {
            var apart = new Vector2(anchor.X + MathF.Sign(gap) * 1.72f, end.Y);
            if (supported(apart) && sweep(apart, end) == TetherClearance.Clear) end = apart;
        }

        var delta = end - from;
        var distance = delta.Length();
        if (distance < 1.6f || MathF.Abs(delta.X) < 1.1f) return true;
        var count = System.Math.Clamp((int) MathF.Ceiling(distance / .31f), 9, 36);
        var rise = System.Math.Clamp((delta.Y - .25f) / 2.25f, 0f, 1f);
        var lift = System.Math.Clamp(distance * .154f, .29f, 1.34f) + rise * .76f;
        var original = path.Count;
        for (var pass = 0; pass < 4; pass++) {
            var previous = from;
            var length = 0f;
            for (var i = 1; i <= count; i++) {
                var t = (float) i / count;
                var along = t + (t * (.41f + .59f * t) - t) * rise;
                var up = t + (1f - MathF.Pow(1f - t, 3f) - t) * rise;
                var height = lift * MathF.Sin(t * MathF.PI) * (1f + rise * (.36f - .64f * t));
                var point = i == count ? end : from + new Vector2(delta.X * along, delta.Y * up + height);
                length += Vector2.Distance(previous, point);
                if (length > MaxLength || sweep(previous, point) != TetherClearance.Clear) break;
                path.Add(point);
                previous = point;
            }
            if (path.Count == original + count) {
                path.RemoveRange(0, original);
                return true;
            }
            path.RemoveRange(original, path.Count - original);
            lift *= .62f;
        }
        return true;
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
