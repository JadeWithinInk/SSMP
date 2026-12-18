using System;
using System.Reflection;

namespace SSMP.Util;

internal static class GameVersion {
    /// <summary>
    /// The version of the game the mod is built against. A constant of the game, which the compiler copies into the mod
    /// as it was when the mod was built.
    /// </summary>
    public const string BuiltFor = global::Constants.GAME_VERSION;

    /// <summary>
    /// The version of the game that runs, read from the game's own type as it runs, or null if it can't be read.
    /// </summary>
    public static string? Running { get; } = ReadRunning();

    public static bool IsMissingApi(Exception? e) {
        for (; e != null; e = e.InnerException) {
            if (e is MissingMemberException or TypeLoadException) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The version and build of the game that runs, and the version the mod is built against, for the log: two players'
    /// logs then tell whether they run the same game.
    /// </summary>
    public static string Describe() {
        var build = typeof(global::Constants).Assembly.ManifestModule.ModuleVersionId.ToString();
        return $"Game version {Running ?? "unknown"} (build {build}), mod reference {BuiltFor}";
    }

    private static string? ReadRunning() {
        var field = typeof(global::Constants).GetField(
            "GAME_VERSION",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
        );
        if (field == null) {
            return null;
        }

        return (field.IsLiteral ? field.GetRawConstantValue() : field.GetValue(null)) as string;
    }
}
