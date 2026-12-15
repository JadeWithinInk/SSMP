using System.Globalization;

namespace SSMP.Game.Client.Skin;

internal readonly record struct SkinLook(int? CloakRgb, int? MapOverride = null) {
    public int MapCloakRgb => MapOverride ?? CloakRgb ?? CloakPalette.Original;
    public int? VisibleCloakRgb(bool allowSkins) => allowSkins ? CloakRgb : null;

    public static string Encode(int? colour) {
        if (colour is not { } rgb) {
            return "";
        }

        // Keep the existing p line so the server can relay colours without a new packet type.
        string Channel(int shift) => (((rgb >> shift) & 255) / 255f).ToString("R", CultureInfo.InvariantCulture);
        return $"p\t{Channel(16)}\t{Channel(8)}\t{Channel(0)}\t1\t1\t1";
    }

    public static SkinLook Parse(string? text) {
        if (string.IsNullOrEmpty(text)) {
            return default;
        }

        int? cloak = null;
        int? map = null;
        foreach (var line in text!.Split('\n')) {
            var fields = line.Split('\t');
            if (fields[0] == "p" && fields.Length == 7 && Read(fields, out var rgb)) {
                cloak = rgb;
            } else if (fields[0] == "m" && fields.Length == 4 && Read(fields, out var marker)) {
                map = marker;
            }
        }

        return new SkinLook(cloak, map);
    }

    private static bool Read(string[] fields, out int rgb) {
        rgb = 0;
        for (var i = 1; i < fields.Length; i++) {
            if (!float.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
                float.IsNaN(value) || float.IsInfinity(value)) {
                return false;
            }

            if (i <= 3) {
                rgb = (rgb << 8) | (int) (System.Math.Clamp(value, 0f, 1f) * 255f + .5f);
            }
        }

        return true;
    }
}
