using System;

namespace SSMP.Game.Client.Save;

internal readonly record struct TetherCue(string Clip, float Seconds);

internal static class TetherMotion {
    internal const float Fps = 60f;
    internal const float Throw = 4f;
    internal const float Hit = 13f;
    internal const float Launch = 21f;
    internal const float Windup = Launch / Fps;
    internal const float Retract = 6f;
    internal const float Recovery = 10f;

    internal static float CastFrame(float seconds, bool confirmed) =>
        MathF.Min((confirmed ? Launch : Hit) - 1f, seconds * Fps);

    internal static float Flight(float frame) {
        var t = System.Math.Clamp((frame - Throw) / (Hit - Throw), 0f, 1f);
        return 1f - (1f - t) * (1f - .45f * t);
    }

    private static float Ease(float f) {
        f = System.Math.Clamp(f, 0f, 1f);
        return f * f * (3f - 2f * f);
    }

    internal static float PullSpeed(float age, float remaining) =>
        (6.4f + 16.4f * Ease(age / .19f)) * (.35f + .65f * Ease(remaining / 2.8f));

    internal static float Arrival(float remaining, bool grab) =>
        Ease(1f - remaining / (grab ? 3.2f : 2.25f));

    internal static float PullFrame(float seconds) => Launch + seconds * Fps;

    internal static TetherCue? Upper(float frame, float release, float arrival = 0f) {
        if (release >= Recovery) return null;
        if (arrival > .18f) return new("Harpoon Catch", (arrival - .18f) * .105f + MathF.Max(0f, release) / Fps);
        if (release >= Retract) return new("Harpoon Catch", (release - Retract) / Fps);
        return frame < Throw
            ? new("Harpoon Antic", frame * 2f / Fps)
            : new("Harpoon Throw", (frame - Throw) / Fps);
    }

    internal static TetherCue? Lower(float frame, float release, float arrival = 0f) {
        if (frame < Launch || release >= 0f) return null;
        return arrival > .48f ? new("Fall", (arrival - .48f) * .24f) : new("Harpoon Dash", (frame - Launch) / Fps);
    }
}
