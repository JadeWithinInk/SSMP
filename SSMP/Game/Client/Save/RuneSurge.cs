using System;
using System.Collections.Generic;
using System.Numerics;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal readonly record struct RunePoint(Vector2 Point, float At);
internal readonly record struct RuneReport(Guid Token, ulong Serial, RunePoint[] Points) {
    internal const string Name = "Rune Blasts";

    internal CoopSaveUpdate Packet(ulong key, string room, int visit, uint run, float now) {
        var packet = new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.SilkCombo, Key = key, Scene = room, Part = ComboWire.Input,
            PartCount = ushort.MaxValue, StateName = Name, PartnerKey = Token.ToString("N"),
            Sequence = Serial, Amounts = [visit, unchecked((int) run)], PlayTime = now
        };
        RuneSurge.Append(packet.Values, Points);
        return packet;
    }

    internal static bool Read(CoopSaveUpdate packet, out RuneReport report) {
        report = default;
        if (packet.Part != ComboWire.Input || packet.PartCount != ushort.MaxValue || packet.StateName != Name ||
            packet.Sequence == 0 || packet.Amounts.Count != 2 || packet.Values.Count == 0 ||
            !Guid.TryParseExact(packet.PartnerKey, "N", out var token) || token == Guid.Empty ||
            !RuneSurge.ReadPoints(packet.Values, 0, false, out var points)) return false;
        report = new(token, packet.Sequence, points);
        return true;
    }

    internal bool Matches(ComboShow show, ushort sender, float elapsed) =>
        show.Form == ComboForm.RuneSurge && show.Phase == ComboPhase.Live && sender == show.Second &&
        show.SecondCast == Serial && show.Token == Token && Points is { Length: > 0 and <= RuneSurge.MaxPoints } &&
        elapsed < RuneSurge.Wait && Points[^1].At <= elapsed + .2f &&
        RuneSurge.Extends(show.Runes, Points);
}

internal static class RuneSurge {
    internal const string Clip = "Silk Bomb Antic";
    internal const int MaxPoints = 9, MaxRunes = 6;
    internal const float Wait = 5f, Reach = 17f, Range = 11.85f, Rim = 4.38f;
    internal const int Pull = 29, Spin = 40, Collapse = 17, Pause = 6;
    internal const int Vent = Pull + Spin + Collapse + Pause;
    internal const float Duration = (Vent + 62f) / 60f;

    internal static bool CancelWatch(bool started, ComboPhase? phase) =>
        phase == ComboPhase.Live || !started && phase == null;

    internal static bool Overlaps(ComboCast a, ComboCast b) {
        var (wind, rage) = a.Start.Rage ? (b, a) : (a, b);
        return wind.At <= rage.At && (wind.Storming || wind.State == ComboAction.StormEnd && wind.Changed > rage.At);
    }

    internal static bool CanPair(ComboCast a, ComboCast b, float distance, bool linked,
        Func<ComboCast, ComboCast, bool>? allowed) {
        var (wind, rage) = a.Start.Rage ? (b, a) : (a, b);
        return Overlaps(wind, rage) && (distance <= 36f || linked && rage.Start.LinkPair.HasValue) &&
            allowed?.Invoke(wind, rage) != false;
    }

    internal static void Append(List<float> data, RunePoint[] points) {
        foreach (var mark in points) {
            data.Add(mark.Point.X);
            data.Add(mark.Point.Y);
            data.Add(mark.At);
        }
    }

    internal static bool ReadPoints(List<float> values, int offset, bool burst, out RunePoint[] points) {
        points = [];
        var size = values.Count - offset;
        if (size < 0 || size % 3 != 0 || size > 3 * (burst ? MaxRunes : MaxPoints)) return false;
        var result = new RunePoint[size / 3];
        for (var i = 0; i < result.Length; i++) {
            var x = values[offset++];
            var y = values[offset++];
            var at = values[offset++];
            if (!float.IsFinite(x) || !float.IsFinite(y) || !(at >= 0f && at < Wait) ||
                !burst && i > 0 && at < result[i - 1].At) return false;
            result[i] = new(new(x, y), at);
        }
        points = result;
        return true;
    }

