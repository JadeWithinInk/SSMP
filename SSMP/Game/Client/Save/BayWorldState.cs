using System;

namespace SSMP.Game.Client.Save;

internal static class BayWorldState {
    internal const string Crane = "Bay_Fort_06_shortcut_progress";
    internal const string Landing = "bayPirateBossDefeated_posX";

    internal static bool IsMap(string name) => name is "HasBayTownMap" or "HasBaySeaMap" or "HasBayFortMap" or
        "HasBlueIslandMap" or "HasBayGalleonMap" or "HasBayKelpForestMap";

    internal static bool IsTravelContext(string name) => name is "BaySubEnteredFromScene" or "BaySubmersibleLocation";

    internal static bool TryRead(string name, int bits, out float value) {
        value = BitConverter.Int32BitsToSingle(bits);
        return name switch {
            Crane => value is >= 0f and <= 1f,
            Landing => value is >= 281f and <= 302f,
            _ => false
        };
    }
}
