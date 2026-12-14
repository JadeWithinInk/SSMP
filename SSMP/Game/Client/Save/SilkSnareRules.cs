using System;
using System.Collections.Generic;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal static class SilkSnareRules {
    internal const ushort Request = 1, Capture = 2, Cut = 3;
    internal const float Windup = .2f, Hold = 1.2f, Immunity = 3f, Finish = 1.55f;
    internal const float MaxDepth = 10f;

    internal static bool Route(ushort action, bool fromHost, bool toHost) => action switch {
        Request => !fromHost && toHost,
        Capture or Cut => fromHost && !toHost,
        _ => false
    };

    internal static bool CanBind(int before, int after, bool live, bool struck) =>
        struck && live && after > 0 && after < before;

    internal static float LandingTime(float distance) => Windup + MathF.Sqrt(distance / 18f);

    internal static bool Bound(float sinceLanding) => sinceLanding < Hold;

    internal static bool Immune(float sinceLanding) => sinceLanding < Hold + Immunity;

    internal static float Drop(float depth, float age) {
        var falling = MathF.Max(0f, age - Windup);
        var since = age - LandingTime(depth);
        var rebound = since is > 0f and < .2f ? .12f * MathF.Sin(since * MathF.PI * 5f) : 0f;
        return MathF.Min(depth, 18f * falling * falling) - rebound;
    }

    internal static bool Read(CoopSaveUpdate message, ulong check, string room, int visit, out Guid token) {
        token = default;
        if (message.Kind != CoopSaveUpdateKind.SilkSnare || check == 0 || check != message.Key ||
            room.Length == 0 || message.Scene != room || visit <= 0 || message.Amounts is not [var stamp, _] ||
            stamp != visit || message.Sequence == 0 || message.ObjectPath.Length is 0 or > 2048 ||
            !Guid.TryParseExact(message.PartnerKey, "N", out token) || token == Guid.Empty ||
            !float.IsFinite(message.PlayTime)) return false;
        var v = message.Values;
        if (message.Part == Cut) return v.Count == 0;
        if (message.Part is not (Capture or Request) || v.Count != 7) return false;
        foreach (var number in v)
            if (!float.IsFinite(number)) return false;
        var dx = v[2] - v[0];
        var dy = v[3] - v[1];
        var length = dx * dx + dy * dy;
        if (!(length >= 1f && length <= CrossSilk.Reach * CrossSilk.Reach)) return false;
        var depth = v[5] - v[6];
        return depth is > 0f and <= MaxDepth && NearLine(v, v[4], v[5], 3f);
    }

    internal static bool NearLine(IReadOnlyList<float> line, float x, float y, float radius) {
        var dx = line[2] - line[0];
        var dy = line[3] - line[1];
        var t = System.Math.Clamp(((x - line[0]) * dx + (y - line[1]) * dy) / (dx * dx + dy * dy), 0f, 1f);
        var a = x - line[0] - dx * t;
        var b = y - line[1] - dy * t;
        return a * a + b * b <= radius * radius;
    }
}

internal sealed class SilkSnareHistory {
    private readonly Dictionary<ushort, ulong> _latest = [];
    private readonly Dictionary<Guid, float> _spent = [];
    private readonly List<Guid> _expired = [];

    internal bool NewMessage(ushort sender, ulong number) {
        if (number <= _latest.GetValueOrDefault(sender)) return false;
        _latest[sender] = number;
        return true;
    }

    internal bool Spent(Guid token, float now) => _spent.TryGetValue(token, out var until) && until > now;

    internal bool IsSpentPair(int pair, float now) {
        foreach (var (id, until) in _spent)
            if (until > now && id.GetHashCode() == pair) return true;
        return false;
    }

    internal void Spend(Guid token, float now) {
        _expired.Clear();
        foreach (var (key, until) in _spent)
            if (until <= now) _expired.Add(key);
        foreach (var key in _expired) _spent.Remove(key);
        _spent[token] = now + 6f;
    }

    internal void Forget(ushort peer) => _latest.Remove(peer);

    internal void Clear() {
        _latest.Clear();
        _spent.Clear();
    }
}
