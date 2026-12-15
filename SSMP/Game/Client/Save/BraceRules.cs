namespace SSMP.Game.Client.Save;

internal enum BraceStance { None, Ground, Air }

internal struct BraceInput {
    internal const float Hold = .14f;
    private float? _pressed;
    private bool _reserved;

    internal BraceStance Read(float now, bool held, bool reserved, bool ready, bool grounded, bool down) {
        if (!held) {
            this = default;
            return BraceStance.None;
        }
        _reserved |= reserved;
        if (_reserved || !ready) {
            _pressed = null;
            return BraceStance.None;
        }

        _pressed ??= now;
        if (!grounded) return now >= _pressed + Hold ? BraceStance.Air : BraceStance.None;
        if (!down) return BraceStance.None;
        _pressed = now - Hold;
        return BraceStance.Ground;
    }
}

internal struct CoopBounceWindow {
    internal const float Cooldown = .30f;
    private float _readyAt;
    private bool _spent;

    internal readonly bool Ready(float now) => !_spent && now >= _readyAt;
    internal void EndStrike() => _spent = false;

    internal bool TryUse(float now, bool alreadyHit) {
        if (_spent) return false;
        _spent = true;
        if (alreadyHit || now < _readyAt) return false;
        _readyAt = now + Cooldown;
        return true;
    }
}

internal struct BraceTarget {
    internal ushort? Id { get; private set; }
    private float _distance;
    private bool _ahead;

    internal bool Consider(ushort id, float x, float y, bool right) {
        if (!(x * x + y * y <= CoopTarget.Reach * CoopTarget.Reach)) return false;
        var distance = 2f * x * x + y * y;
        var ahead = (x >= 0f) == right;
        if (Id is { } current && (distance > _distance ||
            distance == _distance && (ahead == _ahead ? id >= current : !ahead))) return false;
        Id = id;
        _distance = distance;
        _ahead = ahead;
        return true;
    }
}

internal readonly record struct BraceTrack(int Strike, string Token, float X, float Y, float Time) {
    internal bool SweepTo(BraceTrack next, out float x, out float y) {
        x = X - next.X;
        y = Y - next.Y;
        var squared = x * x + y * y;
        return Strike == next.Strike && Token is { Length: 32 } && next.Token == Token &&
            next.Time - Time is > 0f and <= .08f && squared is > .01f and <= 2.25f;
    }
}
