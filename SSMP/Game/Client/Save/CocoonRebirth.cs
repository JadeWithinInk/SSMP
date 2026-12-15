using System;
using System.Collections.Generic;

namespace SSMP.Game.Client.Save;

internal sealed class CocoonRebirth {
    internal const float Landing = .55f;
    internal const float Duration = 1.45f;
    private readonly Dictionary<ushort, (ulong Key, float X, float Y, float Until)> _seen = new();

    internal static bool Opened(bool spar, bool chase, bool automatic, int hits, int needed) =>
        !spar && !chase && !automatic && hits >= needed;

    internal void Observe(ushort id, ulong key) => _seen[id] = (key, 0, 0, -1);

    internal void Close(ushort id, float x, float y, float now) {
        if (_seen.TryGetValue(id, out var entry) && entry.Until < 0f && float.IsFinite(x) && float.IsFinite(y)) {
            _seen[id] = (entry.Key, x, y, now + 2f);
        }
    }

    internal bool Confirm(ushort id, ulong key, string scene, string here, float now, out (float X, float Y) point) {
        point = default;
        if (key == 0 || !_seen.TryGetValue(id, out var entry) || entry.Key != key) return false;
        _seen.Remove(id);
        if (string.IsNullOrEmpty(scene) || scene != here || now > entry.Until) return false;
        point = (entry.X, entry.Y);
        return true;
    }

    internal void Forget(ushort id) => _seen.Remove(id);
    internal void Clear() => _seen.Clear();

    internal static bool CanPose(string? current, float fromCocoonSquared, float movementSquared) =>
        current is "Idle" or "Idle Windy" or "Idle Hurt" or "Land" &&
        fromCocoonSquared <= 1.8f * 1.8f && movementSquared <= .12f * .12f;

    internal static (string Clip, float Seconds, float Height)? Pose(float age) {
        if (!(age >= 0f && age < Landing + .12f)) return null;
        if (age >= Landing) return ("Land", age - Landing, 0f);
        var t = age / Landing;
        var height = 1.14f * 4f * t * (1f - t);
        return age < .26f ? ("Airborne", age, height) : ("Fall", age - .26f, height);
    }
}
