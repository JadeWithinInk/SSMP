namespace SSMP.Game.Client;

internal sealed class EncounterShortcut {
    internal const double Seconds = 8;
    private const double Hold = .15;
    private const double DoubleTap = .25;
    private const double ReleaseLimit = .85;
    private double? _expires, _pressed, _confirm;
    private bool _wasReady;

    internal bool Started => _expires.HasValue;
    internal bool Closed { get; private set; }
    internal float Remaining { get; private set; }

    internal void Close() {
        Closed = true;
        Remaining = 0;
        _pressed = _confirm = null;
    }

    internal bool Tick(double now, bool ready, bool listen, bool down, bool held, bool up) {
        if (Closed || (!Started && !ready)) return false;
        _expires ??= now + Seconds;
        if (now >= _expires.Value) {
            Close();
            return false;
        }

        Remaining = (float) ((_expires.Value - now) / Seconds);
        var canPress = ready || _wasReady;
        _wasReady = ready && listen;
        if (!listen) {
            _pressed = _confirm = null;
            return false;
        }

        if (down) {
            _pressed = canPress && !_confirm.HasValue ? now : null;
            _confirm = null;
        } else if (held) {
            _confirm = null;
        }
        if (_pressed is { } start) {
            if (up && now - start < Hold) _confirm = now;
            if (up || !held || now - start >= Hold) _pressed = null;
        }
        if (_confirm is not { } released) return false;
        if (now - released > ReleaseLimit) _confirm = null;
        else if (ready && !held && now - released >= DoubleTap) {
            Close();
            return true;
        }
        return false;
    }
}
