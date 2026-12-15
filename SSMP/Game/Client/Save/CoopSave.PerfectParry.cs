using System;
using System.Collections.Generic;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    internal Action<HeroController, HealthManager> ParryStrike { private get; set; } = null!;
    private readonly PerfectParry _perfect = new();
    private readonly Queue<(ParryEvent Contact, ushort Partner, bool Strike)> _parryResults = new();
    private readonly List<PerfectParryView> _parryFlashes = [];
    private bool _parryError;

    private void ClearPerfectParries() {
        _perfect.Clear(Time.unscaledTime);
        _parryResults.Clear();
        foreach (var flash in _parryFlashes) flash.Clear();
        _parryFlashes.Clear();
    }

    private bool LiveParryEnemy(HealthManager enemy) {
        if (enemy == null || !enemy.isActiveAndEnabled || enemy.isDead || enemy.hp <= 0) return false;
        var obj = enemy.gameObject;
        return !OwnCreatures.FightsCreatures(obj) && !OwnCreatures.IsMarkedDead(obj) && !PersonalPlaces.Contains(obj) &&
            (OwnCreatures.PathOf(obj)?.Scene == _visitRoom ||
             obj.scene.name == _visitRoom && !obj.name.Contains("(Clone)"));
    }

    private HealthManager? FindParryEnemy(ParryEnemy target) {
        var obj = OwnCreatures.FindTold(_visitRoom, target.Path);
        if (obj == null || !obj.TryGetComponent<HealthManager>(out var enemy) || !LiveParryEnemy(enemy) ||
            OwnLosses.SetsOf(enemy) != target.Sets || OwnCreatures.DeathsOf(obj) != target.Deaths) return null;
        return enemy;
    }

    private void NotePerfectParry(HealthManager enemy, ulong serial) {
        try {
            if (!LiveParryEnemy(enemy)) return;
            var obj = enemy.gameObject;
            var path = OwnCreatures.PathOf(obj)?.Path ?? ScenePath.Get(obj.transform);
            if (path.Length is 0 or > 1024 || OwnCreatures.FindTold(_visitRoom, path) != obj) return;
            var target = new ParryEnemy(path, OwnLosses.SetsOf(enemy), OwnCreatures.DeathsOf(obj));
            var contact = new ParryEvent(target, GuardClock.RunId, serial, Time.unscaledTime);
            var instance = enemy.GetInstanceID();
            if (!_perfect.Remember(contact, instance)) return;
            if (IsSceneHost?.Invoke() == true) {
                PairParry(ParryEvent.Host, contact, instance, 0f);
            } else if (IsSceneClient?.Invoke() == true) {
                SendToRoomMembers(contact.Packet(_checkKey, _visitRoom, _visit));
            }
        } catch (Exception error) {
            ParryFailure(error);
        }
    }

    private bool ParryActor(ushort peer, out GameObject actor) {
        if (peer != ParryEvent.Host) return ActionPeer(peer, out actor);
        actor = HeroController.instance.gameObject;
        return GuardReady;
    }

    private bool CanPairParries(ushort a, ushort b) =>
        ParryActor(a, out var first) && ParryActor(b, out var second) && OpenNeedlePath(first.transform, second.transform);

    private void PairParry(ushort peer, ParryEvent contact, int instance, float? offset) {
        if (_perfect.Match(peer, contact, instance, offset, Time.unscaledTime, CanPairParries) is not { } pair) return;
        pair.Award(SendResult);

        void SendResult(ParryPlayer player, ushort other, ParryMessage kind) {
            if (player.Peer == ParryEvent.Host) {
                _parryResults.Enqueue((player.Contact, other, kind == ParryMessage.Strike));
            } else {
                Send(player.Contact.Packet(_checkKey, _visitRoom, _visit, kind, player.Peer, other));
            }
        }
    }

    private void ReceivePerfectParry(CoopSaveUpdate data) {
        try {
            var host = IsSceneHost?.Invoke() == true;
            if (!InActionSession || _actionCheck != _checkKey || _actionRoom != ClientManager.RoomsEntered ||
                ActionSettings() is not { CoopActions: true, CoopGuard: true } || EncounterDps.Paused?.Invoke() == true ||
                !host && IsSceneClient?.Invoke() != true || !ParryEvent.Route(data.Part, !host, host) ||
                !SharesVitals(data.PlayerId) || !_playerData[data.PlayerId].IsInLocalScene ||
                !ParryEvent.Read(data, _checkKey, _visitRoom, _visit, out var contact, out var partner)) return;
            if (host) {
                if (!ActionPeer(data.PlayerId, out _) || !GuardReady && _rescue == null) return;
                var enemy = FindParryEnemy(contact.Enemy);
                if (enemy == null) return;
                var offset = GuardClock.ClashClockOffset(data.PlayerId, contact.Run);
                if (offset == null && _vitals.TryGetValue(data.PlayerId, out var sample) &&
                    sample.Read(_playerData[data.PlayerId].LastRoomOrder, Time.unscaledTime) is { Health: > 0 }) {
                    offset = Time.unscaledTime - sample.EstimatedTime(Time.unscaledTime);
                }
                PairParry(data.PlayerId, contact, enemy.GetInstanceID(), offset);
            } else if (GuardReady && contact.Run == GuardClock.RunId && _parryResults.Count < 32) {
                var peer = partner == ParryEvent.Host ? data.PlayerId : partner;
                _parryResults.Enqueue((contact, peer, data.Part == (ushort) ParryMessage.Strike));
            }
        } catch (Exception error) {
            ParryFailure(error);
        }
    }

    private void TickPerfectParries(HeroController hero, bool playing, float now) {
        try {
            _perfect.Expire(now);
            while (_parryResults.Count != 0) {
                var (contact, partner, strike) = _parryResults.Dequeue();
                if (!playing || !_perfect.Redeem(contact, partner, now, out var instance) ||
                    !ActionPeer(partner, out var peer)) continue;
                var data = PlayerData.instance;
                if (!data.disableSilkAbilities && data.silk < data.CurrentSilkMax) {
                    hero.AddSilk(1, true);
                    _vitalsNext = _vitalsRefresh = 0f;
                }
                _parryFlashes.Add(new PerfectParryView(SilkOrigin(hero.gameObject), SilkOrigin(peer), now));
                if (!strike) continue;
                var enemy = FindParryEnemy(contact.Enemy);
                if (enemy != null && enemy.GetInstanceID() == instance) ParryStrike(hero, enemy);
            }
            for (var i = _parryFlashes.Count - 1; i >= 0; i--) {
                var flash = _parryFlashes[i];
                if (flash.Draw(now)) continue;
                flash.Clear();
                _parryFlashes.RemoveAt(i);
            }
        } catch (Exception error) {
            ParryFailure(error);
        }
    }

    private void ParryFailure(Exception error) {
        if (_parryError) return;
        _parryError = true;
        Logger.Warn($"Perfect parry skipped: {error}");
    }
}
