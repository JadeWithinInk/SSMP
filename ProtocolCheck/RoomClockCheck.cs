extern alias production;

using RoomClockPhase = production::SSMP.Game.Client.Save.RoomClockPhase;

namespace ProtocolCheck;

internal static class RoomClockCheck {
    private const float Tolerance = 0.05f;

    public static void Run() {
        Check(MathF.Abs(RoomClockPhase.Behind(2.5f, 0.1f, 2.6f, float.PositiveInfinity) + 0.2f) < 0.001f &&
              MathF.Abs(RoomClockPhase.Behind(0.1f, 2.5f, 2.6f, float.PositiveInfinity) - 0.2f) < 0.001f &&
              MathF.Abs(RoomClockPhase.Behind(3f, 0f, 4f, float.PositiveInfinity) + 1f) < 0.001f,
            "A curve goes the shorter way round.");
        Check(MathF.Abs(RoomClockPhase.Behind(1.2f, 0.2f, 2.6f, RoomClockPhase.MostTickerRush) + 1.6f) < 0.001f,
            "A flame vent far behind must wait for the next round.");

        var apart = Vents(2.6f, 1.1f, aligned: false);
        Check(Gap(apart) > 0.5f, "The bursts must be apart without the scene host's word, as in the logs.");
        foreach (var duration in new[] { 1.8f, 2.6f }) {
            for (var ahead = 0f; ahead < duration; ahead += 0.13f) {
                var ticks = Vents(duration, ahead, aligned: true);
                Check(Gap(ticks) < 0.1f, $"Vents of {duration} s stay apart when {ahead:F2} s ahead.");
                var rounds = ticks.Guest.Zip(ticks.Guest.Skip(1), (one, next) => next - one).ToList();
                Check(rounds.All(round => round > duration - RoomClockPhase.MostTickerRush - 0.05f &&
                                          round < duration * 2f + 0.05f),
                    $"A vent of {duration} s burst too soon or skipped rounds when {ahead:F2} s ahead.");
            }
        }

        Console.WriteLine("Room clocks passed: shorter way round, flame vents aligned without early bursts.");
    }

    private static (List<float> Host, List<float> Guest) Vents(float duration, float ahead, bool aligned) {
        const float latency = 0.05f;
        const float frame = 1f / 120f;
        List<float> hostTicks = [], guestTicks = [];
        float host = 0f, guest = ahead, left = 0f, told = 0f, arrives = float.PositiveInfinity;
        for (var index = 0; index < 120 * 20; index++) {
            var now = index * frame;
            if (index % 240 == 0) (told, arrives) = (host, now + latency);
            Update(ref host, hostTicks, now);
            Update(ref guest, guestTicks, now);
            if (!aligned) continue;

            if (now >= arrives) {
                arrives = float.PositiveInfinity;
                left = RoomClockPhase.Behind(told + latency, guest, duration, RoomClockPhase.MostTickerRush);
                if (MathF.Abs(left) < Tolerance) left = 0f;
            }
            var step = RoomClockPhase.Step(left, frame);
            guest += step;
            left -= step;
        }
        return (hostTicks, guestTicks);

        void Update(ref float elapsed, List<float> ticks, float now) {
            if (elapsed > duration) {
                elapsed %= duration;
                ticks.Add(now);
            }
            elapsed += frame;
        }
    }

    private static float Gap((List<float> Host, List<float> Guest) ticks) =>
        ticks.Guest.Where(tick => tick is > 10f and < 17f)
            .Max(tick => ticks.Host.Min(other => MathF.Abs(other - tick)));

    private static void Check(bool passes, string message) {
        if (!passes) throw new InvalidOperationException(message);
    }
}
