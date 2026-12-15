extern alias production;

using production::SSMP.Game.Client.Skin;

namespace ProtocolCheck;

internal static class CloakColourCheck {
    public static void Run() {
        Require(SkinLook.Encode(null) == "" && SkinLook.Parse("").MapCloakRgb == CloakPalette.Original);
        Require(SkinLook.Parse(null).CloakRgb == null);
        Require(CloakPalette.Presets.Length == 8);
        foreach (var sheet in new[] { "Knight", "Hornet Cln", "Hornet_Needolin_Windy", "Hornet CrestWeapon Scythe" }) {
            Require(CloakPalette.IsBody(sheet));
            Require(CloakPalette.IsBody(sheet + " (SSMP copy 12)"));
        }

        Require(!CloakPalette.IsBody("Knight Slash Cln (SSMP copy 1)"));
        Require(!CloakPalette.IsBody("Hornet Boss Cln"));
        var originals = CloakPalette.For(CloakPalette.Original);
        Require(originals == new CloakPalette(0x501F3B, 0x79404B, 0xA86F7C));
        Require(CloakPalette.Highlight(null) == CloakPalette.Highlight(CloakPalette.Original));
        Require(CloakPalette.Highlight(0xFFFFFF) == 0xFFFFFF);
        Require(CloakPalette.Highlight(0x00FF00) == 0x00FF00);
        var highlights = new HashSet<int> { CloakPalette.Highlight(null) };
        Require(CloakPalette.For(CloakPalette.Indigo) == new CloakPalette(0x23365E, 0x3D6096, 0x749BC5));
        var colours = new HashSet<int> { CloakPalette.Original };
        foreach (var (_, _, palette) in CloakPalette.Presets) {
            Require(colours.Add(palette.Main));
            Require(highlights.Add(CloakPalette.Highlight(palette.Main)));
            Require(CloakPalette.For(palette.Main) == palette);
            Require(Luma(palette.Shadow) < Luma(palette.Main) && Luma(palette.Main) < Luma(palette.Light));
            CheckColour(palette.Main);
        }

        for (var i = 0; i < 256; i++) {
            CheckColour(i << 16 | (255 - i) << 8 | i);
        }

        CheckColour(0);
        CheckColour(0xFFFFFF);
        Require(SkinLook.Parse("p\t0\t1\t0.5\t1\t1\t1").CloakRgb == 0x00FF80);
        Require(SkinLook.Parse("c\tpack\t123\ns\tpack\t456\nu\tmod").CloakRgb == null);
        var marker = SkinLook.Parse("m\t1\t0\t0");
        Require(marker.CloakRgb == null && marker.MapCloakRgb == 0xFF0000);
        Require(marker.VisibleCloakRgb(true) == null);
        foreach (var invalid in new[] { "p", "p\t1\t1", "p\tNaN\t1\t1\t1\t1\t1", "p\t0\t0\t0\t1\t1\tInfinity" }) {
            Require(SkinLook.Parse(invalid).CloakRgb == null);
        }

        using var stream = typeof(CloakPalette).Assembly.GetManifestResourceStream("SSMP.Cloak");
        Require(stream != null && stream.Length > 0);
        using var reader = new BinaryReader(stream!);
        Require(new string(reader.ReadChars(7)) == "UnityFS");
        Console.WriteLine("Cloak colours: original, presets, custom RGB, name highlights, room rules, legacy payloads and embedded shader OK.");
    }

    private static void CheckColour(int rgb) {
        var look = SkinLook.Parse(SkinLook.Encode(rgb));
        Require(look.CloakRgb == rgb && look.MapCloakRgb == rgb);
        Require(look.VisibleCloakRgb(true) == rgb && look.VisibleCloakRgb(false) == null);
        Require(Luma(CloakPalette.Highlight(rgb)) >= 159 * 10000);
        Require(CloakPalette.For(rgb).Main == rgb);
    }

    private static int Luma(int rgb) => 2126 * (rgb >> 16) + 7152 * ((rgb >> 8) & 255) + 722 * (rgb & 255);

    private static void Require(bool valid, [System.Runtime.CompilerServices.CallerArgumentExpression("valid")] string? test = null) {
        if (!valid) {
            throw new InvalidOperationException(test);
        }
    }
}
