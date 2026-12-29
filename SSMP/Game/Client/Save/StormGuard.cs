using System;
using System.Numerics;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal enum GuardSignal { Contact, Confirm, Slash, Catch, Abort, Denied }

internal readonly record struct StormReport(Guid Token, ulong Serial, GuardSignal Signal, ParryEnemy Enemy,
    Vector2 Point) {
    internal const string Name = "Storm Guard";

    internal CoopSaveUpdate Packet(ulong key, string room, int visit, uint run, float time) => new() {
        Kind = CoopSaveUpdateKind.SilkCombo, Key = key, Scene = room,
        Part = Signal == GuardSignal.Denied ? ComboWire.Result : ComboWire.Input,
        StateName = Name, PartnerKey = Token.ToString("N"), PartCount = ushort.MaxValue, Sequence = Serial,
        PlayTime = time, ObjectPath = Enemy.Path ?? "", Values = [Point.X, Point.Y],
        Amounts = [visit, unchecked((int) run), (int) Signal, Enemy.Sets, unchecked((int) Enemy.Deaths),
            unchecked((int) (Enemy.Deaths >> 32))]
    };

    internal static bool Read(CoopSaveUpdate data, out StormReport report) {
        report = default;
        if (data.PartCount != ushort.MaxValue || data.StateName != Name ||
            data.Sequence == 0 || !Guid.TryParseExact(data.PartnerKey, "N", out var token) || token == Guid.Empty ||
            data.Values is not [var x, var y] || !float.IsFinite(x) || !float.IsFinite(y) ||
            data.Amounts is not [_, _, >= 0 and <= (int) GuardSignal.Denied, >= 0 and <= ushort.MaxValue, var lo, var hi])
            return false;
        var signal = (GuardSignal) data.Amounts[2];
        if (data.Part != (signal == GuardSignal.Denied ? ComboWire.Result : ComboWire.Input)) return false;
        ParryEnemy enemy = default;
        if (signal == GuardSignal.Contact) {
            if (data.ObjectPath.Length is 0 or > 1024) return false;
            enemy = new(data.ObjectPath, (ushort) data.Amounts[3], unchecked((uint) lo | ((ulong) hi << 32)));
        } else if (data.ObjectPath.Length != 0 || data.Amounts[3] != 0 || lo != 0 || hi != 0) return false;
        report = new(token, data.Sequence, signal, enemy, new(x, y));
        return true;
    }
}

internal static class StormGuard {
    internal const float Window = .8f;
    internal const float BurstTime = 2.25f;
    internal const int Clash = 1, Confirmed = 2, Slash = 3, Catch = 4, Final = 7;

    internal static bool? ShieldResult(ComboShow show) {
        if (show.Phase != ComboPhase.Burst || show.Mask != 1) return false;
        return show.GuardBeat >= Confirmed ? true : null;
    }

    internal static bool Valid(ComboShow show) {
        if (show.Form != ComboForm.StormGuard) return false;
        if (show.Phase == ComboPhase.Stop) return show.Mask == 0 && show.GuardBeat == 0;
        if (show.Phase == ComboPhase.Live)
            return show.Mask == 0 && show.GuardBeat == 0 && show.Duration == Window &&
                show.C.X is >= 0f and < Window;
        return show.Phase == ComboPhase.Burst && show.Mask is 1 or 2 &&
            show.GuardBeat is >= Clash and <= Final && show.Duration == BurstTime;
    }

    internal static bool SamePair(ComboShow a, ComboShow b) =>
        a.Token == b.Token && a.Form == ComboForm.StormGuard && b.Form == ComboForm.StormGuard &&
        a.First == b.First && a.Second == b.Second && a.FirstCast == b.FirstCast && a.SecondCast == b.SecondCast;

    internal static bool Follows(ComboShow prior, ComboShow next) =>
        SamePair(prior, next) && Valid(next) && prior.Phase != ComboPhase.Stop &&
        (next.Phase == ComboPhase.Stop || next.GuardBeat > prior.GuardBeat &&
            (prior.Mask == 0 || next.Mask == prior.Mask));

    internal static ComboShow? Counter(ComboShow guard, StormReport report, ushort peer, float age, Vector2 target) {
        if (guard.Phase != ComboPhase.Live || !Valid(guard) || report.Signal != GuardSignal.Contact ||
            report.Token != guard.Token || !(age >= 0f && age < Window)) return null;
        var wind = peer == guard.First;
        if (!wind && peer != guard.Second || report.Serial != (wind ? guard.FirstCast : guard.SecondCast))
            return null;
        return guard with {
            Phase = ComboPhase.Burst,
            GuardBeat = wind ? Clash : Confirmed,
            Mask = wind ? 1 : 2,
            C = report.Point,
            D = target,
            Duration = BurstTime
        };
    }

    internal static ComboShow? Advance(ComboShow current, StormReport report, ushort peer) {
        if (current.Phase != ComboPhase.Burst || report.Token != current.Token || current.Second != peer ||
            report.Serial != current.SecondCast || !Valid(current)) return null;
        return report.Signal switch {
            GuardSignal.Confirm when current.GuardBeat == Clash => current with { GuardBeat = Confirmed },
            GuardSignal.Slash when current.GuardBeat is Clash or Confirmed => current with { GuardBeat = Slash },
            GuardSignal.Catch when current.GuardBeat is Clash or Confirmed or Slash &&
                Vector2.DistanceSquared(report.Point, current.B) <= 16f * 16f =>
                current with { GuardBeat = Catch, C = report.Point },
            _ => null
        };
    }

    internal static float CutStartAge(float delay) => delay < .225f ? MathF.Min(delay, 1f / 60f) : delay;

    internal static int NextDamage(int beat, float age) => beat switch {
        Catch when age >= .1499f => 4,
        Catch + 1 when age >= .1999f => 4,
        Catch + 2 when age >= .2499f => 10,
        _ => 0
    };
}
