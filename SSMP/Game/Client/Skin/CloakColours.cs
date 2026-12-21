using System;
using System.Collections.Generic;
using SSMP.Game.Settings;
using SSMP.Hooks;
using UnityEngine;

namespace SSMP.Game.Client.Skin;

internal static class CloakColours {
    private static ModSettings _settings = null!;
    private static bool _dirty;
    private static Dictionary<ushort, ClientPlayerData> _players = null!;

    public static event Action? Changed;

    public static int? SelectedRgb => _settings.OriginalCloak ? null : _settings.CloakRgb;
    public static CourierHat Hat => _settings.Hat;
    private static SkinLook Current => new(SelectedRgb, Hat: Hat);
    public static Color? Chosen => SelectedRgb is { } rgb ? ToColor(rgb) : null;
    public static Color Kept => ToColor(_settings.CloakRgb ?? CloakPalette.Indigo);

    public static Color Display => ToColor(SelectedRgb ?? CloakPalette.Original);
    public static Color OwnHighlight => Highlight(SelectedRgb);
    public static Color Highlight(int? cloakRgb) => ToColor(CloakPalette.Highlight(cloakRgb));

    public static bool MatchesTeammate() {
        var rgb = SelectedRgb ?? CloakPalette.Original;
        foreach (var player in _players.Values) {
            if ((player.Look.CloakRgb ?? CloakPalette.Original) == rgb) {
                return true;
            }
        }
        return false;
    }

    public static void Start(ModSettings settings, Dictionary<ushort, ClientPlayerData> players) {
        _players = players;
        _settings = settings;
        if (!settings.Hat.IsKnown()) {
            settings.Hat = CourierHat.None;
        }
        if (settings.CloakRgb is not (>= 0 and <= 0xFFFFFF)) {
            var previous = LegacyPlayerColor.PreviousColour();
            settings.CloakRgb = previous is { } colour ? Pack(colour) : CloakPalette.Indigo;
            settings.OriginalCloak = previous == null;
            settings.Save();
        }

        CustomHooks.HeroControllerStartAction -= OnHeroStart;
        CustomHooks.HeroControllerStartAction += OnHeroStart;
    }

    private static void OnHeroStart() {
        var hero = HeroController.UnsafeInstance;
        if (hero != null) {
            CloakRenderer.AttachLocal(hero.gameObject);
        }
    }

    public static Color32 ToColor(int rgb) =>
        new((byte) (rgb >> 16), (byte) (rgb >> 8), (byte) rgb, 255);

    private static int Pack(Color32 colour) => (colour.r << 16) | (colour.g << 8) | colour.b;

    public static void ChooseHat(CourierHat hat) => Apply(Current.WithHat(hat), false);

    public static void Choose(Color? colour, bool moving = false) =>
        Apply(Current with { CloakRgb = colour is { } value ? Pack(value) : null }, moving);

    private static void Apply(SkinLook look, bool moving) {
        if (look != Current) {
            _settings.Hat = look.Hat;
            _settings.OriginalCloak = !look.CloakRgb.HasValue;
            if (look.CloakRgb is { } rgb) {
                _settings.CloakRgb = rgb;
            }

            _dirty = true;
            Changed?.Invoke();
        }

        if (!moving) {
            Settle();
        }
    }

    public static void Settle() {
        if (_dirty) {
            _settings.Save();
            _dirty = false;
        }
    }
}
