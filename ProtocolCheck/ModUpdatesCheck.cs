extern alias production;

using production::SSMP.Util;

namespace ProtocolCheck;

internal static class ModUpdatesCheck {
    internal static void Run() {
        Require(!ModUpdates.IsUpgrade("", "0.7.3") && !ModUpdates.IsUpgrade("0.7.3", null) &&
            !ModUpdates.IsUpgrade("0.7.3", "0.7.3") && !ModUpdates.IsUpgrade("0.7.3", "0.7.2") &&
            ModUpdates.IsUpgrade("0.7.9", "0.7.10"), "Only a genuine upgrade shows installed changes.");

        var count = 0;
        var candidate = new TaskCompletionSource<List<ReleaseEntry>>();
        var updates = new ModUpdates(token => {
            Interlocked.Increment(ref count);
            return candidate.Task.WaitAsync(token);
        });
        Require(!updates.Available && updates.Entries.Count == 5, "Offline startup should load bundled notes.");
        updates.Check();
        updates.Check();
        Require(updates.Checking && !updates.Poll(), "Never block the UI on a pending request.");
        candidate.SetResult([new ReleaseEntry { Version = "99.0.1" }]);
        Finish(updates);
        Require(count == 1 && updates.Available && updates.ShouldPrompt("99.0.0", "98.1.1") &&
            !updates.ShouldPrompt("99.0.1", "") && !updates.ShouldPrompt("", "99.0.1"),
            "Duplicate checks, already viewed or skipped versions must not prompt again.");

        candidate = new();
        updates.Check();
        candidate.SetException(new IOException("offline"));
        Finish(updates);
        Require(updates.Failed && updates.Entries[0].Version == "99.0.1", "A failed retry must preserve available notes.");
        candidate = new();
        updates.Check();
        updates.Cancel();
        Finish(updates);
        Require(!updates.Failed && updates.Published == "99.0.1", "Cancellation must not replace known data.");

        candidate = new();
        updates.Check();
        candidate.SetResult([new ReleaseEntry { Version = ModVersion.Short }]);
        Finish(updates);
        Require(!updates.Available && !updates.Failed && updates.Entries == updates.Installed,
            "Same version should retain installed release history.");
        Console.WriteLine("Mod updates: offline startup, deduplication, prompts, errors and cancellation passed.");
    }

    private static void Finish(ModUpdates updates) {
        Require(SpinWait.SpinUntil(updates.Poll, TimeSpan.FromSeconds(5)), "Update check did not complete.");
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
