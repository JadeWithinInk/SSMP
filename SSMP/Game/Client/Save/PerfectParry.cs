using System;
using System.Collections.Generic;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal enum ParryMessage : ushort {
    Contact,
    Reward,
    Strike
}

internal readonly record struct ParryEnemy(string Path, ushort Sets, ulong Deaths);

internal readonly record struct ParryEvent(ParryEnemy Enemy, uint Run, ulong Serial, float Time) {
    internal const ushort Host = ushort.MaxValue;

    internal static bool Route(ushort kind, bool senderHost, bool targetHost) => (ParryMessage) kind switch {
        ParryMessage.Contact => !senderHost && targetHost,
        ParryMessage.Reward or ParryMessage.Strike => senderHost && !targetHost,
        _ => false
    };

    internal CoopSaveUpdate Packet(ulong key, string scene, int visit, ParryMessage kind = ParryMessage.Contact,
        ushort target = Host, ushort partner = Host) => new() {
            Kind = CoopSaveUpdateKind.PerfectParry, Key = key, Scene = scene, Part = (ushort) kind, TargetId = target,
            ObjectPath = Enemy.Path, PartCount = Enemy.Sets, Sequence = Serial, PlayTime = Time,
            Amounts = [visit, unchecked((int) Run), unchecked((int) Enemy.Deaths), unchecked((int) (Enemy.Deaths >> 32)), partner]
        };

    internal static bool Read(CoopSaveUpdate data, ulong key, string scene, int visit, out ParryEvent contact,
        out ushort partner) {
        contact = default;
        partner = Host;
        if (data.Kind != CoopSaveUpdateKind.PerfectParry || data.Key != key || key == 0 || data.Scene != scene ||
            data.Part > (ushort) ParryMessage.Strike || data.ObjectPath.Length is 0 or > 1024 ||
            data.Sequence == 0 || !float.IsFinite(data.PlayTime) || data.PlayTime < 0 ||
            data.Amounts is not [var room, var run, var low, var high, var other] || run == 0 || room != visit ||
            visit <= 0 || other is < 0 or > Host || data.Part == (ushort) ParryMessage.Contact && other != Host ||
            data.Part != (ushort) ParryMessage.Contact && (data.TargetId == Host || other == data.TargetId)) {
            return false;
        }
        var deaths = unchecked((uint) low | ((ulong) (uint) high << 32));
        contact = new(new(data.ObjectPath, data.PartCount, deaths), unchecked((uint) run), data.Sequence, data.PlayTime);
        partner = (ushort) other;
        return true;
    }
}

internal readonly record struct ParryPlayer(ushort Peer, ParryEvent Contact, float At, int Instance);
internal readonly record struct ParryPair(ParryPlayer First, ParryPlayer Second) {
    internal void Award(Action<ParryPlayer, ushort, ParryMessage> grant) {
        grant(First, Second.Peer, ParryMessage.Reward);
        grant(Second, First.Peer, ParryMessage.Strike);
    }
}

internal sealed class PerfectParry {
    private const float Window = .3f;
    private const float Transit = 1f;
    private const float Lifetime = Window + 2f * Transit;
    private readonly List<ParryPlayer> _local = [];
    private readonly List<ParryPlayer> _waiting = [];
    private readonly List<ParryPlayer> _used = [];
    private readonly Dictionary<ushort, float> _left = [];
    private float _since;

    internal void Clear(float now) {
        _since = now;
        _local.Clear();
        _waiting.Clear();
        _used.Clear();
        _left.Clear();
    }

    internal void Forget(ushort peer, float now) {
        _left[peer] = now;
        _waiting.RemoveAll(p => p.Peer == peer);
        _used.RemoveAll(p => p.Peer == peer);
    }

    internal void Expire(float now) {
        Trim(_waiting, now - Window - Transit);
        Trim(_used, now - Window - Transit);
        Trim(_local, now - Lifetime);
    }

    private static void Trim(List<ParryPlayer> entries, float before) {
        for (var i = entries.Count - 1; i >= 0; i--) {
            if (entries[i].At < before) entries.RemoveAt(i);
        }
    }

    internal bool Remember(ParryEvent contact, int instance) {
        Expire(contact.Time);
        if (_local.Count >= 32) return false;
        var local = new ParryPlayer(ParryEvent.Host, contact, contact.Time, instance);
        foreach (var prior in _local) {
            if (SameEvent(prior, local)) return false;
        }
        _local.Add(local);
        return true;
    }

    internal bool Redeem(ParryEvent contact, ushort partner, float now, out int instance) {
        instance = 0;
        Expire(now);
        if (_left.TryGetValue(partner, out var left) && contact.Time <= left) return false;
        for (var i = 0; i < _local.Count; i++) {
            if (_local[i].Contact != contact) continue;
            instance = _local[i].Instance;
            _local.RemoveAt(i);
            return true;
        }
        return false;
    }

    internal ParryPair? Match(ushort peer, ParryEvent contact, int instance, float? offset, float now,
        Func<ushort, ushort, bool> canPair) {
        if (offset is not { } clock || !float.IsFinite(clock)) return null;
        var at = contact.Time + clock;
        if (at < _since || at > now + .035f || now - at > Transit ||
            _left.TryGetValue(peer, out var left) && at <= left) return null;
        Expire(now);
        if (_waiting.Count + _used.Count >= 128) return null;
        var incoming = new ParryPlayer(peer, contact, at, instance);
        foreach (var prior in _used) {
            if (SameEvent(prior, incoming)) return null;
        }
        var closest = -1;
        var gap = float.PositiveInfinity;
        for (var i = 0; i < _waiting.Count; i++) {
            var candidate = _waiting[i];
            if (SameEvent(candidate, incoming)) return null;
            if (candidate.Peer == peer || candidate.Contact.Enemy != contact.Enemy || candidate.Instance != instance)
                continue;
            var delta = MathF.Abs(candidate.At - at);
            if (delta >= gap || MathF.Max(at, candidate.At) > MathF.Min(at, candidate.At) + Window ||
                !canPair(candidate.Peer, peer)) continue;
            gap = delta;
            closest = i;
        }
        if (closest < 0) {
            _waiting.Add(incoming);
            return null;
        }
        var other = _waiting[closest];
        _waiting.RemoveAt(closest);
        _used.Add(other);
        _used.Add(incoming);
        return other.At <= at ? new(other, incoming) : new(incoming, other);
    }

    private static bool SameEvent(ParryPlayer a, ParryPlayer b) =>
        a.Peer == b.Peer && a.Contact.Run == b.Contact.Run && a.Contact.Serial == b.Contact.Serial;
}
