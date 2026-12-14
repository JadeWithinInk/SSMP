extern alias production;

using production::SSMP.Util;

namespace ProtocolCheck;

internal static class VersionMismatchChecks {
    public static void Run() {
        const string local = "0.7.3-9mr";
        const string steam = "0.7.3.0+59b7c081";
        const string guest = "0.0.1-1";
        var rejection = ModVersion.RejectionForJoining(guest);
        foreach (var text in rejection.Split('\n').Append(rejection).Append(rejection.Replace("\n", "\r\n"))) {
            if (VersionMismatch.FromRejection(text, guest) is not {
                Difference: VersionDifference.LocalOlder,
                LocalVersion: "0.0.1"
            } conflict || conflict.HostVersion != ModVersion.Short) {
                throw new InvalidOperationException("The host's actual version rejection was not recognized.");
            }
        }

        const string same = "模组版本不同：房主是 0.7.3-8mr，你是 0.7.3-9mr。两边都更新到最新版再连。";
        const string older = "房主的模组版本比你的旧（你是 0.7.3）。两边都更新到最新版再连。";
        const string legacy = "The host's mod is an older version than yours (0.7.3). Both update to the newest one, then join.";
        if (VersionMismatch.FromRejection(same, local)?.Difference != VersionDifference.DifferentBuild ||
            VersionMismatch.FromRejection(older, local) is not { HostVersion: null, Difference: VersionDifference.HostOlder } ||
            VersionMismatch.FromRejection(legacy, local)?.Difference != VersionDifference.HostOlder ||
            VersionMismatch.FromRejection(ModVersion.RejectionForJoining(null), guest)?.HostVersion != ModVersion.Short ||
            VersionMismatch.FromRejection(same.Replace("0.7.3-8mr", "0.6.5"), local)?.Difference != VersionDifference.HostOlder ||
            VersionMismatch.FromSteam("0.7.10.0+abcdef", steam) is not {
                HostVersion: "0.7.10",
                LocalVersion: "0.7.3", Difference: VersionDifference.LocalOlder
            } ||
            VersionMismatch.FromSteam("0.7.2.0", steam)?.Difference != VersionDifference.HostOlder ||
            VersionMismatch.FromSteam("0.7.3.0+abcdef", steam)?.Difference != VersionDifference.DifferentBuild ||
            VersionMismatch.FromSteam("<b>0.9.0</b>", steam) is not { HostVersion: null, Difference: VersionDifference.Unknown }) {
            throw new InvalidOperationException("Wrong update direction or unsuitable version text.");
        }

        if (VersionMismatch.FromSteam("", steam) != null || VersionMismatch.FromSteam(steam, steam) != null ||
            VersionMismatch.FromRejection(same, "0.7.2") != null || VersionMismatch.FromRejection("", local) != null ||
            VersionMismatch.FromRejection("Banned from the server", local) != null ||
            VersionMismatch.FromRejection("Please update to the latest version in order to use matchmaking!", local) != null ||
            VersionMismatch.FromRejection("Game version mismatch: 1.1.33339", local) != null ||
            VersionMismatch.FromRejection(same + "\nNot whitelisted on the server", local) != null) {
            throw new InvalidOperationException("An unrelated failure became a mod version prompt.");
        }
        Console.WriteLine("Mod version mismatch checks passed.");
    }
}
