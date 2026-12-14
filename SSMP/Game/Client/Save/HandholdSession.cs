using System;

namespace SSMP.Game.Client.Save;

internal enum HandholdMode : ushort {
    Idle,
    Invite = 6,
    Accept,
    Confirm,
    Linked
}

internal readonly record struct HandholdSignal(HandholdMode Mode, string? Offer, string? Reply) {
    internal static HandholdSignal Decode(ushort mode, string offer, string reply) {
        if (mode is < (ushort) HandholdMode.Invite or > (ushort) HandholdMode.Linked ||
            !Token(offer, out var first)) return default;
        if (mode == (ushort) HandholdMode.Invite)
            return reply.Length == 0 ? new(HandholdMode.Invite, offer, null) : default;
        return Token(reply, out var second) && first != second ? new((HandholdMode) mode, offer, reply) : default;
    }

    private static bool Token(string value, out Guid token) =>
        Guid.TryParseExact(value, "N", out token) && value.Length == 32 && token != Guid.Empty;
}

internal sealed class HandholdSession {
    internal const float Pulse = .2f;
    internal const float Lease = .8f;
    internal const float Reach = 3f;
    internal const float BreakDistance = 5f;
    private const float InvitationTime = 5f;
    private const float ConfirmationTime = 2f;
    private float _until;
    internal ushort? Peer { get; private set; }
    internal HandholdSignal Signal { get; private set; }
    internal HandholdMode Mode => Signal.Mode;
    internal bool Linked => Mode == HandholdMode.Linked;

    internal HandholdSignal For(ushort peer) => peer == Peer ? Signal : default;

    internal bool Invite(ushort id, float now) {
        if (Peer != null) return false;
        Peer = id;
        Signal = new(HandholdMode.Invite, Guid.NewGuid().ToString("N"), null);
        _until = now + InvitationTime;
        return true;
    }

    internal bool Accept(ushort id, HandholdSignal invite, float now) {
        if (Peer != null || invite.Mode != HandholdMode.Invite) return false;
        StartReply(id, invite, now);
        return true;
    }

    private void StartReply(ushort id, HandholdSignal invite, float now) {
        Peer = id;
        Signal = new(HandholdMode.Accept, invite.Offer, Guid.NewGuid().ToString("N"));
        _until = now + ConfirmationTime;
    }

    internal bool Advance(ushort id, HandholdSignal other, float now) {
        if (Peer != id || !Linked && now >= _until) return false;
        if (Mode == HandholdMode.Invite) {
            if (other.Mode == HandholdMode.Idle) return true;
            if (other.Mode == HandholdMode.Invite) {
                var order = string.CompareOrdinal(Signal.Offer, other.Offer);
                if (order > 0) StartReply(id, other, now);
                return order != 0;
            }
            if (other.Mode != HandholdMode.Accept || other.Offer != Signal.Offer) return false;
            Signal = other with { Mode = HandholdMode.Confirm };
            _until = now + ConfirmationTime;
            return true;
        }

        if (other.Offer != Signal.Offer) return false;
        if (Mode == HandholdMode.Accept && other.Mode == HandholdMode.Invite) return true;
        if (other.Reply != Signal.Reply) return false;
        if (Mode == HandholdMode.Confirm && other.Mode == HandholdMode.Accept) return true;
        if (Linked) {
            if (other.Mode == HandholdMode.Linked) _until = 0f;
            return other.Mode == HandholdMode.Linked || other.Mode == HandholdMode.Confirm && now < _until;
        }
        if (other.Mode != (Mode == HandholdMode.Accept ? HandholdMode.Confirm : HandholdMode.Linked)) return false;
        _until = other.Mode == HandholdMode.Confirm ? now + ConfirmationTime : 0f;
        Signal = Signal with { Mode = HandholdMode.Linked };
        return true;
    }

    internal void Clear() {
        Peer = null;
        Signal = default;
        _until = 0f;
    }
}
