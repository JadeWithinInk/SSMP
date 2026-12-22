namespace SSMP.Game.Client.Save;

/// <summary>
/// How far apart two clocks that go round are, and how one is brought to the other (see CoopSave.RoomClocks).
/// </summary>
internal static class RoomClockPhase {
    /// <summary>
    /// The most that a ticker is sped up by, in seconds. One that is further behind waits for the next round instead:
    /// sped up more, a flame vent would cut its flame short and burst without its warning.
    /// </summary>
    public const float MostTickerRush = 0.5f;

    /// <summary>
    /// How far a clock has to go on to be where the told one is, or back, below zero, if it waits for it instead.
    /// </summary>
    public static float Behind(float told, float here, float duration, float mostRush) {
        var behind = (told - here) % duration;
        if (behind < 0f) behind += duration;
        return behind <= System.Math.Min(duration / 2f, mostRush) ? behind : behind - duration;
    }

    /// <summary>
    /// How far a clock is moved in a frame in which it goes on by <paramref name="most"/> by itself: it goes at most
    /// twice as fast, or stands still.
    /// </summary>
    public static float Step(float left, float most) => System.Math.Max(-most, System.Math.Min(most, left));
}
