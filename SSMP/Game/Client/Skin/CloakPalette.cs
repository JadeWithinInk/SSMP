using System;
using SSMP.Util;

namespace SSMP.Game.Client.Skin;

internal readonly record struct CloakPalette(int Shadow, int Main, int Light) {
    public const int Original = 0x79404B;
    public const int Indigo = 0x3D6096;

    public static readonly (string English, string Chinese, CloakPalette Palette)[] Presets = [
        ("Indigo", "靛蓝", new(0x23365E, Indigo, 0x749BC5)),
        ("Brass", "铜金", new(0x77462C, 0xB58946, 0xE3C283)),
        ("Teal", "湖青", new(0x1C434D, 0x34837D, 0x75B5A9)),
        ("Moss", "苔绿", new(0x293B31, 0x59743F, 0x98AB71)),
        ("Violet", "暮紫", new(0x3D2852, 0x72518B, 0xAE8DBE)),
        ("Amber", "琥珀橙", new(0x633138, 0xAA5838, 0xD9905E)),
        ("Rose", "蔷薇粉", new(0x713354, 0xB56782, 0xE1A3B1)),
        ("Frost", "霜蓝", new(0x34536F, 0x6999B2, 0xB1D2DD))
    ];

    public static bool IsBody(string sheet) {
        var copy = sheet.IndexOf(CopyUtil.SheetCopyMark, StringComparison.Ordinal);
        var name = copy < 0 ? sheet : sheet.Substring(0, copy);
        return name is "Knight" or "Hornet Cln" or "Hornet_Needolin_Windy" ||
               name.StartsWith("Hornet CrestWeapon", StringComparison.Ordinal);
    }

    public static CloakPalette For(int rgb) {
        if (rgb == Original) {
            return new CloakPalette(0x501F3B, Original, 0xA86F7C);
        }

        foreach (var preset in Presets) {
            if (preset.Palette.Main == rgb) {
                return preset.Palette;
            }
        }

        return new CloakPalette(Mix(rgb, 0x130C29, 47), rgb, Mix(rgb, 0xFFF4EF, 32));
    }

    public static int Highlight(int? cloakRgb) {
        const int minLuma = 160;
        var rgb = cloakRgb ?? Original;
        var luma = .2126 * (rgb >> 16) + .7152 * ((rgb >> 8) & 255) + .0722 * (rgb & 255);
        if (luma >= minLuma) {
            return rgb;
        }

        var whitePercent = (int) System.Math.Ceiling(100 * (minLuma - luma) / (255 - luma));
        return Mix(rgb, 0xFFFFFF, whitePercent);
    }

    private static int Mix(int rgb, int target, int percent) {
        int Channel(int shift) =>
            (((rgb >> shift) & 255) * (100 - percent) + ((target >> shift) & 255) * percent + 50) / 100;
        return (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }
}
