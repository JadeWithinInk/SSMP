using System;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal static class BraceTiming {
    private const float LiftSeconds = 51f / 60f;

    internal static bool Rising(float elapsed, int frames, float fps) =>
        elapsed >= 0f && elapsed < MathF.Max(LiftSeconds, frames / fps);

    internal static int Frame(float elapsed, int frames, float fps) =>
        System.Math.Clamp((int) (elapsed * fps), 0, frames - 1);
}

internal readonly record struct BraceImpact(string Token, float Issued) {
    internal bool Matches(string current, float now) =>
        Token is { Length: 32 } && Token == current && now - Issued is >= 0f and < .7f;

    internal void WriteTo(CoopSaveUpdate vitals) {
        vitals.StateName = Token;
        vitals.Values.Add(Issued);
    }

    internal static BraceImpact? Read(CoopSaveUpdate vitals) =>
        vitals.Kind == CoopSaveUpdateKind.TeammateVitals && vitals.Amounts is [> 0, _, _, _, _] &&
        vitals.Values is [var at] && at >= 0f && float.IsFinite(at) && Guid.TryParseExact(vitals.StateName, "N", out _)
            ? new BraceImpact(vitals.StateName, at) : null;
}
