namespace SSMP.Game.Client;

internal sealed class EncounterSummaryTimer {
    private const double Seconds = 8;
    private double? _expires;

    internal bool Started => _expires.HasValue;
    internal bool Closed { get; private set; }
    internal float Remaining { get; private set; }

    internal void Close() {
        Closed = true;
        Remaining = 0;
    }

    internal void Tick(double now, bool ready) {
        if (Closed || !Started && !ready) return;
        _expires ??= now + Seconds;
        if (now >= _expires.Value) {
            Close();
            return;
        }

        Remaining = (float) ((_expires.Value - now) / Seconds);
    }
}
