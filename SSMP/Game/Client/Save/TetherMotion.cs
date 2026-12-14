using System;

namespace SSMP.Game.Client.Save;

internal readonly record struct TetherCue(string Clip, float Seconds);

internal static class TetherMotion {
    internal const float Fps = 60f;
    internal const float Offer = 20f;
    internal const float Reach = 76f;
    internal const float Join = 101f;
    internal const float Launch = 117f;
    internal const float Windup = (Launch - Reach) / Fps;
    internal const float Recovery = 26f;

    internal static float OfferFrame(float seconds) => MathF.Min(Reach - 1f, Offer + seconds * Fps);
    internal static float CatchFrame(float seconds) => MathF.Min(Launch - 1f, Reach + seconds * Fps);
    internal static float PullFrame(float seconds) => Launch + seconds * Fps;

    internal static TetherCue? Upper(float frame, float release) {
        if (release >= Recovery) return null;
        if (release >= 4f) return new("Hop Land", (release - 4f) / Fps);
        return frame switch {
            < 31f => new("LookDown", (frame - Offer) / Fps),
            < 46f => new("Harpoon Antic", (frame - 31f) / Fps),
            < 108f => new("Harpoon Throw", (frame - 46f) / Fps),
            < 119f => new("Harpoon Antic", (frame - 108f) / Fps),
            < 135f => new("NeedleThrow AnticG", (frame - 119f) / Fps),
            _ => new("NeedleThrow Catch", (frame - 135f) / Fps)
        };
    }

    internal static TetherCue? Lower(float frame, float release) {
        if (frame < 31f || release >= 0f) return null;
        return frame switch {
            < Reach => new("Look Up Half", (frame - 31f) / Fps),
            < 90f => new("NeedleThrow AnticG", (frame - Reach) / Fps),
            < Join => new("NeedleThrow Throwing", (frame - 90f) / Fps),
            < Launch => new("Super Jump Jump Antic", (frame - Join) / Fps),
            < 128f => new("Super Jump Loop", (frame - Launch) / Fps),
            _ => new("Harpoon Dash", (frame - 128f) / Fps)
        };
    }
}
