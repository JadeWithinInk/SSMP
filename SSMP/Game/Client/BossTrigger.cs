using System;
using System.Collections.Generic;

namespace SSMP.Game.Client;

internal static class BossTrigger {
    internal static bool AllReady<T>(bool missingMember, bool localInside, IEnumerable<T> teammates, Func<T, bool> inside) {
        if (missingMember || !localInside) {
            return false;
        }
        foreach (var teammate in teammates) {
            if (!inside(teammate)) {
                return false;
            }
        }
        return true;
    }
}
