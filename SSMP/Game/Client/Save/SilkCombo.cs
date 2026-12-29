using System;
using System.Collections.Generic;
using System.Numerics;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal enum ComboAction : ushort {
    Storm, Dart, Silk, Dash, Bind, Extend, StormEnd, DartEnd, Heal, HealFull, Block, Cancel
}

internal enum ComboForm : ushort {
    Web, Storm, Corridor, Cross, Pierce, Sever, Cocoon, Lance, StormGuard, RuneSurge, DoubleStitch
}

internal enum ComboLink { Blocked, Free, Linked }
internal enum ComboPhase { Live, Burst, Stop }

internal static class ComboWire {
    internal const ushort Self = ushort.MaxValue;
    internal const ushort Input = 0, Result = 1;

    internal static bool Route(ushort part, bool fromHost, bool toHost) =>
        fromHost != toHost && part == (fromHost ? Result : Input);

    internal static bool Valid(CoopSaveUpdate packet, ulong key, string scene, int visit) {
        if (packet.Kind != CoopSaveUpdateKind.SilkCombo || packet.Key != key || key == 0 || scene.Length == 0 ||
            packet.Scene != scene || visit <= 0 || packet.Amounts.Count < 2 || packet.Amounts[0] != visit ||
            packet.Amounts[1] == 0 || packet.Sequence == 0 || !float.IsFinite(packet.PlayTime) || packet.PlayTime < 0f)
            return false;
        foreach (var value in packet.Values) {
            if (!float.IsFinite(value) || MathF.Abs(value) > 100000f) return false;
        }
        return true;
    }
}

internal readonly record struct ComboInput(ComboAction Action, uint Run, ulong Serial, float Time, Vector2 Position,
    bool Right) {
    internal float? EchoStart { get; init; }
    internal bool CanEcho => Action is ComboAction.Dart or ComboAction.Storm || Action == ComboAction.Silk && Spear != null;
    internal int? LinkPair { get; init; }
    internal Guid CocoonToken { get; init; }
    internal int[]? Spear { get; init; }
    internal bool Stitch { get; init; }
    internal bool Rage { get; init; }
    internal bool Nails { get; init; }
    internal bool CanWeave => Action is ComboAction.Silk or ComboAction.Storm or ComboAction.Dart;

    internal CoopSaveUpdate Packet(ulong key, string scene, int visit) => new() {
        Kind = CoopSaveUpdateKind.SilkCombo, Key = key, Scene = scene, Part = ComboWire.Input, PartCount = (ushort) Action,
        Sequence = Serial, PlayTime = Time, Amounts = [visit, unchecked((int) Run), Right ? 1 : 0],
        Values = [Position.X, Position.Y], FlagValues = LinkPair is { } pair ? [pair] : [],
        StateName = Rage ? RuneSurge.Clip : Nails ? DoubleStitch.Clip :
            Stitch ? "Parry Stance" : Spear == null ? "" : SpearFlight.Clip,
        WishValues = Spear == null ? [] : [.. Spear],
        Bytes = CanEcho && EchoStart is { } start ? BitConverter.GetBytes(Time - start) : [],
        PartnerKey = Action == ComboAction.Block ? CocoonToken.ToString("N") : ""
    };

    internal static bool Read(CoopSaveUpdate data, ulong key, string scene, int visit, out ComboInput input) {
        input = default;
        if (data.Part != ComboWire.Input || data.PartCount > (ushort) ComboAction.Cancel ||
            data.Amounts is not [_, var run, 0 or 1] || data.Values is not [var x, var y] || data.FlagValues.Count > 1 ||
            !ComboWire.Valid(data, key, scene, visit)) return false;
        var action = (ComboAction) data.PartCount;
        int[]? spear = null;
        if (data.StateName == SpearFlight.Clip) {
            if (action != ComboAction.Silk || !SpearFlight.Valid(data.WishValues)) return false;
            spear = [.. data.WishValues];
        }
        float? echoStart = null;
        if (data.Bytes.Length != 0) {
            if (data.Bytes.Length != sizeof(float) || action is not (ComboAction.Dart or ComboAction.Storm) &&
                spear == null) return false;
            var delay = BitConverter.ToSingle(data.Bytes, 0);
            if (!(delay is >= 0f and <= SilkCombo.EchoGrace) || delay > data.PlayTime) return false;
            echoStart = data.PlayTime - delay;
        }
        var stitch = data.StateName == "Parry Stance";
        var rage = data.StateName == RuneSurge.Clip;
        var nails = data.StateName == DoubleStitch.Clip;
        if ((stitch || rage || nails) && (action != ComboAction.Silk || data.WishValues.Count != 0)) return false;
        var token = Guid.Empty;
        if (action == ComboAction.Block && (!Guid.TryParseExact(data.PartnerKey, "N", out token) ||
            token == Guid.Empty || data.FlagValues.Count != 0)) return false;
        input = new(action, unchecked((uint) run), data.Sequence, data.PlayTime, new(x, y), data.Amounts[2] == 1) {
            LinkPair = data.FlagValues is [var pair] ? pair : null, CocoonToken = token, Spear = spear,
            Stitch = stitch, Rage = rage, Nails = nails, EchoStart = echoStart
        };
        return true;
    }
}

