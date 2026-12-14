extern alias production;

using production::SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class SilkLinkTimingCheck {
    internal static void Run() {
        var clock = new SilkLinkTiming();
        var first = clock.Sample(2, 0, false, 0f);
        Require(first.Growth == 0f && !first.Linked, "An invitation appeared fully extended.");
        var waiting = clock.Sample(2, 0, false, 1.75f);
        Require(waiting.Growth == 1f && !waiting.Linked && waiting.Catch == 0f &&
            waiting.Knot == 0f && waiting.Warmth == 0f && waiting.Flash == 0f && !waiting.Chime,
            "An unanswered offer showed a completed link.");
        var join = clock.Sample(2, 0, true, 1.8f);
        Require(join.Linked && join.Age == 0f && join.Growth == 1f && join.Knot == 0f,
            "Network delay advanced the knot before the handshake.");
        var gold = clock.Sample(2, 0, true, 2.05f);
        Require(gold.Join == 1f && gold.Knot == 1f && gold.Warmth == 1f && gold.Chime &&
            gold.Return is > 0f and < 1f, "The knot or light return disappeared.");
        var repeat = clock.Sample(2, 0, true, 2.05f);
        Require(!repeat.Chime && repeat.Age == gold.Age && repeat.Knot == gold.Knot,
            "A paused frame replayed the chime or progressed the animation.");
        var silver = clock.Sample(2, 0, true, 2.5f);
        Require(silver.Warmth == 0f && silver.Knot == 0f && silver.Beam == 1f &&
            silver.Tension == 1f && silver.Return == 1f && !silver.Chime,
            "The sustained line must settle to silver.");
        Require(!clock.Sample(2, 0, false, 2.6f).Linked && clock.Sample(3, 0, false, 2.7f).Growth == 0f,
            "The previous invitation followed another teammate.");
        foreach (var hz in new[] { 30, 60, 90, 144 }) {
            clock = default;
            var chimes = 0;
            for (var i = 0; i <= hz; i++) {
                var phase = clock.Sample(2, 38, true, i / (float) hz);
                if (phase.Chime) chimes++;
                if (i == hz) Require(phase.Knot == 0f && phase.Tension == 1f,
                    "Animation speed depended on the render frame rate.");
            }
            Require(chimes == 1, "Repeated link updates replayed the join sound.");
            Require(clock.Sample(2, 39, true, 1.1f).Age == 0f && clock.Sample(2, 39, true, 1.31f).Chime,
                "An observer missed a new pairing of the same players.");
            Require(!clock.Sample(2, 39, true, 1.4f).Chime && clock.Sample(4, 39, true, 1.5f).Age == 0f,
                "Pair state was shared across players.");
        }
        Console.WriteLine("Silk link FX passed: offer, confirmation, knot, light return, pause, observers and frame rates.");
    }

    private static void Require(bool valid, string message) {
        if (!valid) throw new InvalidOperationException(message);
    }
}
