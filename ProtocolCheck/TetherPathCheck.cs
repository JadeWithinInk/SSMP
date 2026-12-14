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
        Console.WriteLine("Tether paths passed: reach, direct travel, ledge, blocked legs, forbidden areas and stale paths.");
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