internal readonly record struct ComboShow(Guid Token, ComboForm Form, ComboPhase Phase, int Mask,
    ushort First, ushort Second, ulong FirstCast, ulong SecondCast,
    Vector2 A, Vector2 B, Vector2 C, Vector2 D, float Radius, float Duration) {
    internal bool FromEcho { get; init; }
    internal bool EchoBeat { get; init; }
    internal LanceState Lance { get; init; }
    internal int GuardBeat { get; init; }
    internal RunePoint[]? Runes { get; init; }
    internal int StitchIndex { get; init; }
    internal int StitchTarget { get; init; }
    internal bool TwinStorm => Form is ComboForm.Storm or ComboForm.Corridor;
    internal bool CanResonate => TwinStorm || Form is ComboForm.Pierce or ComboForm.Lance;
    internal bool LiveStorm => Phase == ComboPhase.Live && TwinStorm;
    internal int CocoonBlock => Phase == ComboPhase.Burst ? (int) C.X : Mask;
    internal bool LinkedWeb => Form == ComboForm.Web && Mask == 1;
    internal bool NailWeb => Form == ComboForm.Web && Mask == 2;
    internal bool WebImpact => Form == ComboForm.Web && Phase == ComboPhase.Live && D.X == 1f;
    internal ComboShow WithWebHit(Vector2 point, float age) => this with { C = point, D = new(1f, age) };

    internal static ComboShow Empower(ComboCast cast, SeenSilk link) =>
        new(Guid.NewGuid(), ComboForm.Web, ComboPhase.Live, 1, cast.Peer, link.Peer, cast.Start.Serial,
            LinkStamp(link), cast.Start.Position, default, default, default, SilkCombo.WebRadius, SilkCombo.WebDuration);

    private static ulong LinkStamp(SeenSilk link) => 1UL + unchecked((uint) link.Pair);

    internal bool MatchesLink(SeenSilk? current) => LinkedWeb && current is { } link &&
        link.Peer == Second && LinkStamp(link) == SecondCast;

    internal bool SupersedesWeb(ComboShow web) {
        if (Phase != ComboPhase.Live || Form is not (ComboForm.Storm or ComboForm.Corridor or ComboForm.Cross or
            ComboForm.Pierce or ComboForm.Sever or ComboForm.Lance or ComboForm.StormGuard or
            ComboForm.RuneSurge or ComboForm.DoubleStitch))
            return false;
        if (web.NailWeb) return IncludesCast(web.First, web.FirstCast) || IncludesCast(web.Second, web.SecondCast);
        if (!web.LinkedWeb) return false;
        return IncludesCast(web.First, web.FirstCast) || !FromEcho && Form != ComboForm.DoubleStitch &&
            (First == web.First && Second == web.Second || Second == web.First && First == web.Second);
    }

    private bool IncludesCast(ushort peer, ulong serial) =>
        First == peer && FirstCast == serial || Second == peer && SecondCast == serial;

    internal bool ReplacesPierceTrail(ComboShow prior) =>
        Form == ComboForm.Pierce && Phase == ComboPhase.Burst &&
        prior.Form == ComboForm.Pierce && prior.Phase == ComboPhase.Live &&
        First == prior.First && Second == prior.Second && FirstCast == prior.FirstCast && SecondCast == prior.SecondCast;

    internal CoopSaveUpdate Packet(ulong key, string scene, int visit, uint run, ulong sequence, float now) => new() {
        Kind = CoopSaveUpdateKind.SilkCombo, Key = key, Scene = scene, Part = ComboWire.Result,
        PartnerKey = Token.ToString("N"), Sequence = sequence, PartCount = (ushort) Form, PlayTime = now,
        Amounts = [visit, unchecked((int) run), (int) Phase, Mask, First, Second,
            unchecked((int) FirstCast), unchecked((int) (FirstCast >> 32)),
            unchecked((int) SecondCast), unchecked((int) (SecondCast >> 32))],
        Bytes = FromEcho || EchoBeat ? [(byte) ((FromEcho ? 2 : 0) | (EchoBeat ? 1 : 0))] : [],
        Values = Trajectory(), WishValues = Form switch {
            ComboForm.StormGuard => [GuardBeat],
            ComboForm.DoubleStitch => [StitchIndex, StitchTarget],
            _ => []
        }
    };

    private List<float> Trajectory() {
        List<float> values = [A.X, A.Y, B.X, B.Y, C.X, C.Y, D.X, D.Y, Radius, Duration];
        if (Form == ComboForm.Lance) Lance.Append(values);
        if (Form == ComboForm.RuneSurge && Phase != ComboPhase.Stop && Runes != null) RuneSurge.Append(values, Runes);
        return values;
    }

    internal static bool Read(CoopSaveUpdate data, ulong key, string scene, int visit, out ComboShow show) {
        show = default;
        if (!SilkCombo.CrosscutEnabled && data.PartCount == (ushort) ComboForm.Cross) return false;
        if (data.Part != ComboWire.Result || data.PartCount > (ushort) ComboForm.DoubleStitch ||
            !Guid.TryParseExact(data.PartnerKey, "N", out var token) || token == Guid.Empty ||
            data.Amounts is not [_, _, >= 0 and <= (int) ComboPhase.Stop, >= 0 and <= 3,
                var first, var second, var lowA, var highA, var lowB, var highB] ||
            data.Amounts[2] == (int) ComboPhase.Live && data.Amounts[3] == 3 ||
            first == second || first is < 0 or > ushort.MaxValue || second is < 0 or > ushort.MaxValue ||
            (lowA | highA) == 0 || (lowB | highB) == 0 ||
            data.Values is not [var ax, var ay, var bx, var by, var cx, var cy, var dx, var dy, > 0 and <= 12, > 0 and <= 6, ..] ||
            data.PartCount != (ushort) ComboForm.Lance && data.PartCount != (ushort) ComboForm.RuneSurge &&
            data.Values.Count != 10 ||
            !ComboWire.Valid(data, key, scene, visit)) return false;
        show = new(token, (ComboForm) data.PartCount, (ComboPhase) data.Amounts[2], data.Amounts[3],
            (ushort) first, (ushort) second, unchecked((uint) lowA | ((ulong) highA << 32)),
            unchecked((uint) lowB | ((ulong) highB << 32)), new(ax, ay), new(bx, by), new(cx, cy), new(dx, dy),
            data.Values[8], data.Values[9]);
        if (data.Bytes.Length != 0) {
            if (!show.CanResonate || data.Bytes is not [>= 1 and <= 3]) return false;
            show = show with { FromEcho = (data.Bytes[0] & 2) != 0, EchoBeat = (data.Bytes[0] & 1) != 0 };
        }
        if (show.TwinStorm && show.FromEcho && (show.Phase == ComboPhase.Burst || show.Mask == 1)) return false;
        if (show.Form == ComboForm.Lance) {
            if (!LanceState.Read(data.Values, show, out var state)) return false;
            show = show with { Lance = state };
            return true;
        }
        if (show.Form == ComboForm.RuneSurge) {
            if (!RuneSurge.ReadShow(data.Values, show, out var points)) return false;
            show = show with { Runes = points };
            return true;
        }
        if (show.Form == ComboForm.StormGuard) {
            if (data.WishValues is not [var beat]) return false;
            show = show with { GuardBeat = beat };
            return StormGuard.Valid(show);
        }
        if (show.Form == ComboForm.DoubleStitch) {
            if (data.WishValues is not [>= 1 and <= 3, not 0] || show.Mask != 0 || show.Radius != DoubleStitch.Radius ||
                show.C.LengthSquared() is < .99f or > 1.01f ||
                show.Phase != ComboPhase.Stop &&
                show.Duration != (show.Phase == ComboPhase.Burst ? DoubleStitch.Fade : DoubleStitch.Delay)) return false;
            show = show with { StitchIndex = data.WishValues[0], StitchTarget = data.WishValues[1] };
            return true;
        }
        if (show.Form == ComboForm.Cocoon) {
            return show.Phase == ComboPhase.Burst ? cx is 0f or 1f or 2f : show.Mask != 3;
        }
        return !show.WebImpact || show.D.Y >= 0f && show.D.Y < show.Duration;
    }

    internal ComboShow Localize(ushort local, ushort host) {
        ushort Client(ushort id) => id == local ? ComboWire.Self : id == ComboWire.Self ? host : id;
        return this with { First = Client(First), Second = Client(Second) };
    }
}

