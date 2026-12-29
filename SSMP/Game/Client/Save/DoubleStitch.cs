using System;
using System.Collections.Generic;
using System.Numerics;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal readonly record struct NailApproach(int Target, int Frame, Vector2 Direction) {
    internal Vector2 Resolve(int target, int frame, Vector2 current) =>
        current == Vector2.Zero && Target == target && Frame == frame ? Direction : current;
}

internal readonly record struct NailContact(uint Run, ulong Serial, uint Strike, int Index, Vector2 Point,
    Vector2 Direction) {
    internal const string Name = "Pale Nail Hit";

    internal CoopSaveUpdate Packet(ulong key, string room, int visit, float time) => new() {
        Kind = CoopSaveUpdateKind.SilkCombo, Key = key, Scene = room, Part = ComboWire.Input,
        PartCount = ushort.MaxValue, StateName = Name, Sequence = Serial, PlayTime = time,
        Amounts = [visit, unchecked((int) Run), unchecked((int) Strike), Index],
        Values = [Point.X, Point.Y, Direction.X, Direction.Y]
    };

    internal static bool Read(CoopSaveUpdate data, out NailContact hit) {
        hit = default;
        if (data.StateName != Name || data.Part != ComboWire.Input || data.PartCount != ushort.MaxValue ||
            data.Sequence == 0 || data.Amounts is not [_, var run, var strike, >= 1 and <= 3] || run == 0 ||
            strike == 0 || data.Values is not [var x, var y, var dx, var dy] ||
            !float.IsFinite(x) || !float.IsFinite(y) || dx * dx + dy * dy is not (>= .99f and <= 1.01f)) return false;
        hit = new(unchecked((uint) run), data.Sequence, unchecked((uint) strike), data.Amounts[3], new(x, y), new(dx, dy));
        return true;
    }
}

internal sealed class NailInbox<T> where T : class {
    private sealed class Entry(ushort peer, uint strike, float time) {
        internal readonly ushort Peer = peer;
        internal readonly uint Strike = strike;
        internal readonly float Expires = time + 1f;
        internal NailContact? Hit;
        internal float At;
        internal T? Target;
        internal bool Done;
    }

    private readonly List<Entry> _pending = [];
    internal bool HasEntries => _pending.Count != 0;

    private Entry? Find(ushort peer, uint strike, float time) {
        foreach (var entry in _pending) {
            if (entry.Peer == peer && entry.Strike == strike) return entry.Done ? null : entry;
        }
        if (_pending.Count >= 128) return null;
        var next = new Entry(peer, strike, time);
        _pending.Add(next);
        return next;
    }

    internal void Confirm(ushort peer, uint strike, T target, float now) {
        if (Find(peer, strike, now) is { } entry) entry.Target ??= target;
    }

    internal void Report(ushort peer, NailContact hit, float at) {
        if (Find(peer, hit.Strike, at) is not { Hit: null } entry) return;
        entry.Hit = hit;
        entry.At = at;
        _pending.Sort(static (a, b) => a.At != b.At ? a.At.CompareTo(b.At) :
            Nullable.Compare(a.Hit?.Index, b.Hit?.Index));
    }

    internal void Tick(float now, Func<ushort, NailContact, float, T, bool> resolve) {
        for (var i = 0; i < _pending.Count; i++) {
            var entry = _pending[i];
            if (now > entry.Expires) {
                _pending.RemoveAt(i--);
            } else if (!entry.Done && entry.Hit is { } hit && entry.At <= now && entry.Target is { } target) {
                entry.Done = resolve(entry.Peer, hit, entry.At, target);
            }
        }
    }

    internal void Forget(ushort peer) => _pending.RemoveAll(item => item.Peer == peer);
    internal void Clear() => _pending.Clear();
}

internal static class DoubleStitch {
    internal const string Clip = "Pale Nails";
    internal const float Lifetime = 4f;
    internal const float Delay = .05f;
    internal const float Radius = .35f;
    internal const float Fade = .30f;

    internal static int Damage(int index) => index switch { 1 or 2 => 4, 3 => 6, _ => 0 };

    internal static bool CanHit(ComboPair pair, float age, float gapSquared) =>
        pair.Form == ComboForm.DoubleStitch && !pair.Cancelled && pair.B.Storming &&
        age >= Delay && gapSquared <= Radius * Radius;

    internal static bool Flanks(NailContact hit, Vector2 centre, Vector2 eye) {
        var wind = eye - centre;
        var dot = Vector2.Dot(hit.Direction, wind);
        return wind.LengthSquared() > .0001f && dot > 0f &&
            4f * dot * dot >= wind.LengthSquared() * hit.Direction.LengthSquared() &&
            Vector2.DistanceSquared(hit.Point, eye) <= SilkCombo.StormRadius * SilkCombo.StormRadius;
    }
}
