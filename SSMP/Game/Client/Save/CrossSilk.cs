using System;
using System.Collections.Generic;

namespace SSMP.Game.Client.Save;

internal readonly record struct SilkSignal(string? Token, string? Echo) {
    internal const ushort Offer = 30;
    internal const ushort Live = 31;

    internal static SilkSignal Decode(ushort mode, string token, string echo) {
        if (mode is not (Offer or Live) || !Valid(token) || token == echo ||
            (mode == Live ? !Valid(echo) : echo.Length != 0)) return default;
        return new(token, echo);
    }

    private static bool Valid(string value) =>
        Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty && value == id.ToString("N");

    internal bool IsOffer => Token != null && Echo == "";
    internal bool IsLive => Echo is { Length: > 0 };
    internal bool Leader => IsLive && string.CompareOrdinal(Token, Echo) < 0;
    internal int Pair => IsLive ? Guid.ParseExact(Leader ? Token! : Echo!, "N").GetHashCode() : 0;
}

internal readonly record struct SeenSilk(ushort Peer, int Pair) {
    internal static readonly SeenSilk Pending = new(ushort.MaxValue, 0);

    internal static SeenSilk Decode(IReadOnlyList<int> fields) => fields switch {
        [SilkSignal.Offer] => Pending,
        [SilkSignal.Live, >= 0 and < ushort.MaxValue, var pair] => new((ushort) fields[1], pair),
        _ => default
    };

    internal bool Matches(ushort id, SeenSilk other) =>
        this != default && other != default && this != Pending && other != Pending &&
        Peer != id && other.Peer == id && Pair == other.Pair;
}

internal struct SilkTarget {
    internal ushort? Peer { get; private set; }
    private float _distance;

    internal void Consider(ushort id, float distanceSquared) {
        if (!float.IsFinite(distanceSquared) || distanceSquared < 0f ||
            Peer is { } current && (distanceSquared > _distance || distanceSquared == _distance && id >= current)) return;
        Peer = id;
        _distance = distanceSquared;
    }
}

internal sealed class CrossSilk {
    internal const float Lease = .75f;
    internal const float Pulse = .15f;
    private bool _cancelReady;
    internal ushort? Peer { get; private set; }
    internal SilkSignal Signal { get; private set; }
    internal bool Joined { get; private set; }
    internal bool Suspended { get; private set; }

    internal string? GuardLink(ushort peer) =>
        Joined && Peer == peer ? (Signal.Leader ? Signal.Token : Signal.Echo) : null;

    internal void Offer(ushort peer) {
        if (Peer != null) return;
        Peer = peer;
        Signal = new(Guid.NewGuid().ToString("N"), "");
        _cancelReady = false;
    }

    internal bool CutPressed(bool acceptsInput, bool held, bool pressed) {
        if (!acceptsInput || !held) {
            _cancelReady = acceptsInput;
            return false;
        }
        return _cancelReady && pressed;
    }

    internal bool Advance(ushort peer, SilkSignal other, float sampleAge) {
        if (!float.IsFinite(sampleAge) || sampleAge < 0f) return false;
        if (Peer == null) {
            if (!other.IsOffer || sampleAge >= Lease) return false;
            Offer(peer);
        }
        if (peer != Peer) return false;
        if (other == default) return Signal.IsOffer;
        if (other.Token == Signal.Token || Signal.IsLive && other.Token != Signal.Echo ||
            other.IsLive && other.Echo != Signal.Token || Joined && !other.IsLive) return false;
        Suspended = sampleAge >= Lease;
        if (Suspended) return true;
        Signal = Signal with { Echo = other.Token };
        Joined = other.IsLive;
        return true;
    }

    internal void Clear() {
        Peer = null;
        Signal = default;
        Joined = false;
        Suspended = false;
    }
}

internal sealed class SilkContacts {
    private HashSet<int> _inside = [];
    private HashSet<int> _touching = [];
    private readonly Dictionary<int, float> _next = [];

    internal bool Enter(int id, float now, bool web = false) {
        if (!_touching.Add(id) || web || _inside.Contains(id) || _next.TryGetValue(id, out var at) && now < at)
            return false;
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

internal sealed class WebContacts {
    private readonly Dictionary<int, float> _next = [];

    internal bool Enter(int id, float now) {
        if (_next.TryGetValue(id, out var at) && now < at) return false;
        _next[id] = now + .4f;
        return true;
    }
}