internal static class SpearFlight {
    internal const string Clip = "NeedleThrow Throwing";
    internal const int Samples = 16;
    internal const int MaxMillis = 350;
    internal const int MaxReach = 16000;

    internal static int Sample(int millis, int reach) => (millis << 16) | reach;
    internal static int Millis(int sample) => sample >> 16;
    internal static int Reach(int sample) => sample & 0xffff;

    internal static bool Valid(IReadOnlyList<int> samples) {
        if (samples.Count is 0 or > Samples + 1) return false;
        var last = 0;
        for (var i = 0; i < samples.Count; i++) {
            var sample = samples[i];
            if (sample == 0) return i > 0 && i == samples.Count - 1;
            if (i == Samples || Millis(sample) < Millis(last) || Millis(sample) > MaxMillis ||
                Reach(sample) <= Reach(last) || Reach(sample) > MaxReach) return false;
            last = sample;
        }
        return true;
    }

    internal static bool Enters(ComboCast spear, ComboCast storm, out Vector2 entry) {
        entry = default;
        if (spear.State == ComboAction.Cancel || !storm.Storming && storm.State != ComboAction.StormEnd ||
            spear.Spear is not { Length: > 0 } samples) return false;
        var origin = spear.Start.Position;
        var far = samples[^1] == 0 ? samples[^2] : samples[^1];
        var end = origin + Vector2.UnitX * ((spear.Start.Right ? 1f : -1f) * Reach(far) * .001f);
        bool Crosses(Vector2 eye, float from, float until, out Vector2 point) {
            if (!SilkCombo.ThroughStorm(origin, end, eye, out point) || point == origin) return false;
            var at = EntryTime(spear, point);
            return at >= from && at < until;
        }
        var until = storm.EntryUntil(spear.Started);
        if (storm.Storming || storm.Start.Position == storm.End)
            return Crosses(storm.Start.Position, storm.At, until, out entry);
        return Crosses(storm.Start.Position, storm.At, storm.Changed, out entry) ||
            Crosses(storm.End, storm.Changed, until, out entry);
    }

    internal static Vector2 EntryEye(ComboCast spear, ComboCast storm, Vector2 entry) =>
        storm.State == ComboAction.StormEnd && EntryTime(spear, entry) >= storm.Changed ? storm.End : storm.Start.Position;

    private static float EntryTime(ComboCast spear, Vector2 entry) {
        var distance = MathF.Abs(entry.X - spear.Start.Position.X) * 1000f;
        var last = 0;
        foreach (var sample in spear.Spear!) {
            if (Reach(sample) >= distance) {
                var fraction = (distance - Reach(last)) / (Reach(sample) - Reach(last));
                return spear.At + (Millis(last) + fraction * (Millis(sample) - Millis(last))) * .001f;
            }
            last = sample;
        }
        return float.PositiveInfinity;
    }
}

internal sealed class ComboCast(ushort peer, ComboInput input, float at) {
    internal readonly ushort Peer = peer;
    internal readonly ComboInput Start = input;
    internal readonly float At = at;
    internal bool Used;
    internal bool BindChecked;
    internal SeenSilk? PendingWeb;
    internal bool WoveWeb;
    internal ComboCast? NailStorm;
    internal int UsedNails;
    internal ComboAction State = input.Action;
    internal float Changed = at;
    internal float Extended = float.NegativeInfinity;
    internal Vector2 End = input.Position;
    internal int[]? Spear = input.Spear;
    internal bool Throwing(float now) => Spear is [.., > 0] && now - At <= SpearFlight.MaxMillis * .001f;
    internal bool Healed => State is ComboAction.Heal or ComboAction.HealFull;
    internal bool Storming => State is ComboAction.Storm or ComboAction.Extend;
    internal bool Binding => State == ComboAction.Bind;
    internal Vector2 Eye => State == ComboAction.StormEnd ? End : Start.Position;
    internal float Started => Start.EchoStart is { } start ? At - (Start.Time - start) : At;

    internal float EntryUntil(float? started) => Storming ? float.PositiveInfinity :
        State == ComboAction.StormEnd ? SilkCombo.EchoUntil(Changed, started) : float.NegativeInfinity;

    internal bool CanJoinBind(ComboCast other) =>
        Start.Action == ComboAction.Bind && other.Start.Action == ComboAction.Bind &&
        (Binding || Healed && other.At <= Changed + SilkCombo.BindTail) &&
        (other.Binding || other.Healed && At <= other.Changed + SilkCombo.BindTail);

    internal bool Is(ushort actor, ComboInput signal) =>
        Peer == actor && Start.Run == signal.Run && Start.Serial == signal.Serial;

