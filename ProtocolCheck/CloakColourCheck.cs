extern alias production;

using production::SSMP.Game.Client.Skin;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;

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

        CheckHat(CourierHat.Meituan, 0xFFCA05, 0x171719);
        CheckHat(CourierHat.Eleme, 0x1189EA, 0xFFFFFF);
        CheckHat(CourierHat.JD, 0xEC2025, 0xFFFFFF);
        CheckHat(CourierHat.SF, 0x353538, 0xFF2636);
        var legacy = SkinLook.Encode(0x00FFFF);
        Require(legacy == "p\t0\t1\t1\t1\t1\t1" && SkinLook.Parse(legacy).Hat == CourierHat.None);
        foreach (var invalid in new[] { "h", "h\t", "h\t-1", "h\t5", "h\t257", "h\tJD", "h\t1\t2" }) {
            Require(SkinLook.Parse(legacy + "\n" + invalid) == new SkinLook(0x00FFFF));
        }

        using var stream = typeof(CloakPalette).Assembly.GetManifestResourceStream("SSMP.Cloak");
        Require(stream != null && stream.Length > 0);
        using var reader = new BinaryReader(stream!);
        Require(new string(reader.ReadChars(7)) == "UnityFS");
        Console.WriteLine("Cloak colours: presets, custom RGB, courier hats, name highlights, room rules, legacy payloads and embedded shader OK.");
    }

    private static void CheckHat(CourierHat hat, int main, int trim) {
        var outfit = default(SkinLook).WithHat(hat);
        Require(outfit.Hat == hat && outfit.CloakRgb == main && hat.TrimRgb() == trim);
        Require(outfit.VisibleHat(true) == hat && outfit.VisibleHat(false) == CourierHat.None);
        foreach (var rgb in new int?[] { main, 0x123456, null }) {
            var manual = outfit with { CloakRgb = rgb };
            var sent = new ServerPlayerSettingUpdate { Skin = SkinLook.Encode(manual.CloakRgb, manual.Hat), Version = 3 };
            var upload = new Packet();
            sent.WriteData(upload);
            var host = new ServerPlayerSettingUpdate();
            host.ReadData(new Packet(upload.ToArray()));
            var relay = new Packet();
            new ClientPlayerSettingUpdate { Id = 7, Version = host.Version, Skin = host.Skin }.WriteData(relay);
            var member = new ClientPlayerSettingUpdate();
            member.ReadData(new Packet(relay.ToArray()));
            Require(member is { Id: 7, Version: 3 });
            var synced = SkinLook.Parse(member.Skin);
            Require(synced == manual && synced.MapCloakRgb == (rgb ?? CloakPalette.Original));
            var join = new Packet();
            new ServerInfo.PlayerInfo {
                Id = 7, Username = "Host", Skin = host.Skin, CrestType = default, SaveKey = "", Room = "Room"
            }.WriteData(join);
            Require(SkinLook.Parse(ServerInfo.PlayerInfo.ReadData(new Packet(join.ToArray())).Skin) == manual);
            Require(synced.WithHat(CourierHat.None) == new SkinLook(rgb));
            Require(synced.WithHat(hat) == outfit);
        }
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
