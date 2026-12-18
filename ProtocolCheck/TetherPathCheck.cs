extern alias production;

using System.Numerics;
using production::SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class TetherPathCheck {
    internal static void Run() {
        foreach (var end in new[] {
            new Vector2(120f, 90f), new Vector2(-4f, 5f), new Vector2(3f, -7f),
            new Vector2(0f, 14f), new Vector2(8f, 0f), new Vector2(.4f, 0f), Vector2.Zero
        }) {
            CheckLine(end);
        }

        var start = new Vector2(1f, 2f);
        var route = new TetherRoute(start, new Vector2(120f, 90f));
        Require(route.Step(start, 0f, .02f, out var next) == PullStep.Moving && next.X > start.X && next.Y > start.Y,
            "The pull must start toward the thrower, without rising first.");
        Require(route.Step(next, 300f, .02f, out _) == PullStep.Moving, "Elapsed time broke an advancing pull.");
        for (var i = 0; i < 10; ++i) {
            if (route.Step(next, 300f, .02f, out _) == PullStep.Blocked) break;
            Require(i < 9, "A solid wall kept the pull stuck.");
        }
        Require(new TetherRoute(start, new Vector2(float.NaN, 1f)).Step(start, 0f, .02f, out _) == PullStep.Blocked,
            "Invalid coordinates must never move the player.");
        Console.WriteLine("Tether paths passed: direct pulls across the room, close range and solid collisions.");
    }

    private static void CheckLine(Vector2 end) {
        var current = Vector2.Zero;
        var route = new TetherRoute(current, end);
        for (var i = 0; i < 1000; ++i) {
            var state = route.Step(current, i * .02f, .02f, out var next);
            if (state == PullStep.Arrived) {
                var gap = end.Y == 0f ? MathF.Min(1.2f, end.Length() * .5f) : 0f;
                Require(MathF.Abs(Vector2.Distance(current, end) - gap) <= .075f, "Unexpected release point.");
                return;
            }
            Require(state == PullStep.Moving && Vector2.Distance(next, end) < Vector2.Distance(current, end) &&
                Vector2.Distance(current, next) <= .461f, "A direct pull stalled or skipped a physics step.");
            var axis = Vector2.Normalize(end);
            Require(MathF.Abs(next.X * axis.Y - next.Y * axis.X) < .001f, "The pull arced or detoured.");
            current = next;
        }
        throw new InvalidOperationException("A long pull never arrived.");
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