    internal bool Apply(ComboInput signal) {
        if (signal.Time < Start.Time || State is ComboAction.Cancel or ComboAction.DartEnd or ComboAction.StormEnd ||
            Healed) return false;
        var when = At + (signal.Time - Start.Time);
        switch (signal.Action) {
            case ComboAction.Silk when !Used && Spear is [.., > 0] && signal.Spear is { } next &&
                signal.Time == Start.Time && signal.Right == Start.Right && signal.Position == Start.Position &&
                signal.LinkPair == Start.LinkPair && signal.EchoStart == Start.EchoStart &&
                next.Length > Spear.Length && next.AsSpan().StartsWith(Spear):
                Spear = next;
                return true;
            case ComboAction.Extend when Start.Action == ComboAction.Storm && when > Extended:
                Extended = when;
                break;
            case ComboAction.StormEnd when Start.Action == ComboAction.Storm:
                End = signal.Position;
                break;
            case ComboAction.Heal or ComboAction.HealFull when Start.Action == ComboAction.Bind:
            case ComboAction.Cancel:
                break;
            case ComboAction.DartEnd when Start.Action == ComboAction.Dart &&
                Vector2.DistanceSquared(Start.Position, signal.Position) <= 32f * 32f:
                End = signal.Position;
                break;
            default:
                return false;
        }
        State = signal.Action;
        Changed = when;
        return true;
    }
}

internal readonly record struct ComboPair(ComboCast A, ComboCast B, ComboForm Form, Vector2 Entry = default,
    Vector2 Eye = default, float FormedAt = 0f) {
    internal bool EchoTwin { get; init; }
    internal bool FoldEcho(float age) => EchoTwin && (!A.Storming || age >= SilkCombo.EchoTwinDuration);
    internal bool Cancelled => A.State == ComboAction.Cancel || B.State == ComboAction.Cancel ||
        Form == ComboForm.Cocoon && !A.CanJoinBind(B) ||
        Form == ComboForm.RuneSurge && !RuneSurge.Overlaps(A, B);
    internal bool Healed => A.Healed && B.Healed;
    internal int BlueMask => (A.State == ComboAction.HealFull ? 2 : 0) | (B.State == ComboAction.HealFull ? 1 : 0);

    internal ComboShow? TryBlock(ComboShow show, ushort peer, ComboInput claim) {
        if (Form != ComboForm.Cocoon || Cancelled || Healed || show.Form != Form || show.Phase != ComboPhase.Live ||
            show.Mask != 0 || claim.Action != ComboAction.Block || claim.CocoonToken != show.Token ||
            show.Token == Guid.Empty || show.First != A.Peer || show.Second != B.Peer ||
            show.FirstCast != A.Start.Serial || show.SecondCast != B.Start.Serial) return null;
        var cast = peer == A.Peer ? A : B;
        if (!cast.Is(peer, claim) || claim.Time < cast.Start.Time ||
            cast.At + (claim.Time - cast.Start.Time) < FormedAt) return null;
        return show with { Mask = peer == A.Peer ? 1 : 2 };
    }

    internal bool Grow => !EchoTwin && MathF.Abs(A.Extended - B.Extended) <= SilkCombo.Window;
    private const float FinishWindow = .3f;
    private const float FinishTimeout = FinishWindow + .25f;
    internal bool FinalWave => !EchoTwin && A.State == ComboAction.StormEnd && B.State == ComboAction.StormEnd &&
        MathF.Abs(A.Changed - B.Changed) <= FinishWindow;
    internal int EndedStorm => A.State == ComboAction.StormEnd ? 1 : B.State == ComboAction.StormEnd ? 2 : 0;
    internal bool StormWaitExpired(float now) =>
        A.State == ComboAction.StormEnd && now - A.Changed > FinishTimeout ||
        B.State == ComboAction.StormEnd && now - B.Changed > FinishTimeout;
}

internal readonly record struct StormContact(Guid Token, Vector2 Position) {
    internal const string Name = "Twin Storm Hit";
    internal const float Lifetime = .10f;

    internal CoopSaveUpdate Packet(ulong key, string scene, int visit, uint run, ulong revision, float now) => new() {
        Kind = CoopSaveUpdateKind.SilkCombo, Key = key, Scene = scene, Part = ComboWire.Result,
        PartnerKey = Token.ToString("N"), StateName = Name, Sequence = revision, PlayTime = now,
        Amounts = [visit, unchecked((int) run)], Values = [Position.X, Position.Y]
    };

    internal static bool Read(CoopSaveUpdate data, out StormContact contact) {
        contact = default;
        if (data.Part != ComboWire.Result || data.StateName != Name || data.TargetId == data.PlayerId ||
            data.TargetId == ComboWire.Self || data.Amounts.Count != 2 || data.Values is not [var x, var y] ||
            !float.IsFinite(x) || !float.IsFinite(y) || !Guid.TryParseExact(data.PartnerKey, "N", out var token) ||
            token == Guid.Empty) return false;
        contact = new(token, new(x, y));
        return true;
    }
}

internal struct PierceFlash {
    internal const float Duration = .085f;
    internal const float ConfirmationWindow = .18f;
    private float? _offset;

    internal float Age(float age) {
        _offset ??= age < ConfirmationWindow ? MathF.Max(0f, age - .025f) : 0f;
        return age - _offset.Value;
    }
}

internal sealed class PierceSpin {
    internal const float PathRadius = 1.65f;
    internal const float PassInterval = .1f;
    private int _nextPass;

    internal static float Boost(float speed) => speed + System.Math.Clamp(speed * .85f, -36f, 36f);

    internal int TakePass(float age) {
        if (!(age >= 0f && age < 3 * PassInterval)) return 0;
        var pass = (int) (age / PassInterval);
        if (pass < _nextPass) return 0;
        _nextPass = pass + 1;
        return pass == 0 ? 8 : 3;
    }

    internal const float Window = .54f;
    internal const float Radius = 1.9f;
    internal const float Margin = .38f;
    private const float Interval = .135f;
    private readonly Dictionary<int, (int Hits, float Next)> _contacts = [];

