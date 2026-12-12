using SSMP.Internals;
using UnityEngine;

namespace SSMP.Animation.Effects;

/// <summary>
/// Animation effect class for the normal slash.
/// </summary>
internal class Slash : SlashBase {
    /// <summary>
    /// The slash type for the slash animation effect.
    /// </summary>
    private readonly SlashType _slashType;
    private readonly string? _tear;

    /// <summary>
    /// Construct the slash animation effect for the given slash type.
    /// </summary>
    /// <param name="slashType">The slash type.</param>
    /// <param name="tear">The optional Seafarer tear object.</param>
    public Slash(SlashType slashType, string? tear = null) {
        _tear = tear;
        _slashType = slashType;
    }
    
    protected override NailAttackBase? GetNailAttackBase(
        SlashType type,
        CrestType crestType,
        bool isInBeastRageMode,
        HeroController.ConfigGroup configGroup,
        HeroController.ConfigGroup? overrideGroup
    ) {
        if (_tear != null) {
            return crestType.IsSeafarer() ? GetNailSlashInCrestObjectFromName(configGroup, _tear) : null;
        }

        return base.GetNailAttackBase(type, crestType, isInBeastRageMode, configGroup, overrideGroup);
    }

    /// <inheritdoc/>
    public override void Play(GameObject playerObject, CrestType crestType, byte[]? effectInfo) {
        // Call the base function with the correct parameters
        Play(playerObject, crestType, effectInfo, _slashType);
    }
}
