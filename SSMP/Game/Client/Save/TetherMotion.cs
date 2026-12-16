using System;

namespace SSMP.Game.Client.Save;

internal readonly record struct TetherCue(string Clip, float Seconds);

internal static class TetherMotion {
    internal const float Fps = 60f;
    internal const float Throw = 4f;
    internal const float Hit = 12f;
    internal const float Launch = 15f;
    internal const float Windup = Launch / Fps;
    internal const float Retract = 5f;
    internal const float Recovery = 11f;

    internal static float CastFrame(float seconds, bool confirmed) =>
        MathF.Min((confirmed ? Launch : Hit) - 1f, seconds * Fps);

    internal static float Flight(float frame) => System.Math.Clamp((frame - Throw) / (Hit - Throw), 0f, 1f);
    internal static float PullFrame(float seconds) => Launch + seconds * Fps;

    internal static TetherCue? Upper(float frame, float release) {
        if (release >= Recovery) return null;
        if (release >= Retract) return new("Harpoon Catch", (release - Retract) / Fps);
        return frame < Throw
            ? new("Harpoon Antic", frame * 2f / Fps)
            : new("Harpoon Throw", (frame - Throw) / Fps);
    }

    internal static TetherCue? Lower(float frame, float release) =>
        frame < Launch || release >= 0f ? null : new("Harpoon Dash", (frame - Launch) / Fps);
}