    internal static float Angle(float age) => 4f * MathF.PI * System.Math.Clamp(age / Window, 0f, 1f);

    internal int Damage(int id, float age) {
        if (!(age >= 0f && age < Window)) return 0;
        _contacts.TryGetValue(id, out var target);
        if (age < target.Next || target.Hits >= 3) return 0;
        return target.Hits == 2 ? 3 : 2;
    }

    internal void Confirm(int id, float age) {
        _contacts.TryGetValue(id, out var target);
        _contacts[id] = (target.Hits + 1, age + Interval);
    }
}

internal sealed class StormMotion(float started, float radius) {
    internal const float VortexRadius = 6f;
    internal static float ExtendVortex(float radius) => MathF.Min(radius + .75f, 8.25f);

    private ulong _lastContact;

    internal bool AcceptContact(ulong revision, float age) {
        if (revision <= _lastContact || !(age is >= 0f and < StormContact.Lifetime) ||
            !float.IsPositiveInfinity(_released)) return false;
        _lastContact = revision;
        return true;
    }

    private float _from = radius;
    private float _target = radius;
    private float _grown = float.NegativeInfinity;
    private float _released = float.PositiveInfinity;

    internal float Age(float now) => MathF.Max(0f, now - started);
    internal float GrowthAge(float now) => MathF.Max(0f, now - _grown);

    private static float Ease(float t) {
        t = System.Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    internal float Radius(float now) => _from + (_target - _from) * Ease(GrowthAge(now) / .075f);
    internal float Fold(float now) => Ease((now - _released) / .12f);
    internal float Opacity(float now) => 1f - Ease(Age(now) / .12f) * (1f - Fold(now)) * .94f;

    internal void Refresh(float now, float target, bool closing) {
        if (closing) _released = MathF.Min(_released, now);
        if (target <= _target || !float.IsPositiveInfinity(_released)) return;
        _from = Radius(now);
        _target = target;
        _grown = now;
    }
}

internal sealed class SilkCombo {
    internal static bool CrosscutEnabled => false;
    internal const float Window = .5f;
    internal const float BindTail = 1.5f;
    internal const float StormRadius = 2.5f;
    internal const float EchoDuration = .8f, EchoGrace = .45f, EchoTwinDuration = .46f;
    internal const float StormInterval = .28f;
    internal const float WebRadius = .065f;
    internal const float WebDuration = 3f;
    private readonly List<ComboCast> _casts = [];
    private readonly List<(ushort Peer, ComboInput Input, float At)> _early = [];
    private readonly Dictionary<ushort, float> _left = [];
    private readonly Dictionary<(ushort, ushort), float> _sever = [];
    private readonly List<ushort> _spentStorms = [];
    private readonly Dictionary<ushort, ulong> _latestStorm = [];
    private float _since;

    internal IReadOnlyList<ComboCast> Casts => _casts;

    internal static float EchoUntil(float ended, float? started) {
        var until = ended + EchoDuration;
        if (started is not { } start) return until;
        return start < until ? MathF.Max(until, start + EchoGrace) : float.NegativeInfinity;
    }

    internal ComboCast? EchoStorm(ushort peer, float now, float? started = null) {
        for (var i = _casts.Count - 1; i >= 0; i--) {
            var cast = _casts[i];
            if (cast.Peer == peer && !cast.Used && cast.State == ComboAction.StormEnd &&
                now >= cast.Changed && now < cast.EntryUntil(started)) return cast;
        }
        return null;
    }

    internal bool Superseded(ushort peer, ulong serial) =>
        _latestStorm.TryGetValue(peer, out var latest) && latest > serial;

    internal bool NoteStorm(ushort peer, ulong serial) {
        if (_latestStorm.TryGetValue(peer, out var latest) && serial <= latest) return false;
        _latestStorm[peer] = serial;
        _spentStorms.Remove(peer);
        foreach (var prior in _casts) {
            if (prior.Peer == peer && !prior.Used && prior.Start.Action == ComboAction.Storm &&
                prior.Start.Serial < serial) prior.State = ComboAction.Cancel;
        }
        return true;
    }

    internal bool CanEnterStorm(ushort peer, bool host = true) {
        if (!host) return !_spentStorms.Contains(peer);
        foreach (var cast in _casts) {
            if (cast.Peer == peer && !cast.Used && cast.Storming) return true;
        }
        return false;
    }

    internal void ObserveStormUse(ComboShow show, Func<ushort, bool> stillCasting) {
        if (show.LiveStorm) {
            NoteStorm(show.First, show.FirstCast);
            if (!show.FromEcho) NoteStorm(show.Second, show.SecondCast);
        }
        if (show.FromEcho) {
            if (show.LiveStorm && show.Mask == 0 && !Superseded(show.First, show.FirstCast)) Mark(show.First);
            return;
        }
        if (show.LinkedWeb || show.NailWeb || show.WebImpact || show.Phase != ComboPhase.Live || show.Form is not
            (ComboForm.Storm or ComboForm.Corridor or ComboForm.Pierce or ComboForm.Lance or ComboForm.StormGuard or
                ComboForm.RuneSurge or ComboForm.DoubleStitch or ComboForm.Web)) return;
        if (show.Form == ComboForm.RuneSurge) {
            if (show.Mask == 0 && show.Runes is not { Length: > 0 }) Mark(show.First);
            return;
        }
        if (show.Form == ComboForm.DoubleStitch) {
            Mark(show.Second);
            return;
        }
        Mark(show.First);
        Mark(show.Second);
        void Mark(ushort peer) {
            if (peer != ComboWire.Self && stillCasting(peer) && !_spentStorms.Contains(peer)) _spentStorms.Add(peer);
        }
    }

    internal void ReleaseStorms(Func<ushort, bool> stillCasting) {
        for (var i = _spentStorms.Count - 1; i >= 0; i--) {
            if (!stillCasting(_spentStorms[i])) _spentStorms.RemoveAt(i);
        }
    }

    internal void Clear(float now) {
        _casts.Clear();
        _early.Clear();
        _left.Clear();
        _sever.Clear();
        _spentStorms.Clear();
        _latestStorm.Clear();
        _since = now;
    }

