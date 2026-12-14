using System;
using System.Text.RegularExpressions;

namespace SSMP.Util;

internal enum VersionDifference {
    LocalOlder,
    HostOlder,
    DifferentBuild,
    Unknown
}

internal sealed class VersionConflict {
    internal string? HostVersion { get; }
    internal string LocalVersion { get; }
    internal VersionDifference Difference { get; }

    internal VersionConflict(string? hostVersion, string localVersion, VersionDifference difference) {
        HostVersion = hostVersion;
        LocalVersion = localVersion;
        Difference = difference;
    }
}

internal static class VersionMismatch {
    private static readonly Regex Build = new(
        @"\A([0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})(?:\.[0-9]{1,5})?(?:-[0-9A-Za-z.]{1,16})?(?:\+[0-9a-fA-F]{1,64})?\z"
    );

    private static readonly Regex Rejection = new(
        @"\A(?:模组版本不同：房主是 (?<host>[^，\r\n]{1,32})，(?:你是 (?<guest>[^。\r\n]{1,32})|你的版本更旧)。两边都更新到最新版再连。" +
        @"|Different mod versions: the host runs (?<host>[^,\r\n]{1,32}), " +
        @"(?:you run (?<guest>[0-9A-Za-z.\-]{1,32})|yours is older)\. Both update to the newest one, then join\.)\z"
    );

    internal static VersionConflict? FromSteam(string hostVersion, string localVersion) {
        if (string.IsNullOrEmpty(hostVersion) || hostVersion == localVersion || ReadVersion(localVersion) is not { } local) {
            return null;
        }
        return Compare(hostVersion, local);
    }

    internal static VersionConflict? FromRejection(string message, string localVersion) {
        if (string.IsNullOrEmpty(message) || message.Length > 512 || ReadVersion(localVersion) is not { } local) {
            return null;
        }

        if (message == $"房主的模组版本比你的旧（你是 {local}）。两边都更新到最新版再连。" ||
            message == $"The host's mod is an older version than yours ({local}). Both update to the newest one, then join.") {
            return new VersionConflict(null, local.ToString(), VersionDifference.HostOlder);
        }

        string? host = null;
        foreach (var line in message.Split('\n')) {
            var match = Rejection.Match(line.TrimEnd('\r'));
            var guest = match.Groups["guest"];
            var version = match.Groups["host"].Value;
            if (!match.Success || guest.Success && guest.Value != localVersion ||
                version == localVersion || host != null && version != host) {
                return null;
            }
            host = version;
        }
        return host == null ? null : Compare(host, local);
    }

    private static Version? ReadVersion(string value) {
        var build = Build.Match(value);
        return build.Success && Version.TryParse(build.Groups[1].Value, out var version) ? version : null;
    }

    private static VersionConflict Compare(string hostVersion, Version local) {
        var host = ReadVersion(hostVersion);
        var difference = host == null ? VersionDifference.Unknown
            : host > local ? VersionDifference.LocalOlder
            : host < local ? VersionDifference.HostOlder
            : VersionDifference.DifferentBuild;
        return new VersionConflict(host?.ToString(), local.ToString(), difference);
    }
}
