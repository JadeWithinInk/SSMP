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
    internal const float PathGrace = .2f;
    internal const float PulseTimeout = 1f;
    private float _offerUntil;
    private float _nextCost;
    private float? _blockedSince;
    private bool _cancelReady;
    internal ushort? Peer { get; private set; }
    internal SilkSignal Signal { get; private set; }
    internal bool Joined { get; private set; }
    internal bool Suspended { get; private set; }
    internal string StopReason { get; private set; } = "";

    internal string? GuardLink(ushort peer) =>
        Joined && Peer == peer ? (Signal.Leader ? Signal.Token : Signal.Echo) : null;

    internal void Offer(ushort peer, float now) {
        if (Peer != null) return;
        Peer = peer;
        Signal = new(Guid.NewGuid().ToString("N"), "", false);
        _offerUntil = now + 2f;
        _cancelReady = false;
    }

    internal bool CutPressed(bool acceptsInput, bool held, bool pressed) {
        if (!acceptsInput || !held) {
            _cancelReady = acceptsInput;
            return false;
        }
        return _cancelReady && pressed;
    }

    private bool Stop(string reason) {
        StopReason = reason;
        return false;
    }

    internal bool Advance(ushort peer, SilkSignal other, float now, float gameTime, Func<bool> pay) =>
        Advance(peer, other, now, gameTime, pay, true, 0f);

    internal bool Advance(ushort peer, SilkSignal other, float now, float gameTime, Func<bool> pay,
        bool clearPath, float sampleAge) {
        StopReason = "";
        if (peer != Peer) {
            return Stop("partner changed");
        }
        if (!Joined && now >= _offerUntil) {
            return Stop("offer expired");
        }
        if (Joined && sampleAge is not (>= 0f and < PulseTimeout)) {
            return Stop("heartbeat expired");
        }
        if (!Joined && sampleAge is not (>= 0f and < Lease)) {
            other = default;
        }
        if (clearPath) {
            _blockedSince = null;
        } else {
            _blockedSince ??= now;
            if (!Joined || now >= _blockedSince.Value + PathGrace) {
                return Stop("path blocked");
            }
        }
        if (other == default) {
            return Signal.Echo == "" || Stop("partner ended");
        }
        if (other.Token == Signal.Token || Signal.Echo != "" && other.Token != Signal.Echo ||
            other.Echo != "" && other.Echo != Signal.Token) {
            return Stop("link changed");
        }
        Signal = Signal with { Echo = other.Token };
        if (other.Echo == "") {
            return !Signal.Paid || Stop("partner reset");
        }
        if (Joined && !other.Paid) {
            return Stop("partner reset");
        }
        if (!Signal.Paid || gameTime >= _nextCost) {
            if (!pay()) {
                return Stop("silk depleted");
            }
            _nextCost = gameTime + 1f;
            Signal = Signal with { Paid = true };
        }
        Joined = other.Paid;
        Suspended = Joined && (!clearPath || sampleAge >= Lease);
        return true;
    }

    internal void Clear() {
        Peer = null;
        Signal = default;
        Joined = false;
        Suspended = false;
        StopReason = "";
        _blockedSince = null;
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