    internal void Forget(ushort peer, float now) {
        _casts.RemoveAll(item => item.Peer == peer);
        _early.RemoveAll(item => item.Peer == peer);
        _spentStorms.Remove(peer);
        _latestStorm.Remove(peer);
        _left[peer] = now;
    }

    private void Expire(float now, Func<ushort, bool>? stillCasting = null, Func<ushort, bool>? stillBinding = null) {
        for (var i = _casts.Count - 1; i >= 0; --i) {
            var cast = _casts[i];
            if (cast.Start.Nails && now - cast.At <= DoubleStitch.Lifetime + 1f) continue;
            if (cast.State == ComboAction.StormEnd && now - cast.Changed <= EchoDuration + EchoGrace + 1f) continue;
            var lifetime = cast.Healed ? BindTail : Window;
            if (now - cast.Changed <= (cast.Used ? 6f : lifetime + 1f)) continue;
            if (!cast.Used && cast.Storming && (stillCasting == null || stillCasting(cast.Peer))) continue;
            if (!cast.Used && cast.Binding && (stillBinding == null || stillBinding(cast.Peer))) continue;
            _casts.RemoveAt(i);
        }
        for (var i = _early.Count - 1; i >= 0; --i) {
            if (now - _early[i].At > 1f) _early.RemoveAt(i);
        }
    }

    internal bool Accept(ushort peer, ComboInput input, float at, float now, SeenSilk? link = null) {
        if (input.EchoStart is { } start) {
            if (input.Action == ComboAction.Silk && input.Spear == null && !input.Stitch && !input.Rage && !input.Nails)
                input = input with { EchoStart = null };
            else if (!input.CanEcho || !float.IsFinite(start) || start < 0f ||
                !(start <= input.Time && start >= input.Time - EchoGrace)) return false;
        }
        if ((input.Stitch || input.Rage || input.Nails) &&
            (input.Action != ComboAction.Silk || input.Spear != null || input.Stitch && input.Rage ||
             input.Nails && (input.Stitch || input.Rage))) return false;
        if (input.Action == ComboAction.Block || !float.IsFinite(at) || at < _since || now - at is < -.1f or > 1f ||
            _left.TryGetValue(peer, out var left) && at <= left) return false;
        if (input.Spear is { } flight && (input.Action != ComboAction.Silk || !SpearFlight.Valid(flight) ||
            at + SpearFlight.Millis(flight[^1] == 0 ? flight[^2] : flight[^1]) * .001f > now + .1f)) return false;
        Expire(now);
        var wind = input.Action is ComboAction.Storm or ComboAction.Extend or ComboAction.StormEnd;
        if (wind && Superseded(peer, input.Serial)) return false;
        foreach (var prior in _casts) {
            if (prior.Is(peer, input)) return prior.Apply(input);
        }
        if (input.Action > ComboAction.Bind) {
            if (_early.Count >= 64) return false;
            if (wind) NoteStorm(peer, input.Serial);
            _early.Add((peer, input, at));
            return true;
        }
        if (_casts.Count >= 128) return false;
        foreach (var prior in _casts) {
            if (prior.Peer != peer || prior.Used) continue;
            if (!prior.Storming && !prior.Binding && !(prior.Healed && input.Action == ComboAction.Bind)) continue;
            if (prior.Start.Run == input.Run && prior.Start.Serial > input.Serial) return false;
            prior.State = ComboAction.Cancel;
        }
        if (wind) NoteStorm(peer, input.Serial);
        var cast = new ComboCast(peer, input, at);
        if (input.CanWeave && link is { } other && other.Peer != peer && input.LinkPair == other.Pair)
            cast.PendingWeb = other;
        _casts.Add(cast);
        for (var i = _early.Count - 1; i >= 0; --i) {
            var early = _early[i];
            if (!cast.Is(early.Peer, early.Input)) continue;
            cast.Apply(early.Input);
            _early.RemoveAt(i);
        }
        return true;
    }

    internal ComboShow? TakeLinkedWeb(Func<ushort, SeenSilk?> current) {
        foreach (var cast in _casts) {
            if (cast.PendingWeb is not { } link) continue;
            cast.PendingWeb = null;
            if (cast.Used || cast.State == ComboAction.Cancel || current(cast.Peer) != link) continue;
            cast.WoveWeb = true;
            if (cast.Start.Action == ComboAction.Silk && cast.Spear == null && !cast.Start.Stitch &&
                !cast.Start.Rage && !cast.Start.Nails)
                cast.Used = true;
            return ComboShow.Empower(cast, link);
        }
        return null;
    }

    internal ComboPair? PairNail(ushort peer, NailContact hit, float at, Vector2 centre,
        Func<ushort, ushort, ComboLink> link, Func<ComboCast, Vector2?> windEye, out bool waiting) {
        waiting = false;
        if (hit.Index is < 1 or > 3 || !float.IsFinite(at)) return null;
        foreach (var nails in _casts) {
            if (nails.Peer != peer || !nails.Start.Nails || nails.Start.Run != hit.Run || nails.Start.Serial != hit.Serial)
                continue;
            if (nails.State == ComboAction.Cancel || at < nails.At || at - nails.At > DoubleStitch.Lifetime ||
                (nails.UsedNails & (1 << hit.Index)) != 0) return null;
            ComboCast? best = null;
            var eye = default(Vector2);
            var linked = false;
            waiting = nails.NailStorm == null;
            foreach (var storm in _casts) {
                if (storm.Peer == peer || !storm.Storming || at < storm.At ||
                    (nails.NailStorm != null ? storm != nails.NailStorm : storm.Used)) continue;
                waiting = false;
                var relation = link(peer, storm.Peer);
                if (relation == ComboLink.Blocked || windEye(storm) is not { } point ||
                    !DoubleStitch.Flanks(hit, centre, point)) continue;
                var paired = relation == ComboLink.Linked;
                if (best != null && (paired != linked ? linked :
                    Vector2.DistanceSquared(hit.Point, point) >= Vector2.DistanceSquared(hit.Point, eye))) continue;
                best = storm;
                eye = point;
                linked = paired;
            }
            if (best == null) return null;
            nails.Used = best.Used = true;
            nails.NailStorm = best;
            nails.UsedNails |= 1 << hit.Index;
            return new(nails, best, ComboForm.DoubleStitch, eye);
        }
        waiting = true;
        return null;
    }

