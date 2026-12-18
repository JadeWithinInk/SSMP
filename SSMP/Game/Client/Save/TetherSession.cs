using System;
using System.Collections.Generic;
using System.Globalization;

namespace SSMP.Game.Client.Save;

internal enum TetherMode : ushort {
    Idle,
    Request = 3,
    Anchor,
    Pull,
    Offer
}

internal readonly record struct TetherSignal(TetherMode Mode, string? Offer, string? Request) {
    internal static bool IsAction(ushort mode) => mode is >= (ushort) TetherMode.Request and <= (ushort) TetherMode.Offer;

    internal static TetherSignal Decode(ushort mode, string offer, string request) {
        if (!IsAction(mode) || offer.Length != 32 || !Guid.TryParseExact(offer, "N", out var first) ||
            first == Guid.Empty) return default;
        return (TetherMode) mode switch {
            TetherMode.Offer when request.Length == 0 => new(TetherMode.Offer, offer, null),
            TetherMode.Request or TetherMode.Anchor or TetherMode.Pull when request.Length == 32 &&
                Guid.TryParseExact(request, "N", out var second) && second != first && second != Guid.Empty =>
                new((TetherMode) mode, offer, request),
            _ => default
        };
    }
}

internal readonly record struct ObservedTether(TetherMode Mode, ushort Partner, int PairId) {
    internal static ObservedTether Decode(IReadOnlyList<int> fields) {
        if (fields is not [var mode, >= 0 and < ushort.MaxValue, var pair] ||
            mode is not ((int) TetherMode.Anchor or (int) TetherMode.Request or (int) TetherMode.Pull)) return default;
        return new ObservedTether((TetherMode) mode, (ushort) fields[1], pair);
    }

    internal bool With(ushort id, ObservedTether other) =>
        Mode == TetherMode.Anchor && other.Mode is TetherMode.Request or TetherMode.Pull &&
        Partner != id && other.Partner == id && other.PairId == PairId;
}

internal struct TetherTarget {
    internal ushort? Id { get; private set; }
    private float _distance;
    private bool _ahead;

    internal void Consider(ushort id, float x, float y, bool right) {
        var distance = x * x + y * y;
        if (!float.IsFinite(distance)) return;
        var ahead = MathF.Abs(x) < .15f || (x > 0f) == right;
        if (Id is { } current) {
            if (!ahead && _ahead) return;
            if (ahead == _ahead && (distance > _distance || distance == _distance && id >= current)) return;
        }
        Id = id;
        _distance = distance;
        _ahead = ahead;
    }
}

internal sealed class TetherSession {
    internal const float Pulse = .15f;
    internal const float Lease = .7f;
    internal TetherSignal Signal { get; private set; }
    internal TetherMode Mode => Signal.Mode;
    internal ushort? Peer { get; private set; }
    internal int PairId { get; private set; }
    private bool _pullConfirmed;

    internal TetherSignal For(ushort peer) => peer == Peer ? Signal : default;

    internal void Offer(ushort id, float _) {
        if (Mode != TetherMode.Idle) return;
        Peer = id;
        Signal = new(TetherMode.Offer, Guid.NewGuid().ToString("N"), null);
    }

    internal bool Accept(ushort id, TetherSignal invitation, float _) {
        if (Mode != TetherMode.Idle || invitation.Mode != TetherMode.Offer) return false;
        Peer = id;
        var request = Guid.NewGuid().ToString("N");
        PairId = int.Parse(request.AsSpan(0, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        Signal = new(TetherMode.Request, invitation.Offer, request);
        return true;
    }

    internal bool Grant(ushort id, TetherSignal request, float _) {
        if (Mode != TetherMode.Offer || id != Peer || request.Mode != TetherMode.Request || request.Offer != Signal.Offer) return false;
        if (request.Request is not { Length: 32 } token || !int.TryParse(token.AsSpan(0, 8), NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out var pair)) return false;
        PairId = pair;
        Signal = request with { Mode = TetherMode.Anchor };
        return true;
    }

    internal bool Matches(ushort id, TetherSignal other, float _) {
        if (Peer != id || other.Offer != Signal.Offer) return false;
        if (Mode == TetherMode.Request && other.Mode == TetherMode.Offer) return true;
        if (Signal.Request != other.Request) return false;
        if (Mode == TetherMode.Anchor) {
            if (other.Mode == TetherMode.Pull) _pullConfirmed = true;
            return other.Mode == TetherMode.Pull || !_pullConfirmed && other.Mode == TetherMode.Request;
        }
        return Mode is TetherMode.Request or TetherMode.Pull && other.Mode == TetherMode.Anchor;
    }

    internal bool BeginPull(ushort id, TetherSignal grant, float now) {
        if (Mode != TetherMode.Request || grant.Mode != TetherMode.Anchor || !Matches(id, grant, now)) return false;
        Signal = Signal with { Mode = TetherMode.Pull };
        return true;
    }

    internal bool CanCatch(ushort id, CarrySignal rider, float _) =>
        Mode == TetherMode.Anchor && Peer == id &&
        rider.Mode == CarryMode.Riding &&
        rider.Offer == Signal.Offer && rider.Reply == Signal.Request;

    internal void Clear() {
        Peer = null;
        PairId = 0;
        Signal = default;
        _pullConfirmed = false;
    }
}
