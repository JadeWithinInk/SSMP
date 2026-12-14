using System;
using System.Collections.Generic;

namespace SSMP.Game.Client.Save;

internal readonly record struct SilkSignal(string? Token, string? Echo, bool Paid) {
    internal const ushort Offer = 30;
    internal const ushort Live = 31;

    internal static SilkSignal Decode(ushort mode, string token, string echo) {
        if (mode is not (Offer or Live) || !Valid(token) || token == echo ||
            (mode == Live || echo.Length != 0) && !Valid(echo)) return default;
        return new(token, echo, mode == Live);
    }

    private static bool Valid(string value) =>
        Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty && value == id.ToString("N");

    internal bool Leader => Paid && string.CompareOrdinal(Token, Echo) < 0;
    internal int Pair => Paid ? Guid.ParseExact(Leader ? Token! : Echo!, "N").GetHashCode() : 0;
}

internal readonly record struct SeenSilk(ushort Peer, int Pair) {
    internal static SeenSilk Decode(IReadOnlyList<int> fields) =>
        fields is [SilkSignal.Live, >= 0 and < ushort.MaxValue, var pair] ? new((ushort) fields[1], pair) : default;

    internal bool Matches(ushort id, SeenSilk other) =>
        this != default && other != default && Peer != id && other.Peer == id && Pair == other.Pair;
}

internal sealed class CrossSilk {
    internal const float Reach = 19.2f;
    internal const float Lease = .75f;
    internal const float Pulse = .15f;
    private float _expires;
    private float _nextCost;
    internal ushort? Peer { get; private set; }
    internal SilkSignal Signal { get; private set; }
    internal bool Joined { get; private set; }

    internal void Offer(ushort peer, float now) {
        if (Peer != null) return;
        Peer = peer;
        Signal = new(Guid.NewGuid().ToString("N"), "", false);
        _expires = now + 2f;
    }

    internal bool Advance(ushort peer, SilkSignal other, float now, float gameTime, Func<bool> pay) {
        if (peer != Peer || now >= _expires) return false;
        if (other == default) return Signal.Echo == "";
        if (other.Token == Signal.Token || Signal.Echo != "" && other.Token != Signal.Echo ||
            other.Echo != "" && other.Echo != Signal.Token) return false;
        Signal = Signal with { Echo = other.Token };
        if (other.Echo == "") return !Signal.Paid;
        if (Joined && !other.Paid) return false;
        if (!Signal.Paid || gameTime >= _nextCost) {
            if (!pay()) return false;
            _nextCost = gameTime + 1f;
            Signal = Signal with { Paid = true };
        }
        Joined = other.Paid;
        if (Joined) _expires = now + Lease;
        return true;
    }

    internal void Clear() {
        Peer = null;
        Signal = default;
        Joined = false;
    }
}

internal sealed class SilkContacts {
    private HashSet<int> _inside = [];
    private HashSet<int> _touching = [];
    private readonly Dictionary<int, float> _next = [];

    internal bool Enter(int id, float now) {
        if (!_touching.Add(id) || _inside.Contains(id) || _next.TryGetValue(id, out var at) && now < at) return false;
        _next[id] = now + .65f;
        return true;
    }

    internal void EndFrame() {
        (_inside, _touching) = (_touching, _inside);
        _touching.Clear();
    }

    internal void Clear() {
        _inside.Clear();
        _touching.Clear();
        _next.Clear();
    }
}