    internal ComboPair? Match(float now, bool web, Func<ushort, ushort, ComboLink> link,
        Func<ushort, bool>? stillCasting = null, Func<ushort, bool>? stillBinding = null,
        Func<ComboCast, ComboCast, Vector2, bool>? lanceOpen = null,
        Func<ComboCast, ComboCast, bool>? guardOpen = null,
        Func<ComboCast, ComboCast, bool>? runeOpen = null,
        Func<ComboCast, ComboCast, ComboLink>? echoLink = null,
        Func<ushort, ushort, float>? bindDistanceSquared = null) {
        Expire(now, stillCasting, stillBinding);
        ComboPair? best = null;
        var bestRank = -1;
        var nearest = float.PositiveInfinity;
        for (var i = 0; i < _casts.Count; i++) {
            var a = _casts[i];
            if (a.Used || a.State == ComboAction.Cancel) continue;
            for (var j = i + 1; j < _casts.Count; j++) {
                var b = _casts[j];
                if (b.Used || b.State == ComboAction.Cancel || a.Peer == b.Peer) continue;
                var together = MathF.Abs(a.At - b.At) <= Window;
                var guard = a.Start.Stitch && b.Storming || b.Start.Stitch && a.Storming;
                var rage = a.Start.Rage && b.Start.Action == ComboAction.Storm ||
                    b.Start.Rage && a.Start.Action == ComboAction.Storm;
                var twins = a.Start.Action == ComboAction.Storm && b.Start.Action == ComboAction.Storm;
                var binds = a.Start.Action == ComboAction.Bind && b.Start.Action == ComboAction.Bind;
                if (binds && a.BindChecked && b.BindChecked && (a.Healed || b.Healed)) continue;
                if (!together && !guard && !rage && !binds && !twins &&
                    !((a.State == ComboAction.DartEnd || a.Spear != null) && b.Start.Action == ComboAction.Storm) &&
                    !((b.State == ComboAction.DartEnd || b.Spear != null) && a.Start.Action == ComboAction.Storm)) continue;
                var echoTwin = twins && !(a.Storming && b.Storming);
                var (wind, echo) = a.Storming ? (a, b) : (b, a);
                if (echoTwin && (!wind.Storming || wind.At < echo.Changed ||
                    wind.At >= echo.EntryUntil(wind.Started) || HasLivePartner(wind, link))) continue;
                var distance = echoTwin ? Vector2.DistanceSquared(wind.Start.Position, echo.End) :
                    binds && bindDistanceSquared != null ? bindDistanceSquared(a.Peer, b.Peer) :
                    Vector2.DistanceSquared(a.Start.Position, b.Start.Position);
                var relation = echoTwin && echoLink != null ? echoLink(wind, echo) : link(a.Peer, b.Peer);
                var paired = relation == ComboLink.Linked;
                if (relation == ComboLink.Blocked) continue;
                var entry = default(Vector2);
                var eye = default(Vector2);
                ComboForm? candidate;
                if (guard && CanGuard(a, b, now, distance, paired, guardOpen)) candidate = ComboForm.StormGuard;
                else if (rage && RuneSurge.CanPair(a, b, distance, paired, runeOpen)) candidate = ComboForm.RuneSurge;
                else candidate = Select(a, b, distance, paired, web && together && !a.Throwing(now) && !b.Throwing(now),
                    lanceOpen, out entry, out eye);
                if (candidate is not { } form) continue;
                if (form == ComboForm.Web && (a.WoveWeb || b.WoveWeb || a.PendingWeb != null || b.PendingWeb != null))
                    continue;
                if (form is ComboForm.Pierce or ComboForm.Lance) {
                    var source = a.Start.Action == ComboAction.Storm ? b : a;
                    distance = Vector2.DistanceSquared(source.Start.Position, eye);
                }
                var rank = (paired ? 3 : 0) + (form switch { ComboForm.Cross => 2, ComboForm.Web => 0, _ => 1 });
                if (rank < bestRank || rank == bestRank && distance >= nearest) continue;
                if (CrosscutEnabled && form == ComboForm.Pierce && !paired &&
                    AwaitCross(a.State == ComboAction.DartEnd ? a : b, now, link)) continue;
                if (form == ComboForm.Sever && _sever.TryGetValue(Key(a, b), out var until) &&
                    MathF.Max(a.At, b.At) < until) continue;
                best = echoTwin ? new ComboPair(wind, echo, form, Eye: echo.End) { EchoTwin = true } :
                    new ComboPair(a, b, form, entry, eye, now);
                bestRank = rank;
                nearest = distance;
            }
        }
        if (best == null) {
            foreach (var cast in _casts) {
                if (cast.Start.Action == ComboAction.Bind) cast.BindChecked = true;
            }
        } else if (best is { } pair) {
            if (pair.Form == ComboForm.Web && (pair.A.Start.Nails || pair.B.Start.Nails)) {
                pair.A.WoveWeb = pair.B.WoveWeb = true;
                pair.A.Used = !pair.A.Start.Nails && !pair.A.Storming;
                pair.B.Used = !pair.B.Start.Nails && !pair.B.Storming;
            } else {
                pair.A.Used = pair.B.Used = true;
            }
            if (pair.Form == ComboForm.Sever)
                _sever[Key(pair.A, pair.B)] = MathF.Max(pair.A.At, pair.B.At) + 4f;
        }
        return best;
    }

    private bool HasLivePartner(ComboCast wind, Func<ushort, ushort, ComboLink> link) {
        foreach (var other in _casts) {
            if (wind.Peer != other.Peer && !other.Used && other.Storming &&
                link(wind.Peer, other.Peer) != ComboLink.Blocked) return true;
        }
        return false;
    }

