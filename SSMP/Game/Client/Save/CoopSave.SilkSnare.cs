using System;
using System.Collections.Generic;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private sealed class SilkTrap(HealthManager enemy, SilkPrisoner hold, Guid token, ushort? host,
        string path, Vector2 start, Vector2 landing, Vector2 left, Vector2 right, float started) {
        internal readonly HealthManager Victim = enemy;
        internal readonly Guid Token = token;
        internal readonly ushort? Host = host;
        internal readonly string Path = path;
        internal readonly float Started = started;
        internal readonly SilkFall Fall = new(start.y - landing.y);
        internal readonly Vector2 Foot = hold.Foot;
        internal readonly float Radius = Mathf.Max(enemy.GetComponent<Collider2D>().bounds.extents.x,
            enemy.GetComponent<Collider2D>().bounds.extents.y);
        internal readonly SilkSnareView View = new();
        internal bool Released;
        private bool _ended;
        private bool _viewFailed;
        internal float Age => Time.time - Started;

        internal void Draw(Vector2 position, float age) {
            if (_viewFailed) return;
            try {
                var centre = new Vector3(position.x, position.y, Victim.transform.position.z);
                View.Draw(centre, left, right, age, Fall, Radius);
            } catch (Exception error) {
                _viewFailed = true;
                View.Clear();
                Logger.Warn($"Silk snare display unavailable: {error.Message}");
            }
        }

        internal bool Step() {
            var age = Age;
            var floor = age - Fall.Touchdown;
            if (_ended || Victim == null || !Victim.isActiveAndEnabled || Victim.isDead || Victim.hp <= 0) return false;
            if (floor >= Fall.Hold) Release();
            var position = start;
            position.x += .045f * Mathf.Sin(age * 30.6f);
            position.y -= Fall.Drop(age);
            var tilt = (16f + 9f * Mathf.Sin(age * 22.8f)) *
                Mathf.SmoothStep(0, 1, (age + SilkSnareRules.Sweep) / SilkSnareRules.Windup);
            if (!Released && !hold.Move(position, tilt)) return false;
            if (floor >= Fall.Hold + .35f) return false;
            Draw(position, age);
            return true;
        }

        internal void Release() {
            if (Released) return;
            Released = true;
            hold.Release();
        }

        internal void Clear() {
            _ended = true;
            Release();
            View.Clear();
        }
    }

    private readonly Dictionary<HealthManager, SilkTrap> _silkTraps = [];
    private readonly Dictionary<HealthManager, float> _silkImmunity = [];
    private readonly List<HealthManager> _endedTraps = [];
    private readonly SilkSnareHistory _silkHistory = new();
    private ulong _silkSerial;
    private int _snareRequests;
    private float _requestSweepEnd;
    private float _silkBounceUntil;

    private void ResetSilkTraps() {
        foreach (var trap in _silkTraps.Values) trap.Clear();
        _silkTraps.Clear();
        _silkImmunity.Clear();
        _silkHistory.Clear();
        _webContacts.Clear();
        _endedTraps.Clear();
        _silkBounceUntil = 0f;
        ClearSilkImpacts();
    }

    private void TickSilkTraps(bool enabled) {
        var host = IsSceneHost?.Invoke() == true;
        if (_silkHistory.Waiting) {
            if (enabled && host) _silkHistory.RetryPairs(Time.unscaledTime, ProcessSnareRequest);
            else _silkHistory.StopWaiting();
        }
        TickSilkImpacts(enabled);
        TickSilkBounce(enabled);
        _endedTraps.Clear();
        foreach (var (enemy, until) in _silkImmunity)
            if (enemy == null || enemy.isDead || !enemy.isActiveAndEnabled ||
                Time.time >= until) _endedTraps.Add(enemy!);
        foreach (var enemy in _endedTraps) _silkImmunity.Remove(enemy);
        _endedTraps.Clear();
        foreach (var (enemy, trap) in _silkTraps) {
            var active = trap.Host is { } source
                ? !host && _checkedMembers.Contains(source) && _playerData.TryGetValue(source, out var member) &&
                    member.IsInLocalScene
                : host;
            if (enabled && active && trap.Step()) {
                if (host && !trap.Released && trap.Fall.Land(trap.Age)) LandSilk(trap);
                continue;
            }
            if (!trap.Released && enabled && host && active && !trap.Fall.Landed) {
                SendSnare(SilkSnareRules.Cut, trap.Token, trap.Path, []);
            }
            trap.Clear();
            _endedTraps.Add(enemy!);
        }
        foreach (var enemy in _endedTraps) _silkTraps.Remove(enemy);
    }

    private static string SnarePath(HealthManager enemy) =>
        OwnCreatures.PathOf(enemy.gameObject)?.Path ?? ScenePath.Get(enemy.transform);

    private void SendSnare(ushort action, Guid token, string path, List<float> points, ushort sweep = 0) {
        if (!_netClient.IsConnected) return;
        SendToRoomMembers(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.SilkSnare, Key = _checkKey, Scene = _visitRoom, Part = action,
            PartnerKey = token.ToString("N"), ObjectPath = path, Sequence = ++_silkSerial, PartCount = sweep,
            Amounts = [_visit, unchecked((int) GuardClock.RunId)], PlayTime = Time.unscaledTime, Values = points
        });
    }

    private void TrySilkCapture(HealthManager enemy, Guid token, Vector2 left, Vector2 right, bool web = false) {
        if (_visit <= 0 || _visitRoom != enemy.gameObject.scene.name || _silkImmunity.ContainsKey(enemy) ||
            !SilkPrisoner.TryLand(enemy, out var landing)) return;
        var start = (Vector2) enemy.transform.position;
        var path = SnarePath(enemy);
        if (OwnCreatures.FindTold(_visitRoom, path) != enemy.gameObject) return;
        if (IsSceneHost?.Invoke() == true) {
            AuthorizeSnare(enemy, token, path, left, right, start, landing, web);
            return;
        }
        if (web || IsSceneClient?.Invoke() != true) return;
        if (Time.time >= _requestSweepEnd) _snareRequests = 0;
        if (_snareRequests >= SilkSnareRules.Limit) return;
        if (_snareRequests++ == 0) _requestSweepEnd = Time.time + SilkSnareRules.Sweep;
        SendSnare(SilkSnareRules.Request, token, path, Points(left, right, start, landing));
    }

    private static List<float> Points(Vector2 left, Vector2 right, Vector2 start, Vector2 floor) =>
        [left.x, left.y, right.x, right.y, start.x, start.y, floor.y];

    private void AuthorizeSnare(HealthManager enemy, Guid token, string path, Vector2 left, Vector2 right,
        Vector2 start, Vector2 landing, bool web = false) {
        var now = Time.time;
        var remaining = _silkHistory.Remaining(token, now);
        if (!_silkHistory.CanCapture(token, path, now) ||
            !BeginSnare(enemy, token, null, path, left, right, start, landing, now + remaining)) return;
        if (_silkHistory.Capture(token, path, now + remaining, now, web: web) is not { } sweep) return;
        var points = Points(left, right, start, landing);
        points.Add(remaining);
        SendSnare(web ? SilkSnareRules.WebCapture : SilkSnareRules.Capture, token, path, points, sweep.Id);
    }

    internal void OnSilkDownstrike(HealthManager enemy, CoopHitUpdate hit, bool remote) {
        if (!_silkTraps.TryGetValue(enemy, out var trap) || trap.Released ||
            !InActionSession || _actionCheck != _checkKey || _actionRoom != ClientManager.RoomsEntered ||
            ActionSettings() is not { CoopActions: true, CoopCrossSilk: true }) return;
        var age = trap.Age;
        if (!trap.Fall.CanStrike(age, remote)) return;
        var token = trap.Token.ToString("N");
        if (remote) {
            if (trap.Host != null || hit.Tag != token || !ActionPeer(hit.PlayerId, out _)) return;
        } else {
            hit.Tag = token;
            _silkBounceUntil = Time.time + .16f;
        }
        if (trap.Host != null || IsSceneHost?.Invoke() != true) return;
        var at = Mathf.Clamp(age, 0f, SilkSnareRules.Windup);
        if (PlungeSilk(trap, at)) SendSnare(SilkSnareRules.Plunge, trap.Token, trap.Path, [at]);
    }

    private void TickSilkBounce(bool enabled) {
        if (_silkBounceUntil <= 0f) return;
        var hero = HeroController.SilentInstance;
        if (enabled && Time.time < _silkBounceUntil && hero != null && !hero.controlReqlinquished &&
            !hero.cState.onGround && !hero.cState.dead && !hero.cState.recoiling && !hero.IsStunned) {
            if (!hero.cState.downSpikeBouncing && !hero.cState.downSpikeBouncingShort) return;
            hero.CancelDownSpikeBounces();
            hero.BounceHigh();
        }
        _silkBounceUntil = 0f;
    }

    private bool PlungeSilk(SilkTrap trap, float at) {
        if (trap.Released || !trap.Fall.Plunge(at)) return false;
        _silkImmunity[trap.Victim] = trap.Started + trap.Fall.ImmuneUntil;
        return true;
    }

    private bool BeginSnare(HealthManager enemy, Guid token, ushort? source, string path, Vector2 left, Vector2 right,
        Vector2 start, Vector2 landing, float started) {
        if (_silkTraps.ContainsKey(enemy) || _silkImmunity.ContainsKey(enemy) ||
            SilkPrisoner.Catch(enemy, start, landing) is not { } hold) return false;
        try {
            var trap = new SilkTrap(enemy, hold, token, source, path, start, landing, left, right, started);
            trap.Draw(start - Vector2.up * trap.Fall.Drop(trap.Age), trap.Age);
            _silkTraps.Add(enemy, trap);
            _silkImmunity[enemy] = trap.Started + trap.Fall.ImmuneUntil;
            return true;
        } catch {
            hold.Release();
            throw;
        }
    }

    private void ReceiveSilkSnare(CoopSaveUpdate message) {
        try {
            var from = message.PlayerId;
            var host = IsSceneHost?.Invoke() == true;
            if (!InActionSession || _actionCheck != _checkKey || _actionRoom != ClientManager.RoomsEntered ||
                ActionSettings() is not { CoopActions: true, CoopCrossSilk: true } ||
                message.Part == SilkSnareRules.WebCapture && !ActionSettings().CoopSilkCombos ||
                !SharesVitals(from) || !_playerData[from].IsInLocalScene ||
                (!host && IsSceneClient?.Invoke() != true) || !SilkSnareRules.Route(message.Part, !host, host) ||
                !SilkSnareRules.Read(message, _checkKey, _visitRoom, _visit, out var token) ||
                !_silkHistory.NewMessage(from, message.Sequence)) return;
            var now = Time.unscaledTime;
            var clock = GuardClock.ClashClockOffset(from, unchecked((uint) message.Amounts[1]));
            var lag = clock.HasValue ? now - message.PlayTime - clock.Value : 0f;
            var path = message.ObjectPath;
            var v = message.Values;
            if (message.Part is SilkSnareRules.Cut or SilkSnareRules.Plunge) {
                foreach (var trap in _silkTraps.Values) {
                    if (trap.Host != from || trap.Token != token || trap.Path != path) continue;
                    if (message.Part == SilkSnareRules.Cut) trap.Clear();
                    else PlungeSilk(trap, v[0]);
                    break;
                }
                return;
            }
            if (!float.IsFinite(lag) || lag > CrossSilk.Lease) return;
            if (host) {
                if (!ProcessSnareRequest(token, message)) _silkHistory.WaitForPair(token, message, now, lag);
                return;
            }
            if (message.Part == SilkSnareRules.Impact) {
                if (_silkHistory.Impact(token, path)) ShowSilkImpact(new Vector2(v[0], v[1]), v[2], v[3] == 1f);
                return;
            }
            var end = Time.time + v[7] - Mathf.Max(0f, lag);
            if (_silkHistory.Capture(token, path, end, Time.time, message.PartCount,
                    message.Part == SilkSnareRules.WebCapture) is not { } sweep) return;
            var obj = OwnCreatures.FindTold(_visitRoom, path);
            if (obj == null || !obj.TryGetComponent<HealthManager>(out var enemy)) return;
            BeginSnare(enemy, token, from, path, new(v[0], v[1]), new(v[2], v[3]), new(v[4], v[5]),
                new(v[4], v[6]), sweep.End);
        } catch (Exception error) {
            Logger.Warn($"Silk snare rejected: {error.Message}");
        }
    }

    private bool ProcessSnareRequest(Guid token, CoopSaveUpdate message) {
        var from = message.PlayerId;
        var path = message.ObjectPath;
        if (message.Key != _checkKey || message.Scene != _visitRoom || message.Amounts[0] != _visit ||
            !_silkHistory.CanCapture(token, path, Time.time) || !ActionPeer(from, out var leader)) return true;
        GameObject partner;
        if (_cross.Peer == from && _cross.Signal.IsLive && !_cross.Signal.Leader &&
            _cross.Signal.Echo == message.PartnerKey) {
            partner = HeroController.instance.gameObject;
        } else {
            var now = Time.unscaledTime;
            var seen = SilkAt(from, now);
            if (seen.Pair != token.GetHashCode() || !seen.Matches(from, SilkAt(seen.Peer, now))) return false;
            if (!ActionPeer(seen.Peer, out partner)) return true;
        }
        var obj = OwnCreatures.FindTold(_visitRoom, path);
        if (obj == null || !obj.TryGetComponent<HealthManager>(out var enemy)) return true;
        var v = message.Values;
        var a = new Vector2(v[0], v[1]);
        var b = new Vector2(v[2], v[3]);
        var pos = (Vector2) enemy.transform.position;
        if (((Vector2) SilkHand(leader) - a).sqrMagnitude <= 16f &&
            ((Vector2) SilkHand(partner) - b).sqrMagnitude <= 16f &&
            (pos - new Vector2(v[4], v[5])).sqrMagnitude <= 9f &&
            SilkSnareRules.NearLine(v, pos.x, pos.y, 2.5f) && SilkPrisoner.TryLand(enemy, out var floor))
            AuthorizeSnare(enemy, token, path, a, b, pos, floor);
        return true;
    }
}
