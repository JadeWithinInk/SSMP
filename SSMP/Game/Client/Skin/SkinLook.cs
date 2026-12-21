using System.Globalization;

namespace SSMP.Game.Client.Skin;

internal enum CourierHat : byte {
    None = 0,
    Meituan = 1,
    Eleme = 2,
    JD = 3,
    SF = 4
}

internal static class CourierHatExtensions {
    public static bool IsKnown(this CourierHat hat) => (byte) hat <= (byte) CourierHat.SF;

    public static int MainRgb(this CourierHat hat) => hat switch {
        CourierHat.Meituan => 0xFFCA05,
        CourierHat.Eleme => 0x1189EA,
        CourierHat.JD => 0xEC2025,
        CourierHat.SF => 0x353538,
        _ => CloakPalette.Original
    };

    public static int TrimRgb(this CourierHat hat) => hat switch {
        CourierHat.Meituan => 0x171719,
        CourierHat.Eleme or CourierHat.JD => 0xFFFFFF,
        CourierHat.SF => 0xFF2636,
        _ => CloakPalette.Original
    };
}

internal readonly record struct SkinLook(int? CloakRgb, int? MapOverride = null, CourierHat Hat = CourierHat.None) {
    public int MapCloakRgb => MapOverride ?? CloakRgb ?? CloakPalette.Original;
    public int? VisibleCloakRgb(bool allowSkins) => allowSkins ? CloakRgb : null;
    public CourierHat VisibleHat(bool allowSkins) => allowSkins ? Hat : CourierHat.None;

    public SkinLook WithHat(CourierHat hat) => this with {
        Hat = hat,
        CloakRgb = hat == CourierHat.None ? CloakRgb : hat.MainRgb()
    };

    public static string Encode(int? colour, CourierHat hat = CourierHat.None) {
        var hatLine = hat != CourierHat.None && hat.IsKnown() ? $"h\t{(byte) hat}" : "";
        if (colour is not { } rgb) {
            return hatLine;
        }

        // Keep the existing p line so the server can relay colours without a new packet type.
        string Channel(int shift) => (((rgb >> shift) & 255) / 255f).ToString("R", CultureInfo.InvariantCulture);
        var cloak = $"p\t{Channel(16)}\t{Channel(8)}\t{Channel(0)}\t1\t1\t1";
        return hatLine.Length == 0 ? cloak : cloak + "\n" + hatLine;
    }

    public static SkinLook Parse(string? text) {
        if (string.IsNullOrEmpty(text)) {
            return default;
        }

        int? cloak = null;
        int? map = null;
        var hat = CourierHat.None;
        foreach (var line in text!.Split('\n')) {
            var fields = line.Split('\t');
            if (fields[0] == "p" && fields.Length == 7 && Read(fields, out var rgb)) {
                cloak = rgb;
            } else if (fields[0] == "m" && fields.Length == 4 && Read(fields, out var marker)) {
                map = marker;
            } else if (fields[0] == "h" && fields.Length == 2 &&
                       byte.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id) &&
                       ((CourierHat) id).IsKnown()) {
                hat = (CourierHat) id;
            }
        }

        return new SkinLook(cloak, map, hat);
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
