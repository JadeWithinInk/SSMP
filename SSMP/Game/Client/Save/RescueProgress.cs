using System.Collections.Generic;
using System.Linq;
using SSMP.Game.Settings;

namespace SSMP.Game.Client.Save;

internal sealed class RescueProgress {
    internal const ushort First = 5;
    internal const string Resting = "Resting";
    private const ushort Maximum = 13;
    private const int Step = 2;
    private int _ruleRevision;
    private bool _increase = true;

    internal ushort Needed { get; private set; } = First;
    internal object? SittingAt { get; private set; }

    internal void Reset() {
        Needed = First;
        ForgetBench();
    }

    internal void ForgetBench() => SittingAt = null;

    internal void BenchState(object bench, string? state) {
        if (state is "Start Rest" or "Start Rest NoTween") {
            SittingAt = bench;
        } else if (ReferenceEquals(SittingAt, bench)) {
            if (state == Resting) Reset();
            if (state is "Init Resting" or "Init Resting 2") ForgetBench();
        }
    }

    internal void EveryoneDown(bool spar) {
        if (!spar) Reset();
    }

    internal ushort Begin(ServerSettings rules, bool spar, bool chase) {
        _increase = rules.IncreaseRescueHits;
        if (!_increase || _ruleRevision != rules.RescueRuleRevision) Reset();
        _ruleRevision = rules.RescueRuleRevision;
        return Target(Needed, spar, chase);
    }

    internal void Rescued(ushort target) {
        if (_increase) Needed = (ushort) System.Math.Min(target + Step, Maximum);
    }

    internal static ushort Target(ushort offered, bool spar, bool chase) =>
        !spar && !chase && offered is >= First and <= Maximum && (offered - First) % Step == 0 ? offered : First;
}

internal sealed class RescueTally(ushort needed) {
    internal ushort Needed { get; } = needed;
    internal int OwnHits { get; set; }
    internal Dictionary<ushort, int> HitsBy { get; } = new();
    internal int Hits => OwnHits + HitsBy.Values.Sum();
    internal bool Complete => Hits >= Needed;

    internal void Receive(ushort player, ushort hits) {
        HitsBy[player] = System.Math.Max(HitsBy.GetValueOrDefault(player), hits);
    }
}
