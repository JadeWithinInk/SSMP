using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SSMP.Util;

internal sealed class ModUpdates {
    private readonly Func<CancellationToken, Task<List<ReleaseEntry>>> _fetch;
    private Task<List<ReleaseEntry>>? _request;
    private CancellationTokenSource? _cancel;
    private bool _seen;
    internal List<ReleaseEntry> Installed { get; } = ReleaseFeed.Bundled();
    internal List<ReleaseEntry> Entries { get; private set; }
    internal string? Published { get; private set; }
    internal bool Checking => _request != null;
    internal bool Failed { get; private set; }
    internal bool Available { get; private set; }

    internal ModUpdates(Func<CancellationToken, Task<List<ReleaseEntry>>> fetch) {
        _fetch = fetch;
        Entries = Installed;
    }

    internal static bool IsUpgrade(string? from, string? to) =>
        Version.TryParse(from, out var old) && Version.TryParse(to, out var next) && next > old;

    internal bool ShouldPrompt(string skippedVersion) =>
        Available && !Checking && !_seen && Published != skippedVersion;

    internal void MarkSeen() => _seen = true;

    internal void Check() {
        if (Checking) return;
        Failed = false;
        _cancel = new CancellationTokenSource();
        var token = _cancel.Token;
        _request = Task.Run(() => _fetch(token), token);
    }

    internal void Cancel() => _cancel?.Cancel();

    internal bool Poll() {
        if (_request is not { IsCompleted: true } task) return false;
        try {
            var releases = task.GetAwaiter().GetResult();
            if (!_cancel!.IsCancellationRequested) {
                Published = releases[0].Version;
                Available = IsUpgrade(ModVersion.Short, Published);
                Entries = Available ? releases : Installed;
            }
        } catch (Exception) {
            Failed = !_cancel!.IsCancellationRequested;
        } finally {
            _request = null;
            _cancel!.Dispose();
            _cancel = null;
        }
        return true;
    }
}
