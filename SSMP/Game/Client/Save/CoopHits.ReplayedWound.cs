using System;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal partial class CoopHits {
    /// <summary>
    /// The creature already at zero health when the current replay began.
    /// </summary>
    public static HealthManager? EmptyBeforeReplay { get; private set; }

    private readonly struct ReplayHealth : IDisposable {
        private readonly HealthManager? _previous;

        internal ReplayHealth(HealthManager creature) {
            _previous = EmptyBeforeReplay;
            EmptyBeforeReplay = creature.hp <= 0 ? creature : null;
        }

        public void Dispose() => EmptyBeforeReplay = _previous;
    }

    /// <summary>
    /// Whether the health of a creature goes alike in every game (see <see cref="CoopHits"/>): one that every game runs
    /// by itself, or a part of one, and not one that each player has to themselves.
    /// </summary>
    private static bool GoesAlike(HealthManager health) {
        return OwnCreatures.OwningHealth(health) != null && !PersonalPlaces.Contains(health.gameObject);
    }

    /// <summary>
    /// Has a creature that every game runs by itself take a blow of another player as the wound that it was in their
    /// game, which says that the creature did not block it there (see CoopHitUpdate.Blocked): the game's own wound,
    /// without the check of the creature's guard here, which the scene host's game raises a moment before the others
    /// do: a blow that wounded in theirs glanced off it here, and the health of the two games went apart. Nor of its
    /// guard against the nail here, which a state machine that each game runs by itself for its own player raises by
    /// where that player stands, like the guard of the keeper of the roaches against blows from below (see
    /// CoopHitUpdate.Immune): it kept off the blows of the other player standing over it as this game's stood below it.
    /// It takes off the creature what it took there (see CoopHits.Losses). One that died here already takes none, as the
    /// game has it (HealthManager.Hit).
    /// </summary>
    private static IHitResponder.HitResponse TakeAsWound(HealthManager creature, HitInstance hit) {
        if (creature.isDead) {
            return IHitResponder.Response.None;
        }

        if (GoesAlike(creature)) {
            hit.NonLethal = false;
            hit.SpecialType &= ~(SpecialTypes.RapidBullet | SpecialTypes.RapidBomb | SpecialTypes.RapidStorm);
        }
        var guarded = creature.immuneToNailAttacks;
        if (guarded) {
            creature.SetImmuneToNailAttacks(false);
        }

        try {
            using var replay = new ReplayHealth(creature);
            creature.TakeDamage(hit);
        } finally {
            if (guarded) {
                creature.SetImmuneToNailAttacks(true);
            }
        }

        return IHitResponder.Response.DamageEnemy;
    }
}
