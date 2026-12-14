using System;

namespace SSMP.Game.Client.Save;

internal enum TetherMode : ushort {
    Idle,
    Offer = 2,
    Request,
    Anchor,
    Pull
}

internal readonly record struct TetherSignal(TetherMode Mode, string? Offer, string? Request) {
    internal static TetherSignal Decode(ushort mode, string offer, string request) {
        if (mode is < (ushort) TetherMode.Offer or > (ushort) TetherMode.Pull ||
            offer.Length != 32 || !Guid.TryParseExact(offer, "N", out _)) return default;
        return (TetherMode) mode switch {
            TetherMode.Offer when request.Length == 0 => new(TetherMode.Offer, offer, null),
            TetherMode.Request or TetherMode.Anchor or TetherMode.Pull when Guid.TryParseExact(request, "N", out _) =>
                new((TetherMode) mode, offer, request),
            _ => default
        };
    }
}

internal sealed class TetherSession {
    internal const float Reach = 10f;
    internal const float Pulse = .15f;
    internal const float Lease = .7f;
    internal const float MaxWait = 1.4f;
    internal const float MaxPull = 1.6f;
    internal TetherSignal Signal { get; private set; }
    internal TetherMode Mode => Signal.Mode;
    internal ushort? Peer { get; private set; }
    private float _until;

    internal TetherSignal For(ushort peer) => Mode == TetherMode.Offer || peer == Peer ? Signal : default;

    internal void Offer() {
        if (Mode == TetherMode.Idle) Signal = new(TetherMode.Offer, Guid.NewGuid().ToString("N"), null);
    }

    internal bool Accept(ushort id, TetherSignal invitation, float now) {
        if (Mode != TetherMode.Idle || invitation.Mode != TetherMode.Offer) return false;
        Peer = id;
        Signal = new(TetherMode.Request, invitation.Offer, Guid.NewGuid().ToString("N"));
        _until = now + MaxWait;
        return true;
    }

    internal bool Grant(ushort id, TetherSignal request, float now) {
        if (Mode != TetherMode.Offer || request.Mode != TetherMode.Request || request.Offer != Signal.Offer) return false;
        Peer = id;
        Signal = request with { Mode = TetherMode.Anchor };
        _until = now + MaxWait + MaxPull;
        return true;
    }

    internal bool Matches(ushort id, TetherSignal other, float now) {
        if (Peer != id || now >= _until || other.Offer != Signal.Offer) return false;
        if (Mode == TetherMode.Request && other.Mode == TetherMode.Offer) return true;
        if (Signal.Request != other.Request) return false;
        return Mode switch {
            TetherMode.Anchor => other.Mode is TetherMode.Request or TetherMode.Pull,
            TetherMode.Request or TetherMode.Pull => other.Mode == TetherMode.Anchor,
            _ => false
        };
    }

    internal bool BeginPull(ushort id, TetherSignal grant, float now) {
        if (Mode != TetherMode.Request || grant.Mode != TetherMode.Anchor || !Matches(id, grant, now)) return false;
        Signal = Signal with { Mode = TetherMode.Pull };
        _until = now + MaxPull;
        return true;
    }

    internal void Clear() {
        Peer = null;
        Signal = default;
        _until = 0f;
    }
}
