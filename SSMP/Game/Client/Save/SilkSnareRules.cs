using System;
using System.Collections.Generic;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal static class SilkSnareRules {
    internal const ushort Request = 1, Capture = 2, Cut = 3, Plunge = 4, Impact = 5, WebCapture = 6;
    internal const int Limit = 3, WebLimit = 5;
    internal const float Sweep = .2f, Windup = .4f, Hold = 1.2f, PlungeHold = 2f, Immunity = 3f;
    internal const float MaxDepth = 10f;

    internal static bool Route(ushort action, bool fromHost, bool toHost) => action switch {
        Request => !fromHost && toHost,
        Capture or WebCapture or Cut or Plunge or Impact => fromHost && !toHost,
        _ => false
    };

    internal static bool CanBind(int before, int after, bool live, bool struck) =>
        struck && live && after > 0 && after < before;

    internal static int Damage(float depth, bool plunge) => (depth < 3f ? 5 : depth < 6f ? 10 : 20) * (plunge ? 2 : 1);

    internal static float Radius(float depth, bool plunge) => plunge ? 4f : depth >= 6f ? 3f : depth >= 3f ? 2f : 0f;

    internal static bool Read(CoopSaveUpdate message, ulong check, string room, int visit, out Guid token) {
        token = default;
        if (message.Kind != CoopSaveUpdateKind.SilkSnare || check == 0 || check != message.Key ||
            room.Length == 0 || message.Scene != room || visit <= 0 || message.Amounts is not [var stamp, _] ||
            stamp != visit || message.Sequence == 0 || message.ObjectPath.Length is 0 or > 2048 ||
            !Guid.TryParseExact(message.PartnerKey, "N", out token) || token == Guid.Empty ||
            !float.IsFinite(message.PlayTime)) return false;
        var v = message.Values;
        if (message.Part == Cut) return v.Count == 0;
        if (message.Part == Plunge) return v is [>= 0f and <= Windup];
        if (message.Part == Impact) return v is [var x, var y, > 0f and <= MaxDepth, 0f or 1f] &&
            float.IsFinite(x) && float.IsFinite(y);
        if (message.Part is Capture or WebCapture) {
            if (v.Count != 8 || v[7] is < 0f or > Sweep) return false;
        } else if (message.Part != Request || v.Count != 7) return false;
        foreach (var number in v)
            if (!float.IsFinite(number)) return false;
        var depth = v[5] - v[6];
        return depth is > 0f and <= MaxDepth && NearLine(v, v[4], v[5], 3f);
    }

    internal static bool NearLine(IReadOnlyList<float> line, float x, float y, float radius) {
        var dx = line[2] - line[0];
        var dy = line[3] - line[1];
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared <= 0f || !float.IsFinite(lengthSquared)) return false;
        var t = System.Math.Clamp(((x - line[0]) * dx + (y - line[1]) * dy) / lengthSquared, 0f, 1f);
        var a = x - line[0] - dx * t;
        var b = y - line[1] - dy * t;
        return a * a + b * b <= radius * radius;
    }
}

internal sealed class SilkFall(float depth) {
    internal readonly float Depth = depth;
    internal float Touchdown { get; private set; } = SilkSnareRules.Windup + MathF.Sqrt(depth / 18f);
    internal float? PlungedAt { get; private set; }
    internal bool Plunging => PlungedAt.HasValue;
    internal bool Landed { get; private set; }
    internal float Hold => Plunging ? SilkSnareRules.PlungeHold : SilkSnareRules.Hold;
    internal float ImmuneUntil => Touchdown + Hold + SilkSnareRules.Immunity;

    internal bool CanStrike(float age, bool remote) => !Plunging && !Landed && age >= 0f &&
        age < Touchdown && age <= SilkSnareRules.Windup + (remote ? .1f : 0f);

    internal bool Plunge(float age) {
        if (Plunging || Landed || age is not (>= 0f and <= SilkSnareRules.Windup)) return false;
        PlungedAt = age;
        Touchdown = age + .04f + Depth / 40f;
        return true;
    }

    internal bool Land(float age) {
        if (Landed || age < Touchdown) return false;
        Landed = true;
        return true;
    }

