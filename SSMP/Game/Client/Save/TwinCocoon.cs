using System;
using System.Collections.Generic;

namespace SSMP.Game.Client.Save;

internal readonly record struct CocoonCrack(float At, float Radius) {
    internal const float Duration = .31f;

    internal bool Carries(ComboShow prior, ComboShow next, float now) =>
        prior is { Form: ComboForm.Cocoon, Phase: ComboPhase.Live, Mask: 1 or 2 } &&
        next is { Form: ComboForm.Cocoon, Phase: ComboPhase.Burst } &&
        prior.Token == next.Token && prior.Mask == next.CocoonBlock &&
        prior.First == next.First && prior.Second == next.Second &&
        prior.FirstCast == next.FirstCast && prior.SecondCast == next.SecondCast &&
        now - At is >= 0f and < Duration;
}

internal readonly record struct CocoonClaim(Guid Token, ulong Serial, int Side, float At) {
    internal bool? Result(ComboShow show) {
        if (show.Form != ComboForm.Cocoon || show.Token != Token ||
            (Side == 1 ? show.First : show.Second) != ComboWire.Self ||
            (Side == 1 ? show.FirstCast : show.SecondCast) != Serial) return null;
        if (show.Phase == ComboPhase.Live && show.Mask == 0) return null;
        return show.CocoonBlock == Side;
    }

    internal bool Expired(float now) => now - At >= 1f;
}

internal sealed class TwinCocoon {
    private readonly record struct Receipt(ulong Number, bool Paired, bool Full, float Until);
    private readonly List<Receipt> _finished = [];
    internal ulong Serial { get; private set; }
    internal bool Binding => Serial != 0;
    private bool _paired;
    internal ulong ShieldSerial { get; private set; }
    internal bool HasProtection => ShieldSerial != 0 || _contact != null;
    private object? _contact;
    private float _contactUntil;

    internal void Start(ulong serial) {
        Serial = serial;
        _paired = false;
        ShieldSerial = 0;
        _contact = null;
    }

    internal void Clear() {
        Start(0);
        _finished.Clear();
    }

    internal void Expire(float now) {
        if (now >= _contactUntil) _contact = null;
        while (_finished.Count > 0 && _finished[0].Until <= now) {
            if (ShieldSerial == _finished[0].Number) ShieldSerial = 0;
            _finished.RemoveAt(0);
        }
    }

    internal void Arm(ulong number, bool protectedHere) {
        if (!protectedHere && ShieldSerial == number) ShieldSerial = 0;
        if (number == Serial) {
            if (Binding) {
                if (protectedHere && !_paired) ShieldSerial = number;
                _paired = true;
            }
            return;
        }
        for (var i = 0; i < _finished.Count; i++) {
            if (_finished[i].Number == number) _finished[i] = _finished[i] with { Paired = true };
        }
    }

    internal void Activate(object hit) {
        if (ReferenceEquals(_contact, hit)) _contact = null;
    }

    internal bool SameContact(object hit) => ReferenceEquals(_contact, hit);

    internal bool Block(EnemyHit hit, float now, bool track, out bool spent) {
        spent = false;
        if (hit.Avoided) return false;
        if (SameContact(hit.Source) && now < _contactUntil) return true;
        if (ShieldSerial == 0) return false;
        ShieldSerial = 0;
        spent = true;
        if (track) {
            _contact = hit.Source;
            _contactUntil = now + .12f;
        }
        return true;
    }

    internal ComboAction? Finish(bool skipped, int before, int after, int maximum, float now) {
        if (!Binding) return null;
        var valid = !skipped && before > 0 && maximum > 0 && (after > before || after == before && before >= maximum);
        var full = after >= maximum;
        if (!valid) {
            Start(0);
            return ComboAction.Cancel;
        }
        _finished.Add(new(Serial, _paired, full, now + 6f));
        Serial = 0;
        _paired = false;
        return full ? ComboAction.HealFull : ComboAction.Heal;
    }

    internal (bool Heal, bool Blue) End(ulong number, bool success, bool blue, int health, int maximum, float now) {
        if (number == ShieldSerial) ShieldSerial = 0;
        if (number == Serial) Start(0);
        for (var i = 0; i < _finished.Count; i++) {
            var receipt = _finished[i];
            if (receipt.Number != number) continue;
            _finished.RemoveAt(i);
            if (success && receipt.Paired && receipt.Until > now && health > 0 && maximum > 0)
                return (!receipt.Full && health < maximum, blue);
            break;
        }
        return default;
    }
}