    private static bool CanGuard(ComboCast a, ComboCast b, float now, float distance, bool linked,
        Func<ComboCast, ComboCast, bool>? guardOpen) {
        var (wind, stitch) = a.Storming ? (a, b) : (b, a);
        return wind.At <= stitch.At && now - stitch.At < StormGuard.Window &&
            (distance <= 36f || linked && stitch.Start.LinkPair.HasValue) &&
            guardOpen?.Invoke(wind, stitch) != false;
    }

    private bool AwaitCross(ComboCast dart, float now, Func<ushort, ushort, ComboLink> link) {
        if (now - dart.Changed >= .05f) return false;
        var right = dart.End.X > dart.Start.Position.X;
        foreach (var other in _casts) {
            if (other.Used || other.State != ComboAction.Dart || other.Peer == dart.Peer ||
                other.Start.Right == right || other.At > dart.Changed || MathF.Abs(other.At - dart.At) > Window ||
                MathF.Abs(other.Start.Position.Y - dart.End.Y) > .65f ||
                (other.Start.Position.X > dart.Start.Position.X) != right) continue;
            if (link(dart.Peer, other.Peer) != ComboLink.Blocked) return true;
        }
        return false;
    }

    private static (ushort, ushort) Key(ComboCast a, ComboCast b) =>
        a.Peer < b.Peer ? (a.Peer, b.Peer) : (b.Peer, a.Peer);

    private static ComboForm? Select(ComboCast a, ComboCast b, float distance, bool linked, bool web,
        Func<ComboCast, ComboCast, Vector2, bool>? lanceOpen, out Vector2 entry, out Vector2 eye) {
        entry = eye = default;
        var x = a.Start;
        var y = b.Start;
        if (x.Action == ComboAction.Bind || y.Action == ComboAction.Bind) {
            return distance <= 36f && a.CanJoinBind(b) ? ComboForm.Cocoon : null;
        }
        if (x.Action == ComboAction.Dash || y.Action == ComboAction.Dash) {
            return x.Action == y.Action && web && linked && x.Right != y.Right &&
                (x.Right ? x.Position.X > y.Position.X : x.Position.X < y.Position.X) ? ComboForm.Sever : null;
        }
        if (x.Action == ComboAction.Storm && y.Action == ComboAction.Storm)
            return distance <= 36f ? ComboForm.Storm : ComboForm.Corridor;
        if (a.Spear != null || b.Spear != null) {
            var (spear, storm) = a.Spear != null ? (a, b) : (b, a);
            if (storm.Start.Action == ComboAction.Storm && SpearFlight.Enters(spear, storm, out entry) &&
                lanceOpen?.Invoke(spear, storm, entry) != false) {
                eye = SpearFlight.EntryEye(spear, storm, entry);
                return ComboForm.Lance;
            }
        }
        if (x.Action == ComboAction.Dart || y.Action == ComboAction.Dart) {
            if (x.Action == ComboAction.Dart && a.State != ComboAction.DartEnd ||
                y.Action == ComboAction.Dart && b.State != ComboAction.DartEnd) return null;
            if (CrosscutEnabled && x.Action == y.Action &&
                Intersection(x.Position, a.End, y.Position, b.End, out _, out _))
                return ComboForm.Cross;
            var (dart, storm) = x.Action == ComboAction.Dart ? (a, b) : (b, a);
            if (storm.Start.Action == ComboAction.Storm && EntersStorm(dart, storm, out entry, out eye))
                return ComboForm.Pierce;
        }
        return web ? ComboForm.Web : null;
    }

    private static bool EntersStorm(ComboCast dart, ComboCast storm, out Vector2 entry, out Vector2 eye) {
        entry = default;
        eye = storm.Start.Position;
        var duration = dart.Changed - dart.At;
        if (duration <= 0f) return false;
        bool Crosses(Vector2 centre, float start, float until, out Vector2 point) {
            point = default;
            var from = MathF.Max(0f, (start - dart.At) / duration);
            var to = MathF.Min(1f, (until - dart.At) / duration);
            return from < to && ThroughStorm(Vector2.Lerp(dart.Start.Position, dart.End, from),
                Vector2.Lerp(dart.Start.Position, dart.End, to), centre, out point);
        }
        var until = storm.EntryUntil(dart.Started);
        if (storm.Storming || storm.End == eye) return Crosses(eye, storm.At, until, out entry);
        if (Crosses(eye, storm.At, storm.Changed, out entry)) return true;
        eye = storm.End;
        return Crosses(eye, storm.Changed, until, out entry);
    }

    internal static bool ThroughStorm(Vector2 a, Vector2 b, Vector2 centre, out Vector2 entry) {
        entry = default;
        var delta = b - a;
        var length = delta.Length();
        if (length < .01f) return false;
        var direction = delta / length;
        var along = Vector2.Dot(centre - a, direction);
        var chord = StormRadius * StormRadius - Vector2.DistanceSquared(a + along * direction, centre);
        if (chord <= 0f) return false;
        var half = MathF.Sqrt(chord);
        var begin = MathF.Max(0f, along - half);
        if (MathF.Min(length, along + half) - begin < .0001f) return false;
        entry = a + begin * direction;
        return true;
    }

    internal static bool Intersection(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 left, out Vector2 right) {
        left = right = default;
        var u = b - a;
        var v = d - c;
        if (u.LengthSquared() < .01f || v.LengthSquared() < .01f) return false;
        static float Cross(Vector2 x, Vector2 y) => x.X * y.Y - x.Y * y.X;
        var denom = Cross(u, v);
        if (MathF.Abs(denom) > .001f * u.Length() * v.Length()) {
            var t = Cross(c - a, v) / denom;
            var s = Cross(c - a, u) / denom;
            if (t is < 0f or > 1f || s is < 0f or > 1f) return false;
            left = right = a + t * u;
            return true;
        }
        if (Vector2.Dot(u, v) >= 0f || MathF.Abs(Cross(c - a, u)) > .65f * u.Length()) return false;
        var from = MathF.Max(0f, Vector2.Dot(d - a, u) / u.LengthSquared());
        var to = MathF.Min(1f, Vector2.Dot(c - a, u) / u.LengthSquared());
        if (from > to) return false;
        left = a + from * u;
        right = a + to * u;
        return true;
    }
}
