using System;
using System.Collections.Generic;
using GlobalEnums;
using MonoMod.RuntimeDetour;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    internal CoopAttackCheck GuardClock { private get; set; } = null!;
    private readonly SharedGuard _guards = new();
    private readonly GuardView _ownGuard = new();
    private readonly Dictionary<ushort, GuardView> _givenGuards = [];
    private readonly List<ushort> _endedGuards = [];
    private Hook? _guardActivationHook;
    private DamageHero? _blockedContact;
    private float _contactUntil;
    private ulong _guardSerial;
    private bool _guardError;
    private float _guardSince;
    private int _guardFrame = -1;

    private void OnGuardActivation(Action<DamageHero> orig, DamageHero self) {
        if (ReferenceEquals(_blockedContact, self)) _blockedContact = null;
        if (ReferenceEquals(_stormContact, self)) _stormContact = null;
        _twin.Activate(self);
        orig(self);
    }

    private void ClearGuards(bool resetCooldown = false) {
        _guardSince = Time.unscaledTime;
        _guards.Clear(resetCooldown);
        _blockedContact = null;
        _ownGuard.Clear();
        foreach (var view in _givenGuards.Values) view.Clear();
        _givenGuards.Clear();
    }

    private void ForgetGuard(ushort id) {
        ForgetComboPlayer(id);
        _perfect.Forget(id, Time.unscaledTime);
        if (_guards.Active?.Offer.Peer == id) _ownGuard.Clear();
        _guards.Forget(id, Time.unscaledTime);
        if (_givenGuards.Remove(id, out var view)) view.Clear();
    }

    private GuardView GivenGuard(ushort peer) {
        if (!_givenGuards.TryGetValue(peer, out var view)) _givenGuards[peer] = view = new();
        return view;
    }

    private bool GuardReady => _actionCheck != 0 && _checkKey == _actionCheck &&
        ClientManager.RoomsEntered == _actionRoom && _visit > 0 && InActionSession && PlayingActions(HeroController.instance) &&
        ActionSettings() is { CoopActions: true, CoopGuard: true };

    private bool GuardPath(ushort peer, string link, out GameObject partner) {
        if (!ActionPeer(peer, out partner)) return false;
        if (link.Length != 0) {
            return ActionSettings().CoopCrossSilk && !_cross.Suspended && _cross.GuardLink(peer) == link &&
                GuardVitals(peer, Time.unscaledTime) != null;
        }
        var hero = HeroController.instance.gameObject;
        var a = (Vector2) SilkHand(hero);
        var b = (Vector2) SilkHand(partner);
        if (!((b - a).sqrMagnitude <= SharedGuard.Radius * SharedGuard.Radius)) return false;
        Physics2D.Linecast(a, b, new ContactFilter2D().NoFilter(), _silkHits);
        foreach (var hit in _silkHits) {
            var c = hit.collider;
            if (c.gameObject.layer == (int) PhysLayers.ENEMIES ||
                c.transform.IsChildOf(hero.transform) || c.transform.IsChildOf(partner.transform)) continue;
            if (BlocksSilk(c)) return false;
        }
        return true;
    }

    private ushort? GuardPartner(out string link) {
        if (_cross.Peer is { } end && _cross.GuardLink(end) is { } token) {
            link = token;
            return GuardPath(end, token, out _) ? end : null;
        }
        link = "";
        var origin = HeroController.instance.transform.position;
        var nearest = new GuardTarget();
        foreach (var id in _checkedMembers) {
            if (GuardPath(id, "", out var partner)) {
                nearest.Consider(id, ((Vector2) (partner.transform.position - origin)).sqrMagnitude);
            }
        }
        return nearest.Peer;
    }

    private VitalsSample? GuardVitals(ushort peer, float now) {
        if (!_vitals.TryGetValue(peer, out var sample) || !sample.RecentSilk(_playerData[peer].LastRoomOrder, now) ||
            !sample.Silk.IsLive || sample.Silk.Token != _cross.Signal.Echo || sample.Silk.Echo != _cross.Signal.Token) {
            return null;
        }
        return sample;
    }

    private float? GuardOffset(GuardOffer offer, float now) {
        var offset = GuardClock.ClashClockOffset(offer.Peer, offer.Run);
        if (offset.HasValue || !offer.Linked) return offset;
        return now - GuardVitals(offer.Peer, now)?.EstimatedTime(now);
    }

    private static HealthManager? MeleeEnemy(DamageHero attack) {
        if (attack == null || !attack.canClashTink || attack.hazardType != HazardType.ENEMY ||
            ThrownThings.IsThrown(attack.gameObject)) return null;
        var part = attack.GetComponentInParent<HealthManager>(true);
        if (part == null || part.gameObject == attack.gameObject) return null;
        for (var node = attack.transform; node != part.transform; node = node.parent) {
            if (node.gameObject.layer == (int) PhysLayers.PROJECTILES || node.TryGetComponent<FireballProjectile>(out _))
                return null;
        }
        var owner = OwnCreatures.OwningHealth(part);
        var enemy = owner != null && owner.TryGetComponent<HealthManager>(out var main)
            ? main : part.sendDamageTo != null ? part.sendDamageTo : part;
        return enemy != null && enemy.isActiveAndEnabled && !enemy.isDead && enemy.hp > 0 &&
            !OwnCreatures.FightsCreatures(enemy.gameObject) && !PersonalPlaces.Contains(enemy.gameObject) ? enemy : null;
    }

    internal void TellGuard(DamageHero attack) {
        try {
            if (_guardFrame == Time.frameCount || MeleeEnemy(attack) is not { } enemy) return;
            _guardFrame = Time.frameCount;
            if (EncounterDps.Active) EncounterDps.Parry();
            if (!GuardReady) return;
            var serial = ++_guardSerial;
            NotePerfectParry(enemy, serial);
            if (GuardPartner(out var link) is not { } peer) return;
            var offer = new GuardOffer(peer, GuardClock.RunId, serial, Time.unscaledTime, link);
            if (offer.Linked) {
                if (GuardVitals(peer, offer.Sent)?.Read(_playerData[peer].LastRoomOrder, offer.Sent) is not { } other) return;
                var data = PlayerData.instance;
                if (GuardTarget.PreferSelf(data.health, data.healthBlue, other)) {
                    if (!_guards.ProtectSelf(offer)) return;
                    _ownGuard.Start(_guards.Active!.Value, offer.Sent);
                    Send(offer.Packet(GuardMessage.SelfGuard, _checkKey, _visitRoom, _visit));
                    return;
                }
            }
            if (!_guards.Track(offer, EncounterDps.Current)) return;
            Send(offer.Packet(GuardMessage.Offer, _checkKey, _visitRoom, _visit));
        } catch (Exception error) {
            GuardFailure(error);
        }
    }

    private void ReceiveGuard(CoopSaveUpdate update) {
        try {
            if (!GuardReady || GuardOffer.Read(update, _checkKey, _visitRoom, _visit) is not { } offer) return;
            var now = Time.unscaledTime;
            var kind = (GuardMessage) update.Part;
            if (kind is GuardMessage.SelfGuard or GuardMessage.SelfBlocked) {
                if (!GuardPath(offer.Peer, offer.Link, out var partner)) return;
                var notice = _guards.ObservePartner(offer, kind == GuardMessage.SelfBlocked ? update.PartCount : null,
                    GuardOffset(offer, now), _guardSince, now);
                if (notice is not { } effect) return;
                var view = GivenGuard(offer.Peer);
                if (effect.HitSide is { } side) {
                    offer.Settle(_cross, SpendGuardSilk);
                    GuardImpact(view, offer, partner, (CollisionSide) side);
                } else {
                    view.Start(effect.Lease, now);
                }
                return;
            }
            if (kind == GuardMessage.Offer) {
                if (!GuardPath(offer.Peer, offer.Link, out _) ||
                    !_guards.Receive(offer, GuardOffset(offer, now), _guardSince, now)) return;
                _ownGuard.Start(_guards.Active!.Value, now);
                Send(offer.Packet(GuardMessage.Accepted, _checkKey, _visitRoom, _visit));
                return;
            }
            if (!_guards.Reply(offer, kind, now, out var round) || !ActionPeer(offer.Peer, out var target)) return;
            if (kind == GuardMessage.Accepted) {
                if (!GuardPath(offer.Peer, offer.Link, out _)) return;
                GivenGuard(offer.Peer).Start(new(offer, offer.Sent + offer.Duration), now);
                return;
            }
            if (round != null && round == EncounterDps.Current) round.Guard();
            offer.Settle(_cross, SpendGuardSilk);
            GuardImpact(GivenGuard(offer.Peer), offer, target, (CollisionSide) update.PartCount);
        } catch (Exception error) {
            GuardFailure(error);
        }
    }

    private void SpendGuardSilk() {
        if (PlayerData.instance.silk < 1) return;
        HeroController.instance.TakeSilk(1);
        _vitalsNext = _vitalsRefresh = 0f;
    }

    private void TickGuards(HeroController hero, float now) {
        try {
            _guards.Expire(now);
            if (now >= _contactUntil) _blockedContact = null;
            if (_guards.Active is { Offer: var offer } && GuardPath(offer.Peer, offer.Link, out var giver)) {
                _ownGuard.Draw(SilkOrigin(giver), SilkOrigin(hero.gameObject), now);
            } else {
                _guards.Cancel();
                if (!_ownGuard.DrawImpact(now)) _ownGuard.Clear();
            }
            _endedGuards.Clear();
            foreach (var (peer, view) in _givenGuards) {
                if (view.DrawImpact(now)) continue;
                if (now < view.Lease.Until && GuardPath(peer, view.Lease.Offer.Link, out var partner)) {
                    view.Draw(SilkOrigin(hero.gameObject), SilkOrigin(partner), now);
                } else {
                    view.Clear();
                    _endedGuards.Add(peer);
                }
            }
            foreach (var peer in _endedGuards) _givenGuards.Remove(peer);
        } catch (Exception error) {
            GuardFailure(error);
        }
    }

    private static EnemyHit ReadEnemyHit(HeroController hero, GameObject source, DamageHero hit) {
        var state = hero.cState;
        return new(hit, source.layer == (int) PhysLayers.ENEMIES, state.shadowDashing, state.evading,
            state.whipLashing, state.downspikeInvulnerabilitySteps, hit.noBounceCooldown);
    }

    private static bool CanHurtHero(HeroController hero) => hero.CanTakeDamage() &&
        hero.damageMode == DamageMode.FULL_DAMAGE && !hero.IsParrying() && !hero.WillDoBellBindHit();

    private static bool Guardable(HeroController hero, GameObject source, DamageHero hit) =>
        hit.isActiveAndEnabled && MeleeEnemy(hit) != null && CanHurtHero(hero) &&
        !ReadEnemyHit(hero, source, hit).Avoided;

    private bool TryGuardDamage(HeroController hero, GameObject source, int amount, HazardType hazard,
        DamagePropertyFlags flags, CollisionSide side) {
        try {
            if (_guards.Active == null && ReferenceEquals(_blockedContact, null) || hazard != HazardType.ENEMY ||
                amount <= 0 || (flags & DamagePropertyFlags.Self) != 0 || hero != HeroController.SilentInstance ||
                source == null || !GuardReady || !source.TryGetComponent<DamageHero>(out var hit) ||
                hit.damageDealt != amount || !Guardable(hero, source, hit)) return false;
            var now = Time.unscaledTime;
            if (ReferenceEquals(hit, _blockedContact) && now < _contactUntil) return true;
            if (_guards.Active is not { Offer: var pending, Self: var self } || !GuardPath(pending.Peer, pending.Link, out _) ||
                !_guards.Consume(now, out var offer)) return false;
            if (_guardActivationHook != null) {
                _blockedContact = hit;
                _contactUntil = now + .12f;
            }
            try {
                var kind = self ? GuardMessage.SelfBlocked : GuardMessage.Blocked;
                Send(offer.Packet(kind, _checkKey, _visitRoom, _visit, (ushort) side));
                offer.Settle(_cross, SpendGuardSilk);
                GuardImpact(_ownGuard, offer, hero.gameObject, side);
            } catch (Exception error) {
                GuardFailure(error);
            }
            return true;
        } catch (Exception error) {
            GuardFailure(error);
            return false;
        }
    }

    private static void GuardImpact(GuardView view, GuardOffer offer, GameObject target, CollisionSide side) {
        var direction = side switch {
            CollisionSide.left => Vector3.left,
            CollisionSide.right => Vector3.right,
            CollisionSide.top => Vector3.up,
            CollisionSide.bottom => Vector3.down,
            _ => target.transform.localScale.x < 0 ? Vector3.right : Vector3.left
        };
        var centre = SilkHand(target);
        if (view.Lease == default || view.Lease.Offer == offer) view.Break(centre, direction, Time.unscaledTime);
        PlayNeedleClash(centre + direction * .68f, new(true, 1));
    }

    private void GuardFailure(Exception error) {
        if (_guardError) return;
        _guardError = true;
        Logger.Warn($"Shared guard skipped: {error}");
    }
}