    internal float Drop(float age) {
        var since = age - Touchdown;
        if (since >= 0f) return Depth - (since < .2f ? .12f * MathF.Sin(since * MathF.PI * 5f) : 0f);
        if (PlungedAt is { } at) {
            var fraction = MathF.Max(0f, (age - at) / (Touchdown - at));
            return Depth * fraction * (.75f + .25f * fraction);
        }
        var falling = MathF.Max(0f, age - SilkSnareRules.Windup);
        return MathF.Min(Depth, 18f * falling * falling);
    }
}

internal sealed class SilkSnareHistory {
    private sealed class Sweep(Guid token, float end, ushort id, bool web) {
        internal readonly Guid Token = token;
        internal readonly float End = end;
        internal readonly ushort Id = id;
        internal readonly int Limit = web ? SilkSnareRules.WebLimit : SilkSnareRules.Limit;
        internal readonly HashSet<string> Targets = [];
        internal readonly HashSet<string> Impacts = [];
    }

    private readonly Dictionary<ushort, ulong> _latest = [];
    private readonly List<(Guid Token, CoopSaveUpdate Request, float Until)> _pending = [];
    private readonly List<Sweep> _sweeps = [];
    private ushort _lastSweep;

    internal bool NewMessage(ushort sender, ulong number) {
        if (number <= _latest.GetValueOrDefault(sender)) return false;
        _latest[sender] = number;
        return true;
    }

    private Sweep? Active(Guid token, float now, ushort id = 0) {
        for (var i = _sweeps.Count - 1; i >= 0; i--) {
            var sweep = _sweeps[i];
            if (sweep.Token != token) continue;
            var active = id == 0 ? now < sweep.End : id == sweep.Id;
            return active ? sweep : null;
        }
        return null;
    }

    internal bool CanCapture(Guid token, string path, float now) =>
        Active(token, now) is not { } sweep ||
        sweep.Targets.Count < sweep.Limit && !sweep.Targets.Contains(path);

    internal float Remaining(Guid token, float now) => Active(token, now) is { } sweep
        ? System.Math.Clamp(sweep.End - now, 0f, SilkSnareRules.Sweep) : SilkSnareRules.Sweep;

    internal (float End, ushort Id)? Capture(Guid token, string path, float end, float now, ushort id = 0,
        bool web = false) {
        var sweep = Active(token, now, id);
        if (sweep == null) {
            for (var i = _sweeps.Count - 1; i >= 0; i--)
                if (_sweeps[i].End + 6f <= now) _sweeps.RemoveAt(i);
            if (id == 0) id = (ushort) (_lastSweep % ushort.MaxValue + 1);
            _lastSweep = id;
            sweep = new Sweep(token, end, id, web);
            _sweeps.Add(sweep);
        }
        return sweep.Targets.Count < sweep.Limit && sweep.Targets.Add(path) ? (sweep.End, sweep.Id) : null;
    }

    internal bool Impact(Guid token, string path) {
        for (var i = _sweeps.Count - 1; i >= 0; i--) {
            var sweep = _sweeps[i];
            if (sweep.Token == token && sweep.Targets.Contains(path)) return sweep.Impacts.Add(path);
        }
        return false;
    }

    internal void WaitForPair(Guid token, CoopSaveUpdate request, float now, float lag) {
        var count = 0;
        foreach (var entry in _pending) {
            if (entry.Request.PlayerId != request.PlayerId) continue;
            if (++count >= SilkSnareRules.Limit ||
                entry.Token == token && entry.Request.ObjectPath == request.ObjectPath) return;
        }
        var wait = MathF.Min(SilkSnareRules.Sweep, CrossSilk.Lease - lag);
        if (wait > 0f) _pending.Add((token, request, now + wait));
    }

    internal void RetryPairs(float now, Func<Guid, CoopSaveUpdate, bool> process) {
        for (var i = 0; i < _pending.Count;) {
            var entry = _pending[i];
            if (now >= entry.Until || process(entry.Token, entry.Request)) _pending.RemoveAt(i);
            else i++;
        }
    }

    internal bool Waiting => _pending.Count != 0;
    internal void StopWaiting() => _pending.Clear();

    internal void Forget(ushort peer) {
        _latest.Remove(peer);
        _pending.RemoveAll(entry => entry.Request.PlayerId == peer);
    }

    internal void Clear() {
        _latest.Clear();
        _pending.Clear();
        _sweeps.Clear();
    }
}
