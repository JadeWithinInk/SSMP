extern alias production;

using RoomChoice = production::SSMP.Game.Client.Save.RoomChoice;

namespace ProtocolCheck;

internal static class RoomChoiceCheck {
    public static void Run() {
        CheckMarkers();
        CheckVines();
        Console.WriteLine("Room choices passed: viewport bounds, separate vine rows, pool order and exhaustion.");
    }

    private static void CheckMarkers() {
        static bool Outside(float x, float y) => RoomChoice.Outside(x, y, 0.1f, 0.2f);

        if (Outside(0.5f, 0.5f) || Outside(-0.09f, 1.19f) || !Outside(-0.1f, 0f) ||
            !Outside(1.1f, 0f) || !Outside(0f, -0.2f) || !Outside(0f, 1.2f)) {
            throw new InvalidOperationException("Offscreen markers must use the padded viewport on both axes.");
        }
    }

    private static void CheckVines() {
        var pool = Enumerable.Range(0, 9).Select(i => $"vine {i}").ToList();
        var host = pool.ToList();
        var guest = pool.AsEnumerable().Reverse().ToList();
        var plan = RoomChoice.Plan(pool, new Random(91));
        if (plan.Count != 8 || plan.Values.Distinct().Count() != 8 || pool.Count != 1 ||
            RoomChoice.VineSlot("Idle", 0) != 0 || RoomChoice.VineSlot("Grow Front", 4) != 0) {
            throw new InvalidOperationException("One summon must plan at most eight distinct choices.");
        }

        HashSet<string> here = [], there = [];
        foreach (var row in new[] { "Grow Front", "Grow Back" }) {
            for (var i = 0; i < 4; i++) {
                var key = RoomChoice.VineSlot(row, i);
                var selected = plan[key]!;
                if (!RoomChoice.Reserve(host, here, selected) || !RoomChoice.Reserve(guest, there, selected) ||
                    RoomChoice.Reserve(guest, there, selected)) {
                    throw new InvalidOperationException("The same vine must be consumed exactly once on both peers.");
                }
            }
        }

        if (!here.SetEquals(there) || !guest.SequenceEqual(host) || RoomChoice.Reserve(guest, there, "absent")) {
            throw new InvalidOperationException("A missing vine must not consume a different local vine.");
        }

        for (var size = 0; size <= 9; size++) {
            for (var front = 0; front <= 4; front++) {
                var available = Enumerable.Range(0, size).Select(i => $"vine {i}").ToList();
                var shortPlan = RoomChoice.Plan(available.ToList(), new Random(92));
                var spawned = new HashSet<string>();
                foreach (var row in new[] { "Grow Front", "Grow Back" }) {
                    var attempts = row == "Grow Front" ? front : 4;
                    for (var i = 0; i < attempts; i++) {
                        if (shortPlan[RoomChoice.VineSlot(row, i)] is { } child) {
                            RoomChoice.Reserve(available, spawned, child);
                        }
                    }
                }

                if (spawned.Count != Math.Min(size, front + 4)) {
                    throw new InvalidOperationException("Skipping front slots cannot starve the back row.");
                }
            }
        }
    }
}
