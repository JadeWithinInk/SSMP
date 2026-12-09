using System.Collections.Generic;

namespace SSMP.Game.Client;

internal static class BossPartyCompletion {
    internal static bool CanConfirm(uint visit, ulong fight, HashSet<string> recorded, uint reportedVisit,
        ulong reportedFight, string defeat) =>
        fight != 0 && fight == reportedFight && visit == reportedVisit && recorded.Contains(defeat);
}