    internal static bool ReadShow(List<float> data, ComboShow show, out RunePoint[] points) {
        points = [];
        var burst = show.Phase == ComboPhase.Burst;
        if (show.Mask is not (0 or 1) || show.Radius != Range || show.C.X is < 0f or > Wait ||
            !ReadPoints(data, 10, burst, out points)) return false;
        if (show.Phase == ComboPhase.Stop) return true;
        if (!burst) {
            foreach (var point in points) {
                if (Vector2.DistanceSquared(point.Point, show.B) > 32f * 32f || point.At > show.C.X + .2f)
                    return false;
            }
            return show.Duration == Wait && show.C.Y == 0f;
        }
        if (points.Length == 0 || show.Duration != Duration || show.C.Y < 0f || show.C.Y >= Vent / 60f)
            return false;
        foreach (var p in points) {
            if (Vector2.DistanceSquared(p.Point, show.A) > Reach * Reach || p.At > show.C.X) return false;
        }
        return true;
    }

    internal static bool Extends(RunePoint[]? before, RunePoint[] next) =>
        before == null || next.Length > before.Length && next.AsSpan().StartsWith(before);

    internal static bool Follows(ComboShow prior, ComboShow next) {
        if (prior.Form != ComboForm.RuneSurge || next.Form != prior.Form || next.Token != prior.Token ||
            next.First != prior.First || next.Second != prior.Second || next.FirstCast != prior.FirstCast ||
            next.SecondCast != prior.SecondCast || next.B != prior.B) return false;
        if (next.Phase == ComboPhase.Stop) return true;
        if (prior.Phase == ComboPhase.Burst)
            return next.Phase == ComboPhase.Burst && prior.Mask == 0 && next.Mask == 1 && prior.C.X == next.C.X;
        if (prior.Phase != ComboPhase.Live || next.Mask < prior.Mask ||
            prior.Mask == 1 && prior.A != next.A) return false;
        return next.Phase == ComboPhase.Burst || next.Mask > prior.Mask ||
            next.Runes is { } points && Extends(prior.Runes, points);
    }

    internal static bool CanRecall(RunePoint[]? points, float elapsed) =>
        points is { Length: > 0 } && elapsed + .0001f >= MathF.Max(points[0].At + .7f, points[^1].At + .1f);

    internal static RunePoint[] Select(RunePoint[] points, Vector2 eye) {
        var chosen = new List<RunePoint>(MaxRunes);
        while (chosen.Count < MaxRunes) {
            var best = -1;
            var distance = 0f;
            for (var i = 0; i < points.Length; i++) {
                var p = points[i].Point;
                if (Vector2.DistanceSquared(p, eye) > Reach * Reach) continue;
                var nearest = float.PositiveInfinity;
                foreach (var other in chosen) nearest = MathF.Min(nearest, Vector2.DistanceSquared(p, other.Point));
                if (nearest <= distance) continue;
                distance = nearest;
                best = i;
            }
            if (best < 0) break;
            chosen.Add(points[best]);
        }
        chosen.Sort((a, b) => Angle(a.Point - eye).CompareTo(Angle(b.Point - eye)));
        return chosen.ToArray();
    }

    private static float Angle(Vector2 vector) => MathF.Atan2(vector.Y, vector.X);

    internal static float Offset(RunePoint[] points, Vector2 eye) {
        if (points.Length == 0) return 0f;
        var total = 0f;
        for (var i = 0; i < points.Length; ++i) {
            total += Angle(points[i].Point - eye) - i * 2f * MathF.PI / points.Length;
        }
        return total / points.Length;
    }

    internal static (float Radius, float Angle) Motion(float frame) {
        var spin = System.Math.Clamp((frame - Pull) / Spin, 0f, 1f);
        var collapse = System.Math.Clamp((frame - Pull - Spin) / Collapse, 0f, 1f);
        var angle = spin * (2f * MathF.PI);
        angle += 2.02f * collapse * collapse - .15f * MathF.Sin(angle);
        var radius = Rim * (1f - collapse * collapse * (3f - 2f * collapse)) + .16f * collapse;
        if (frame >= Vent) {
            var wave = System.Math.Clamp((frame - Vent) / 14f, 0f, 1f);
            radius = Range * (1f - MathF.Pow(1f - wave, 2.35f));
        }
        return (radius, angle);
    }

    internal static int Damage(int count) => count <= 0 ? 0 : 12 + 2 * System.Math.Min(MaxRunes, count);
}

internal sealed class RuneWave {
    private readonly HashSet<int> _hit = [];
    private float _reach;
    internal bool Advance(float frame, float radius) {
        if (frame < RuneSurge.Vent || radius <= _reach || _reach >= RuneSurge.Range) return false;
        _reach = radius;
        return true;
    }

    internal bool Enter(int owner) => _hit.Add(owner);
}
