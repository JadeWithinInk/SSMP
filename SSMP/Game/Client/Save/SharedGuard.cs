using System;
using System.Collections.Generic;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal enum GuardMessage : ushort {
    Offer,
    Accepted,
    Blocked,
    SelfGuard,
    SelfBlocked
}

internal readonly record struct GuardOffer(ushort Peer, uint Run, ulong Serial, float Sent, string Link) {
    internal bool Linked => Link.Length != 0;
    internal float Duration => Linked ? 1f : .8f;

    internal void Settle(CrossSilk silk, Action spend) {
        if (Linked && silk.GuardLink(Peer) == Link) spend();
    }

    internal CoopSaveUpdate Packet(GuardMessage kind, ulong key, string scene, int visit, ushort side = 0) => new() {
        Kind = CoopSaveUpdateKind.CoopGuard, TargetId = Peer, Key = key, Scene = scene, Part = (ushort) kind,
        Sequence = Serial, PlayTime = Sent, Amounts = [unchecked((int) Run), visit], PartnerKey = Link, PartCount = side
    };

    internal static GuardOffer? Read(CoopSaveUpdate packet, ulong key, string scene, int visit) {
        var kind = (GuardMessage) packet.Part;
        if (packet.Kind != CoopSaveUpdateKind.CoopGuard || key == 0 || packet.Key != key || packet.Scene != scene ||
            packet.Amounts is not [var run, var room] || room != visit || visit <= 0 || run == 0 ||
            packet.Sequence == 0 || !float.IsFinite(packet.PlayTime) || packet.PlayTime < 0f ||
            kind > GuardMessage.SelfBlocked ||
            kind is GuardMessage.SelfGuard or GuardMessage.SelfBlocked && packet.PartnerKey.Length == 0 ||
            packet.PartCount > (kind is GuardMessage.Blocked or GuardMessage.SelfBlocked ? 4 : 0) ||
            packet.PartnerKey != "" && (!Guid.TryParseExact(packet.PartnerKey, "N", out var token) || token == Guid.Empty)) {
            return null;
        }
        return new(packet.PlayerId, unchecked((uint) run), packet.Sequence, packet.PlayTime, packet.PartnerKey);
    }
}

internal readonly record struct GuardLease(GuardOffer Offer, float Until, bool Self = false);

internal readonly record struct GuardNotice(GuardLease Lease, ushort? HitSide);

internal readonly record struct EnemyHit(object Source, bool Body = false, bool ShadowDashing = false,
    bool Evading = false, bool WhipLashing = false, int DownspikeSteps = 0, bool NoBounceCooldown = false) {
    internal bool Avoided => ShadowDashing || Evading && !Body || WhipLashing && Body ||
        DownspikeSteps > 0 && !NoBounceCooldown;
}

internal struct GuardTarget {
    internal ushort? Peer { get; private set; }
    private float _distance;

    internal static bool PreferSelf(int health, int blue, TeammateVitals partner) =>
        health + blue < partner.Health + partner.Blue;

    internal void Consider(ushort peer, float distanceSquared) {
        if (!(distanceSquared >= 0f && distanceSquared <= SharedGuard.Radius * SharedGuard.Radius) ||
            Peer.HasValue && (distanceSquared > _distance || distanceSquared == _distance && peer >= Peer.Value)) {
            return;
        }
        Peer = peer;
        _distance = distanceSquared;
    }
}

internal sealed class SharedGuard {
    internal const float Radius = 6f;
    internal const float LinkedCooldown = 2f;
    private const float ReplyGrace = 1.5f;
    private readonly record struct SentGuard(GuardOffer Offer, EncounterRound? Round, bool Accepted = false);
    private readonly List<SentGuard> _sent = [];
    private readonly Dictionary<ushort, (uint Run, ulong Serial)> _last = [];
    private readonly Dictionary<ushort, float> _left = [];
    private float _linkedReadyAt;
    private GuardNotice? _partnerGuard;
    private bool _partnerShown;
    internal GuardLease? Active { get; private set; }

    internal void Clear(bool resetCooldown = true) {
        Active = null;
        _last.Clear();
        _left.Clear();
        _sent.Clear();
        _partnerGuard = null;
        if (resetCooldown) _linkedReadyAt = 0f;
    }

