using System.Collections.Generic;

namespace SSMP.Game.Client.Save;

internal sealed class TwinCocoon {
    private readonly record struct Receipt(ulong Number, bool Paired, bool Full, float Until);
    private readonly List<Receipt> _finished = [];
    internal ulong Serial { get; private set; }
    internal bool Binding => Serial != 0;
    private bool _paired;
    private bool _shield;
    private object? _contact;
    private float _contactUntil;

    internal void Start(ulong serial) {
        Serial = serial;
        _paired = false;
        _shield = false;
        _contact = null;
    }

    internal void Clear() {
        Start(0);
        _finished.Clear();
    }

    internal void Expire(float now) {
        if (now >= _contactUntil) _contact = null;
        while (_finished.Count > 0 && _finished[0].Until <= now) _finished.RemoveAt(0);
    }

    internal void Arm(ulong number, bool protectedHere) {
        if (number == Serial) {
            if (Binding && !_paired) {
                _paired = true;
                _shield = protectedHere;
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

    internal bool Block(object hit, float now, bool track, out bool spent) {
        spent = false;
        if (ReferenceEquals(_contact, hit) && now < _contactUntil) return true;
        if (!_shield) return false;
        _shield = false;
        spent = true;
        if (track) {
            _contact = hit;
            _contactUntil = now + .12f;
        }
        return true;
    }

    internal ComboAction? Finish(bool skipped, int before, int after, int maximum, float now) {
        if (!Binding) return null;
        var valid = !skipped && before > 0 && maximum > 0 && (after > before || after == before && before >= maximum);
        var full = after >= maximum;
        if (valid) _finished.Add(new(Serial, _paired, full, now + 6f));
        Start(0);
        if (!valid) return ComboAction.Cancel;
        return full ? ComboAction.HealFull : ComboAction.Heal;
    }

    internal (bool Heal, bool Blue) End(ulong number, bool success, bool blue, int health, int maximum, float now) {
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
