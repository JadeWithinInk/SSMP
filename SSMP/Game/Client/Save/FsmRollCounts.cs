using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SSMP.Game.Client.Save;

internal static class FsmRollCounts {
    internal static int NextRoll(Dictionary<int, int> times, int roller) {
        times.TryGetValue(roller, out var count);
        times[roller] = count + 1;
        return count;
    }

    public static IEnumerable<int> Owned(HashSet<int> owned, List<int> counts) {
        for (var i = 0; i + 1 < counts.Count; i += 2) {
            if (owned.Contains(counts[i])) {
                yield return counts[i];
                yield return counts[i + 1];
            }
        }
    }

    public static bool SameOwned(HashSet<int> owned, List<int> here, List<int> there) {
        return Owned(owned, here).SequenceEqual(Owned(owned, there));
    }

    public static void ReplaceOwned(Dictionary<int, int> times, HashSet<int> owned, List<int> incoming) {
        foreach (var roller in owned) {
            times.Remove(roller);
        }

        for (var i = 0; i + 1 < incoming.Count; i += 2) {
            if (owned.Contains(incoming[i])) {
                times[incoming[i]] = incoming[i + 1];
            }
        }
    }

    public static List<int> AtStateEntry(HashSet<int> owned, List<int> entry, List<int> current) {
        var snapshot = Decode(current);
        ReplaceOwned(snapshot, owned, entry);
        return Encode(snapshot);
    }

    public static void RestoreSnapshot(
        Dictionary<int, int> times, HashSet<int> siblings, HashSet<int>? matched, List<int> incoming,
        List<int>? sinceEntry = null, int? skipped = null
    ) {
        bool KeepLocal(int roller) => siblings.Contains(roller) || matched?.Contains(roller) == true;

        foreach (var roller in times.Keys.Where(roller => !KeepLocal(roller)).ToList()) {
            times.Remove(roller);
        }

        for (var i = 0; i + 1 < incoming.Count; i += 2) {
            if (!KeepLocal(incoming[i])) {
                times[incoming[i]] = incoming[i + 1];
            }
        }

        if (sinceEntry == null) return;
        for (var i = 0; i + 1 < sinceEntry.Count; i += 2) {
            var key = sinceEntry[i];
            if (KeepLocal(key) || skipped != null && key != skipped) continue;
            times.TryGetValue(key, out var count);
            times[key] = count + sinceEntry[i + 1];
        }
    }

    public static Dictionary<int, int> Decode(List<int> counts) {
        var times = new Dictionary<int, int>();
        for (var i = 0; i + 1 < counts.Count; i += 2) {
            times[counts[i]] = counts[i + 1];
        }

        return times;
    }

    public static List<int> Encode(Dictionary<int, int> times) {
        var rollers = new List<int>(times.Keys);
        rollers.Sort();
        var counts = new List<int>(rollers.Count * 2);
        foreach (var roller in rollers) {
            if (times[roller] > 0) {
                counts.Add(roller);
                counts.Add(times[roller]);
            }
        }

        return counts;
    }

    public static string NextTellName(Dictionary<int, int> times, int roller, string objectName, string machineName) {
        times.TryGetValue(roller, out var tells);
        times[roller] = ++tells;
        return objectName + ">" + machineName + ">" + tells.ToString(CultureInfo.InvariantCulture);
    }
}
