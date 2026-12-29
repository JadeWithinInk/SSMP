using System;
using System.Collections.Generic;
using System.Numerics;

namespace SSMP.Game.Client.Save;

internal static class SpiralLance {
    internal const float Radius = .68f;
    internal const float AngleLimit = 25f;
    internal const float Reach = 30f;
    internal const float Focus = .1165f;
    internal const float Interval = .05f;
    internal const float Lifetime = 1.25f;
    private const float Speed = 150f;

    internal static Vector2 Origin(Vector2 start, Vector2 storm) =>
        new(storm.X, start.Y + .7f * (storm.Y - start.Y));

    internal static int Damage(int power, int step) {
        var first = (int) MathF.Round(power * (8f / 33f));
        var cut = (int) MathF.Round(power * (5f / 33f));
        return step switch {
            0 => first,
            1 or 2 => cut,
            3 => power - first - 2 * cut,
            _ => 0
        };
    }

    internal static LanceTravel Sample(float age, float range, LanceState state) {
        var lead = MathF.Min(1.68f, range * .175f);
        var drive = age - Focus;
        if (state.Steps > 0) {
            var pause = (state.Drilling ? age : state.Released) - state.Inserted;
            var remaining = (range - state.Pin) / Speed;
            var after = state.Drilling ? 0f : MathF.Max(0f, age - state.Released);
            return new(drive - pause, state.Inserted - Focus + remaining,
                MathF.Min(range, state.Pin + after * Speed), pause);
        }
        var duration = MathF.Max(.033f, (range - lead) / (.885f * Speed));
        var fraction = System.Math.Clamp(drive / duration, 0f, 1f);
        var advance = fraction < .23f ? .5f * fraction * fraction / .23f : fraction - .115f;
        return new(drive, duration, lead + (range - lead) * advance / .885f, 0f);
    }
}

internal readonly record struct LanceTravel(float Drive, float Duration, float Tip, float Pause);

internal readonly record struct LanceState(float Span, bool Locked, bool Solid) {
    internal float Age { get; init; }
    internal float Inserted { get; init; }
    internal float Pin { get; init; }
    internal float Pulse { get; init; }
    internal int Steps { get; init; }
    internal float Released { get; init; }
    internal Vector2? Pass { get; init; }
    internal bool Drilling => Steps > 0 && Released == 0f;

    internal float PlaybackStartAge(float latency) =>
        Locked && Age == 0f ? -MathF.Min(latency, 1f / 60f) : Age + latency;

    internal bool Due(float age) => Drilling && age + .0001f >= Inserted + Steps * SpiralLance.Interval;

    internal bool Follows(LanceState prior) =>
        Span == prior.Span && Locked == prior.Locked && Solid == prior.Solid &&
        Age >= prior.Age && Steps >= prior.Steps && Pulse >= prior.Pulse &&
        (prior.Steps == 0 || Inserted == prior.Inserted && Pin == prior.Pin) &&
        (prior.Released == 0 || Released == prior.Released && Steps == prior.Steps);

    internal LanceState Strike(float age, float pin) {
        if (Steps > 0 && !Due(age)) return this;
        return this with {
            Age = age,
            Inserted = Steps == 0 ? age : Inserted,
            Pin = Steps == 0 ? pin : Pin,
            Pulse = age,
            Steps = Steps + 1,
            Released = Steps == 3 ? age : 0f,
            Pass = null
        };
    }

    internal LanceState Release(float age) =>
        Drilling ? this with { Age = age, Released = age, Pass = null } : this;

    internal void Append(List<float> values) {
        values.Add(Span);
        values.Add((Locked ? 1 : 0) + (Solid ? 2 : 0));
        values.Add(Age);
        values.Add(Inserted);
        values.Add(Pin);
        values.Add(Pulse);
        values.Add(Steps);
        values.Add(Released);
        if (Pass is { } point) {
            values.Add(point.X);
            values.Add(point.Y);
        }
    }

    internal static bool Read(List<float> values, ComboShow show, out LanceState state) {
        state = default;
        if (values.Count is not (18 or 20) || show.Mask != 0 || show.Phase == ComboPhase.Burst ||
            show.Radius != SpiralLance.Radius || show.Duration != SpiralLance.Lifetime ||
            values[10] is <= 0f or > 30f || values[11] is not (0f or 1f or 2f or 3f) ||
            values[16] is not (0f or 1f or 2f or 3f or 4f)) return false;
        var origin = SpiralLance.Origin(show.A, show.B);
        var path = show.D - origin;
        var range = path.Length();
        var gap = origin.X - show.A.X;
        if (range < .01f || range + MathF.Abs(gap) > SpiralLance.Reach + .01f ||
            gap * path.X <= 0f || MathF.Abs(path.Y) > range * .423f ||
            Vector2.DistanceSquared(show.B, show.C) > 6.26f) return false;
        var flags = (int) values[11];
        var value = new LanceState(values[10], (flags & 1) != 0, (flags & 2) != 0) {
            Age = values[12], Inserted = values[13], Pin = values[14], Pulse = values[15],
            Steps = (int) values[16], Released = values[17],
            Pass = values.Count == 20 ? new Vector2(values[18], values[19]) : null
        };
        if (value.Age < 0f || value.Age >= show.Duration || value.Pin < 0 || value.Pin > range + .001f ||
            value.Inserted > value.Pulse || value.Pulse > value.Age ||
            value.Released != 0 && (value.Released < value.Pulse || value.Released > value.Age) ||
            value.Pass is { } hit && (value.Age < SpiralLance.Focus ||
                Vector2.DistanceSquared(hit, origin) > (range + 1f) * (range + 1f))) return false;
        if (value.Steps == 0) {
            if (value.Inserted != 0 || value.Pin != 0 || value.Pulse != 0 || value.Released != 0) return false;
        } else if (!value.Locked || value.Inserted < SpiralLance.Focus ||
            value.Pulse + .0001f < value.Inserted + (value.Steps - 1) * SpiralLance.Interval ||
            value.Steps == 4 && value.Drilling) return false;
        state = value;
        return true;
    }
}
