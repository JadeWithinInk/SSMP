using System.Collections.Generic;

namespace SSMP.Game.Client;

internal enum BossWinConfirmation {
    Ignore,
    Finish,
    CheckArena
}

internal static class BossPartyCompletion {
    internal const string ArenaWin = "ArenaWon";

    internal static BossWinConfirmation Confirm(uint visit, ulong fight, HashSet<string> recorded, uint reportedVisit,
        ulong reportedFight, string defeat, bool arena) {
        if (fight == 0 || fight != reportedFight || visit != reportedVisit) return BossWinConfirmation.Ignore;
        if (arena && defeat == ArenaWin) return BossWinConfirmation.CheckArena;
        return recorded.Contains(defeat) ? BossWinConfirmation.Finish : BossWinConfirmation.Ignore;
    }

    internal static bool SkippedArena(bool completed, bool started) => completed && !started;
}
