extern alias production;

using System.Numerics;
using production::SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class TetherPathCheck {
    internal static void Run() {
        var start = Vector2.Zero;
        var high = new Vector2(4f, 5f);
        var path = new List<Vector2>();

        static TetherClearance Platform(Vector2 a, Vector2 b) =>
            a.X < 2f && b.X >= 2f && a.Y + (b.Y - a.Y) * (2f - a.X) / (b.X - a.X) < 5f
                ? TetherClearance.Terrain : TetherClearance.Clear;

        Require(TetherRoute.TryPlan(start, high, Platform, path) && path.Count == 3 &&
            path[0].X == start.X && path[0].Y > high.Y && path[1].Y == path[0].Y &&
            path[1].X == high.X && path[2].X == high.X && path[2].Y > high.Y && path[2].Y < path[1].Y,
            "The follower must rise on their own side of the ledge, clear its lip, and settle above the anchor.");

        foreach (var blocked in new[] { 1, 2, 3 }) {
            var calls = 0;
            TetherClearance BlockStep(Vector2 a, Vector2 b) =>
                calls++ == blocked ? TetherClearance.Forbidden : Platform(a, b);
            Require(!TetherRoute.TryPlan(start, high, BlockStep, path) && path.Count == 0 && calls == blocked + 1,
                "A ceiling, gate or blocked landing must reject the entire path.");
        }

        var checks = 0;
        TetherClearance Gate(Vector2 _, Vector2 __) {
            checks++;
            return TetherClearance.Forbidden;
        }
        Require(!TetherRoute.TryPlan(start, high, Gate, path) && checks == 1,
            "A forbidden area must never trigger a detour.");
        Require(!TetherRoute.TryPlan(start, new Vector2(4f, 0f), Platform, path) && path.Count == 0,
            "A wall on the same level must not trigger an upward detour.");
        Require(TetherRoute.TryPlan(start, new Vector2(1f, 0f), Platform, path) && path.Count == 1 &&
            path[0].X == 1f && path[0].Y > 0f, "An unobstructed teammate needs only one waypoint.");

        foreach (var invalid in new[] { new Vector2(6.1f, 8f), new Vector2(float.NaN, 0f), new Vector2(0f, float.PositiveInfinity) }) {
            Require(!TetherRoute.TryPlan(start, invalid, Gate, path) && path.Count == 0 && checks == 1,
                "Bad coordinates must clear old waypoints and fail before any physics query.");
        }
        Require(TetherRoute.TryPlan(start, new Vector2(6f, 8f), Platform, path), "The reach boundary must be inclusive.");
        CheckLanding(path);
        CheckPull(path);
        Console.WriteLine("Tether paths passed: reach, ledges, barriers, stale paths, spacing and narrow landings.");
    }

    private static void CheckLanding(List<Vector2> path) {
        static TetherClearance Clear(Vector2 _, Vector2 __) => TetherClearance.Clear;
        static TetherClearance Ledge(Vector2 a, Vector2 b) =>
            a.Y < 7f && MathF.Abs(a.X - b.X) > .1f ? TetherClearance.Terrain : TetherClearance.Clear;
        var high = new Vector2(200f, 7.56f);
        foreach (var side in new[] { -1f, 1f }) {
            var from = new Vector2(high.X + 8f * side, 5.57f);
            var expected = high + new Vector2(1.2f * side, .08f);
            Require(TetherRoute.TryApproach(from, high, Ledge, _ => true, path) && path.Count == 3 &&
                Vector2.Distance(path[^1], expected) < .001f && path[1].X == path[2].X && path[0].X == from.X,
                "The final rise and landing must stay on the approaching player's side of the anchor.");
            Require(TetherRoute.TryApproach(from, high, Ledge, p => MathF.Abs(p.X - high.X) <= 1f, path) &&
                (path[^1].X - high.X) * side is > .55f and <= 1f,
                "A narrow ledge must draw the landing inward without putting it across the anchor.");
            Require(TetherRoute.TryApproach(from, high, Ledge, p => p.X == high.X, path) && path[^1].X == high.X,
                "The original safe landing must still work when only one player fits.");
            Require(!TetherRoute.TryApproach(from, high, Ledge, _ => false, path) && path.Count == 0,
                "An unsupported ledge must leave no path.");
        }

        var flat = new Vector2(8f, 0f);
        Require(TetherRoute.TryApproach(Vector2.Zero, flat, Clear, _ => true, path) &&
            path.Count == 1 && MathF.Abs(path[0].X - 6.8f) < .001f, "Flat ground lost its direct route.");
        Require(TetherRoute.TryApproach(Vector2.Zero, Vector2.UnitX, Clear, _ => true, path) &&
            path[0].X > 0f, "A nearby teammate pulled the player backwards.");
        Require(TetherRoute.TryApproach(Vector2.Zero, Vector2.UnitY, Clear, _ => true, path) && path[0].X == 0f,
            "A vertical pull must not introduce a sideways move.");
        Require(!TetherRoute.TryApproach(Vector2.Zero, new Vector2(11f, 0f), Clear, _ => true, path) &&
            path.Count == 0, "The shorter landing must not extend invitation reach.");
        Require(!TetherRoute.TryApproach(Vector2.Zero, flat,
            (_, b) => b.X > 7f ? TetherClearance.Forbidden : TetherClearance.Clear, _ => true, path) &&
            path.Count == 0, "A shorter landing let the tether target someone behind a gate.");
        Require(TetherRoute.TryApproach(Vector2.Zero, flat,
            (a, b) => a == Vector2.Zero && b.X < 7f ? TetherClearance.Forbidden : TetherClearance.Clear,
            _ => true, path) && path[0].X >= 7f, "The shorter route must also pass collision checks.");
    }

    private static void CheckPull(List<Vector2> path) {
        static TetherClearance Clear(Vector2 _, Vector2 __) => TetherClearance.Clear;
        static TetherClearance Ceiling(Vector2 a, Vector2 b) =>
            MathF.Max(a.Y, b.Y) > .1f ? TetherClearance.Terrain : TetherClearance.Clear;
        static TetherClearance Hazard(Vector2 a, Vector2 b) =>
            b.X > 3f && b.Y > .12f ? TetherClearance.Forbidden : TetherClearance.Clear;

        var start = Vector2.Zero;
        var flat = new Vector2(8f, 0f);
        Require(TetherRoute.TryPull(start, flat, Clear, _ => true, path, false) && path.Count == 21 &&
            path.Max(p => p.Y) is > .95f and < 1.1f && MathF.Abs(path[^1].X - 6.28f) < .001f,
            "A flat pull should arc gently and land beside the thrower.");
        Require(TetherRoute.TryPull(start, flat, Clear, _ => true, path, true) &&
            MathF.Abs(path[^1].X - 6.8f) < .001f, "An automatic catch lost its close approach.");
        Require(TetherRoute.TryPull(start, flat, Ceiling, _ => true, path, false) && path.Count == 1 &&
            path[0] == new Vector2(6.8f, .08f), "A low ceiling lost the original safe landing.");
        Require(TetherRoute.TryPull(start, flat, Hazard, _ => true, path, true) && path.Count == 1 &&
            path[0].Y == .08f, "A failed arc left waypoints inside a hazard.");
        Require(!TetherRoute.TryPull(start, flat, (_, _) => TetherClearance.Forbidden, _ => true, path, false) &&
            path.Count == 0, "An arc bypassed a forbidden direct path.");
        Require(TetherRoute.TryPull(start, flat, Clear, p => p.X > 6.6f, path, false) &&
            path[^1].X > 6.6f, "The wider landing moved onto unsupported ground.");

        foreach (var side in new[] { -1f, 1f }) {
            var high = new Vector2(side * 8f, 2f);
            TetherClearance Lip(Vector2 a, Vector2 b) =>
                a.X * side < 4f && b.X * side >= 4f && a.Y < 2f ? TetherClearance.Terrain : TetherClearance.Clear;
            Require(TetherRoute.TryPull(start, high, Lip, _ => true, path, false) && path.Count == 22 &&
                path.Max(p => p.Y) > 3f && Vector2.Distance(path[^1], new Vector2(side * 6.28f, 2.08f)) < .001f,
                "The high arc must clear the lip and stay on the original side of the thrower.");
        }
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
