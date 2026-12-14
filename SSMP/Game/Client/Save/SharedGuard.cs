using System;
using System.Collections.Generic;

namespace SSMP.Game.Client.Save;

internal readonly record struct GuardAttack(
    string Path, int Visit, string State, int Step, uint Leader, ushort Life, int Damage, int Hazard
) {
    internal bool Valid => Visit > 0 && Path.Length is > 1 and <= 1024 && Damage > 0 &&
        (State.Length == 0 ? Step == 0 && Leader == 0 && Life == 0 :
            State.Length <= 128 && Step != 0 && Leader != 0);
}

internal sealed class SharedGuard {
    internal const float Radius = 2.5f;
    private const float MaxAge = .18f;
    private readonly record struct Claim(GuardAttack Attack, ushort Peer, float Until, float Began, bool Spent = false);
    private readonly List<Claim> _claims = [];
    private readonly Dictionary<ushort, (uint Run, ulong Serial)> _last = [];
    internal bool Pending => _claims.Count != 0;

    internal void Clear() {
        _claims.Clear();
        _last.Clear();
    }

    internal void Forget(ushort id) {
        _last.Remove(id);
        _claims.RemoveAll(item => item.Peer == id);
    }

    internal void Expire(float now) {
        for (var i = _claims.Count - 1; i >= 0; i--) {
            if (now >= _claims[i].Until) _claims.RemoveAt(i);
        }
    }

    internal bool Receive(GuardAttack attack, ushort peer, uint run, ulong serial, float sent, float? offset,
        float ageAtGuard, float now) {
        if (!attack.Valid || run == 0 || serial == 0 || offset is not { } clock ||
            !(ageAtGuard >= 0f && ageAtGuard <= 30f) ||
            _last.TryGetValue(peer, out var last) && last.Run == run && serial <= last.Serial) return false;
        var age = now - (sent + clock);
        if (age is not (>= -.035f and < MaxAge)) return false;
        _last[peer] = (run, serial);
        Expire(now);
        foreach (var claim in _claims) {
            if (claim.Attack == attack) return false;
        }
        if (_claims.Count >= 16) return false;
        var at = now - MathF.Max(0f, age);
        _claims.Add(new Claim(attack, peer, at + MaxAge, at - ageAtGuard));
        return true;
    }

    internal bool Consume(GuardAttack attack, float localAge, float now, Func<ushort, bool> nearby) {
        Expire(now);
        for (var i = 0; i < _claims.Count; i++) {
            var claim = _claims[i];
            if (claim.Spent || claim.Attack != attack || !(MathF.Abs(now - localAge - claim.Began) <= .15f)) continue;
            _claims[i] = claim with { Spent = true };
            return nearby(claim.Peer);
        }
        return false;
    }
}
