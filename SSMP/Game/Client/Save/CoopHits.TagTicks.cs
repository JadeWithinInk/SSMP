using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopHits {
    /// <summary>
    /// The tags on the creatures here that a player left on them, with whether it was the local player, whose ticks this
    /// game counts, rather than another, whose ticks come from their game. One that the room left has none.
    /// </summary>
    private static readonly ConditionalWeakTable<TagDamageTaker, Dictionary<DamageTag, bool>> OwnTags = new();

    /// <summary>
    /// Whether what puts a tag on something now, a thing that leaves it on what it touches or an imbued needle, is the
    /// local player's, or null for nothing of those.
    /// </summary>
    private static bool? _tagIsOwn;

    /// <summary>
    /// Whether a tag of another player is put on a creature here now to be shown.
    /// </summary>
    private static bool _showingTag;

    /// <summary>
    /// Whether a tick that came from another game is played here now.
    /// </summary>
    private static bool _playingTick;
    private HealthManager? _soloTagTarget;

    /// <summary>
    /// Has something put tags on creatures as what it is (see <see cref="_tagIsOwn"/>).
    /// </summary>
    private static void PutTags(bool own, Action put) {
        var before = _tagIsOwn;
        _tagIsOwn = own;
        try {
            put();
        } finally {
            _tagIsOwn = before;
        }
    }

    /// <summary>
    /// Hook for a tag put on something, or put on it again. On a creature that every game runs by itself, one that the
    /// local player puts on while it is off, or only shown, is theirs (see <see cref="OwnTags"/>), and goes to the
    /// others; one that a blow brings goes with the blow. One of another player's leaves one of the local player's that
    /// is on as it is, as each game counts its own player's, and one that the room puts on is the room's from then on.
    /// </summary>
    private void OnTagPut(
        Action<TagDamageTaker, DamageTag, int> orig,
        TagDamageTaker self,
        DamageTag tag,
        int ticks
    ) {
        if (tag == null || self.owner is not HealthManager creature || !GoesAlike(creature)) {
            orig(self, tag!, ticks);
            return;
        }

        var tags = OwnTags.GetOrCreateValue(self);
        var isOn = self.taggedDamage.TryGetValue(tag, out var info);
        var isKept = tags.TryGetValue(tag, out var isOwn) && isOn;
        var blow = _loss is { } loss && loss.Struck == creature ? loss : null;
        if (_showingTag || blow?.Told != null) {
            if (isKept && isOwn) {
                return;
            }

            orig(self, tag, ticks);
            if (!isOn) {
                tags[tag] = false;
            }

            return;
        }

        if (blow == null && _tagIsOwn != true) {
            orig(self, tag, ticks);
            tags.Remove(tag);
            return;
        }

        var wasShown = isKept && !isOwn;
        if (wasShown) {
            info!.NextHitTime = Time.timeAsDouble + tag.StartDelay;
            info.HitsLeft = 0;
            info.Stacked = 0;
            info.RemoveAfterNextHit = false;
        }

        orig(self, tag, ticks);
        var isNew = !isOn || wasShown;
        if (isNew) {
            tags[tag] = true;
        }

        if (blow == null) {
            TellTagPut(creature, tag, ticks, isNew);
        }
    }

    /// <summary>
    /// Hook for a tick of a tag. One of the local player's on a creature that every game runs by itself goes to the
    /// members in the room as a blow of theirs, and one of another player's ticks here as their game tells (see
    /// <see cref="PlayTick"/>).
    /// </summary>
    private void OnTagTick(Action<DamageTag, ITagDamageTakerOwner> orig, DamageTag self, ITagDamageTakerOwner owner) {
        if (_playingTick || owner is not HealthManager { isDead: false } creature || !GoesAlike(creature) ||
            creature.tagDamageTaker is not { } taker || !OwnTags.TryGetValue(taker, out var tags) ||
            !tags.TryGetValue(self, out var isOwn)) {
            orig(self, owner);
            return;
        }

        if (!isOwn) {
            return;
        }

        if (!IsAnyMemberInRoom()) {
            var previous = _soloTagTarget;
            _soloTagTarget = creature;
            try {
                orig(self, owner);
            } finally {
                _soloTagTarget = previous;
            }

            return;
        }

        var hit = new HitInstance {
            AttackType = AttackTypes.Generic,
            NailElement = self.NailElement,
            DamageDealt = 1,
            Multiplier = 1f
        };
        StrikeAgain(creature, hit, true, () => {
            orig(self, owner);
            return IHitResponder.Response.DamageEnemy;
        }, self.name);
    }
}
