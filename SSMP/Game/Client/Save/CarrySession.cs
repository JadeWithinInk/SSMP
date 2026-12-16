using System;
using System.Collections.Generic;
using System.Globalization;

namespace SSMP.Game.Client.Save;

internal enum CarryMode : ushort {
    Idle,
    Grab = 20,
    Riding,
    Carrying,
    ThrowLeft,
    ThrowRight
}

internal readonly record struct CarrySignal(CarryMode Mode, string? Offer, string? Reply, bool SharpDart = false) {
    internal const ushort Dart = 4;
    internal const ushort Declined = 5;
    internal static bool IsAction(ushort mode) => mode is >= (ushort) CarryMode.Grab and <= (ushort) CarryMode.ThrowRight;

    internal int Direction => Mode switch {
        CarryMode.ThrowLeft => -1,
        CarryMode.ThrowRight => 1,
        _ => 0
    };

    internal static CarrySignal Decode(ushort mode, string offer, string reply, ushort detail = 0) {
        if (!IsAction(mode) || !Token(offer, out var first)) return default;
        if (mode == (ushort) CarryMode.Grab)
            return reply.Length == 0 ? new(CarryMode.Grab, offer, null) : default;
        if (!Token(reply, out var second) || first == second) return default;
        var role = (CarryMode) mode;
        return new(role, offer, reply, detail == Dart && role is CarryMode.Riding or CarryMode.ThrowLeft or CarryMode.ThrowRight);
    }

    private static bool Token(string value, out Guid token) =>
        Guid.TryParseExact(value, "N", out token) && value.Length == 32 && token != Guid.Empty;
}

internal readonly record struct ObservedCarry(CarryMode Role, ushort Partner, int PairId) {
    internal static ObservedCarry Decode(IReadOnlyList<int> fields) =>
        fields is [>= (int) CarryMode.Riding and <= (int) CarryMode.ThrowRight, >= 0 and < ushort.MaxValue, var pair]
            ? new((CarryMode) fields[0], (ushort) fields[1], pair) : default;

    internal bool With(ushort id, ObservedCarry other) =>
        Role == CarryMode.Carrying && other.Role == CarryMode.Riding && Partner != id &&
        other.Partner == id && other.PairId == PairId;
}

internal sealed class CarrySession {
    internal const ushort Ready = 3;
    internal const float Pulse = .15f;
    internal const float Lease = .8f;
    internal const float Reach = 3f;
    internal const float BreakDistance = 10f;
    private float _until;
    private int _queued;
    private int _dartCost;
    internal ushort? Peer { get; private set; }
    internal CarrySignal Signal { get; private set; }
    internal CarryMode Mode => Signal.Mode;
    internal bool Linked => Mode is CarryMode.Riding or CarryMode.Carrying;
    internal bool Throwing => Signal.Direction != 0;
    internal int PairId { get; private set; }

    internal CarrySignal For(ushort peer) => peer == Peer ? Signal : default;

    internal bool Grab(ushort id, float now) {
        if (Peer != null) return false;
        Peer = id;
        Signal = new(CarryMode.Grab, Guid.NewGuid().ToString("N"), null);
        _until = now + Lease;
        return true;
    }

    internal bool Ride(ushort id, CarrySignal grab, float now, bool canDart = false) {
        if (Peer != null || grab.Mode != CarryMode.Grab) return false;
        var token = Guid.NewGuid().ToString("N");
        Peer = id;
        PairId = int.Parse(token.AsSpan(0, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        Signal = new(CarryMode.Riding, grab.Offer, token, canDart);
        _until = now + Lease;
        return true;
    }

    internal bool RideFromPull(TetherSession tether, ushort id, TetherSignal anchor, float now, bool canDart) {
        if (Peer != null || tether.Mode != TetherMode.Pull || !tether.Matches(id, anchor, now)) return false;
        Peer = id;
        PairId = tether.PairId;
        Signal = new(CarryMode.Riding, anchor.Offer, anchor.Request, canDart);
        _until = now + Lease;
        return true;
    }

    internal bool AwaitingCatch(ushort id, TetherSignal anchor, float now) =>
        Mode == CarryMode.Riding && Peer == id && now < _until && anchor.Mode == TetherMode.Anchor &&
        Signal.Offer == anchor.Offer && Signal.Reply == anchor.Request;

    internal bool CatchFromPull(TetherSession tether, ushort id, CarrySignal rider, float now) {
        if (Peer != null || !tether.CanCatch(id, rider, now)) return false;
        Peer = id;
        PairId = tether.PairId;
        Signal = new(CarryMode.Carrying, rider.Offer, rider.Reply);
        return true;
    }

    internal void Throw(bool right, float now) {
        if (Mode == CarryMode.Grab) {
            _queued = right ? 1 : -1;
        } else if (Mode == CarryMode.Carrying) {
            Signal = Signal with { Mode = right ? CarryMode.ThrowRight : CarryMode.ThrowLeft };
            _until = now + Lease;
        }
    }

    internal void PowerThrow(ushort id, CarrySignal rider, Func<int> spend) {
        if (!Throwing || Signal.SharpDart || Peer != id || rider.Mode != CarryMode.Riding || !rider.SharpDart ||
            Signal.Offer != rider.Offer || Signal.Reply != rider.Reply) return;
        _dartCost = spend();
        if (_dartCost > 0) Signal = Signal with { SharpDart = true };
    }

    internal int DeclineDart(ushort id, string reply) {
        if (id != Peer || !Throwing || Signal.Reply != reply) return 0;
        var cost = _dartCost;
        _dartCost = 0;
        return cost;
    }

    internal bool Advance(ushort id, CarrySignal other, float now) {
        if (Peer != id || _until != 0f && now >= _until) return false;
        if (Mode == CarryMode.Grab && other == default) return true;
        if (other.Offer != Signal.Offer) return false;
        if (Mode == CarryMode.Grab) {
            if (other.Mode != CarryMode.Riding || other.Reply is not { Length: 32 } reply ||
                !int.TryParse(reply.AsSpan(0, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var pair))
                return false;
            PairId = pair;
            Signal = other with { Mode = CarryMode.Carrying, SharpDart = false };
            _until = 0f;
            if (_queued != 0) Throw(_queued > 0, now);
            return true;
        }
        if (Mode == CarryMode.Riding && other.Mode == CarryMode.Grab) return _until != 0f;
        if (Signal.Reply != other.Reply) return false;
        if (Mode != CarryMode.Riding) return other.Mode == CarryMode.Riding;
        if (other.Mode != CarryMode.Carrying) return false;
        _until = 0f;
        return true;
    }

    internal int TakeThrow(ushort id, CarrySignal other, float now) {
        if (Mode != CarryMode.Riding || Peer != id || other.Direction == 0 || _until != 0f && now >= _until ||
            Signal.Offer != other.Offer || Signal.Reply != other.Reply) return 0;
        var direction = other.Direction;
        Clear();
        return direction;
    }

    internal void Clear() {
        PairId = 0;
        Peer = null;
        Signal = default;
        _until = 0f;
        _queued = 0;
        _dartCost = 0;
    }
}