    internal void Forget(ushort peer, float now) {
        if (Active?.Offer.Peer == peer) Active = null;
        if (_partnerGuard?.Lease.Offer.Peer == peer) _partnerGuard = null;
        _left[peer] = now;
        _last.Remove(peer);
        _sent.RemoveAll(item => item.Offer.Peer == peer);
    }

    internal void Expire(float now) {
        if (Active is { } lease && now >= lease.Until) Active = null;
        for (var i = _sent.Count - 1; i >= 0; i--) {
            var offer = _sent[i].Offer;
            if (now >= offer.Sent + offer.Duration + ReplyGrace) _sent.RemoveAt(i);
        }
    }

    internal void Cancel() => Active = null;

    private float? Started(GuardOffer offer, float? offset, float since, float now) {
        if (offset is not { } clock || !float.IsFinite(clock)) return null;
        var sent = offer.Sent + clock;
        if (sent < since || sent > now + .035f || _left.TryGetValue(offer.Peer, out var left) && sent <= left) return null;
        return MathF.Min(now, sent);
    }

    internal bool Receive(GuardOffer offer, float? offset, float since, float now) {
        if (Started(offer, offset, since, now) is not { } start || now >= start + offer.Duration ||
            _last.TryGetValue(offer.Peer, out var last) && last.Run == offer.Run && offer.Serial <= last.Serial) return false;
        _last[offer.Peer] = (offer.Run, offer.Serial);
        return Protect(offer, start, now, false);
    }

    internal bool ProtectSelf(GuardOffer offer) => offer.Linked && Protect(offer, offer.Sent, offer.Sent, true);

    private bool Protect(GuardOffer offer, float start, float now, bool self) {
        Expire(now);
        if (Active != null || offer.Linked && start < _linkedReadyAt) return false;
        Active = new(offer, start + offer.Duration, self);
        if (offer.Linked) _linkedReadyAt = start + LinkedCooldown;
        return true;
    }

    internal GuardNotice? ObservePartner(GuardOffer offer, ushort? hitSide, float? offset, float since, float now) {
        if (!offer.Linked || Started(offer, offset, since, now) is not { } start ||
            now >= start + offer.Duration + ReplyGrace) return null;
        if (_partnerGuard is not { } notice || notice.Lease.Offer != offer) {
            if (_partnerGuard is { Lease.Offer: var prior } && prior.Peer == offer.Peer && prior.Run == offer.Run &&
                (offer.Serial <= prior.Serial || offer.Sent < prior.Sent + LinkedCooldown)) return null;
            notice = new GuardNotice(new(offer, start + offer.Duration, true), null);
            _partnerShown = false;
        }
        if (hitSide.HasValue) {
            if (notice.HitSide.HasValue) return null;
            notice = notice with { HitSide = hitSide };
        } else {
            if (_partnerShown) return null;
            _partnerShown = true;
        }
        _partnerGuard = notice;
        return _partnerShown && (notice.HitSide.HasValue || now < notice.Lease.Until) ? notice : null;
    }

    internal bool Consume(float now, out GuardOffer offer) {
        offer = default;
        if (Active is not { } lease) return false;
        Active = null;
        if (now >= lease.Until) return false;
        offer = lease.Offer;
        return true;
    }

    internal bool Track(GuardOffer offer, EncounterRound? round) {
        Expire(offer.Sent);
        if (_sent.Count >= 64) return false;
        _sent.Add(new(offer, round));
        return true;
    }

    internal bool Reply(GuardOffer offer, GuardMessage kind, float now, out EncounterRound? round) {
        round = null;
        Expire(now);
        for (var i = 0; i < _sent.Count; i++) {
            var sent = _sent[i];
            if (sent.Offer != offer) continue;
            if (kind == GuardMessage.Accepted && !sent.Accepted && now < offer.Sent + offer.Duration) {
                _sent[i] = sent with { Accepted = true };
                return true;
            }
            if (kind != GuardMessage.Blocked) return false;
            _sent.RemoveAt(i);
            round = sent.Round;
            return true;
        }
        return false;
    }
}
