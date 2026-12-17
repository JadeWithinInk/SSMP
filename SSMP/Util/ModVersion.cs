using System.Reflection;

namespace SSMP.Util;

internal static class ModVersion {
    /// <summary>
    /// The name of the package on npm, as players install it.
    /// </summary>
    public const string PackageName = "silksong-coop-mod";

    /// <summary>
    /// The version, as npm publishes it: major, minor and patch, as in 0.4.133.
    /// </summary>
    public static readonly string Short = ReadShort();

    private const string MachineKeyRevision = "m";
    private const string WireRevision = "31" + MachineKeyRevision;

    public static readonly string HandshakeVersion = $"{Short}-{WireRevision}r";

    public static string RejectionForJoining(string? joining, string? host = null) => joining == null
        ? $"模组版本不同：房主是 {Short}，你的版本更旧。两边都更新到最新版再连。\n" +
          $"Different mod versions: the host runs {Short}, yours is older. Both update to the newest one, then join."
        : $"模组版本不同：房主是 {host ?? HandshakeVersion}，你是 {joining}。两边都更新到最新版再连。\n" +
          $"Different mod versions: the host runs {host ?? HandshakeVersion}, you run {joining}. Both update to the newest one, then join.";

    /// <summary>
    /// A message given in both languages, a line in Chinese and a line in English, as a host gives its reason for
    /// turning a game of another version away (RejectionForJoining), in the language that this player reads; any other
    /// message as it is. Both lines ran on below the frame of the menu.
    /// </summary>
    public static string InReadersLanguage(string message) {
        var lines = message.Split('\n');
        if (lines.Length != 2) {
            return message;
        }

        var firstInChinese = HasChinese(lines[0]);
        if (firstInChinese == HasChinese(lines[1])) {
            return message;
        }

        return firstInChinese == Lang.IsChinese ? lines[0] : lines[1];
    }

    /// <summary>
    /// Whether a line has Chinese characters in it.
    /// </summary>
    private static bool HasChinese(string line) {
        foreach (var c in line) {
            if (c is >= '\u4E00' and <= '\u9FFF') {
                return true;
            }
        }

        return false;
    }

    internal static string LegacyHost =>
        $"The host's mod is an older version than yours ({Short}). Both update to the newest one, then join.";

    /// <summary>
    /// The version from the version of the assembly, which the build gives the version in the project file.
    /// </summary>
    private static string ReadShort() {
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        return version == null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }
}
