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
        Vector2 start, Vector2 landing, Vector2 left, Vector2 right, float elapsed) {
        internal readonly HealthManager Victim = enemy;
        internal readonly Guid Token = token;
        internal readonly ushort? Host = host;
        internal readonly float Started = Time.time - elapsed;
        internal readonly float Touchdown = SilkSnareRules.LandingTime(start.y - landing.y);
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
                View.Draw(centre, left, right, age, age - Touchdown, Radius);
            } catch (Exception error) {
                _viewFailed = true;
                View.Clear();
                Logger.Warn($"Silk snare display unavailable: {error.Message}");
            }
        }

        internal bool Step() {
            var age = Age;
            var floor = age - Touchdown;
            if (_ended || Victim == null || !Victim.isActiveAndEnabled || Victim.isDead || Victim.hp <= 0) return false;
            if (!SilkSnareRules.Bound(floor)) Release();
            var position = start;
            position.x += .045f * Mathf.Sin(age * 30.6f);
            position.y -= SilkSnareRules.Drop(start.y - landing.y, age);
            var tilt = (16f + 9f * Mathf.Sin(age * 22.8f)) * Mathf.SmoothStep(0, 1, age / SilkSnareRules.Windup);
            if (!Released && !hold.Move(position, tilt)) return false;
            if (floor >= SilkSnareRules.Finish) return false;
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
    private readonly Dictionary<HealthManager, float> _silkLandings = [];
    private readonly List<HealthManager> _endedTraps = [];
    private readonly SilkSnareHistory _silkHistory = new();
    private ulong _silkSerial;
    private float _snareRequestedUntil;

    private void ResetSilkTraps() {
        foreach (var trap in _silkTraps.Values) trap.Clear();
        _silkTraps.Clear();
        _silkLandings.Clear();
        _silkHistory.Clear();
        _endedTraps.Clear();
    }

    private void TickSilkTraps(bool enabled) {
        var host = IsSceneHost?.Invoke() == true;
        _endedTraps.Clear();
        foreach (var (enemy, landingTime) in _silkLandings)
            if (enemy == null || enemy.isDead || !enemy.isActiveAndEnabled ||
                !SilkSnareRules.Immune(Time.time - landingTime)) _endedTraps.Add(enemy!);
        foreach (var enemy in _endedTraps) _silkLandings.Remove(enemy);
        _endedTraps.Clear();
        foreach (var (enemy, trap) in _silkTraps) {
            var active = trap.Host is { } source
                ? !host && _checkedMembers.Contains(source) && _playerData.TryGetValue(source, out var member) &&
                    member.IsInLocalScene
                : host;
            if (enabled && active && trap.Step()) continue;
            if (!trap.Released && enabled && host && active && enemy != null) {
                SendSnare(SilkSnareRules.Cut, trap.Token, SnarePath(enemy), []);
            }
            trap.Clear();
            _endedTraps.Add(enemy!);
        }
        foreach (var enemy in _endedTraps) _silkTraps.Remove(enemy);
    }

    private static string SnarePath(HealthManager enemy) =>
        OwnCreatures.PathOf(enemy.gameObject)?.Path ?? ScenePath.Get(enemy.transform);

    private void SendSnare(ushort action, Guid token, string path, List<float> points) {
        if (!_netClient.IsConnected) return;
        SendToRoomMembers(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.SilkSnare, Key = _checkKey, Scene = _visitRoom, Part = action,
            PartnerKey = token.ToString("N"), ObjectPath = path, Sequence = ++_silkSerial,
            Amounts = [_visit, unchecked((int) GuardClock.RunId)], PlayTime = Time.unscaledTime, Values = points
        });
    }

    private bool TrySilkCapture(HealthManager enemy, Vector2 left, Vector2 right) {
        if (_visit <= 0 || _visitRoom != enemy.gameObject.scene.name || _silkLandings.ContainsKey(enemy) ||
            !SilkPrisoner.TryLand(enemy, out var landing)) return false;
        var token = Guid.ParseExact(_cross.Signal.Token!, "N");
        var start = (Vector2) enemy.transform.position;
        var path = SnarePath(enemy);
        if (OwnCreatures.FindTold(_visitRoom, path) != enemy.gameObject) return false;
        if (IsSceneHost?.Invoke() == true)
            return AuthorizeSnare(enemy, token, path, left, right, start, landing);
        if (IsSceneClient?.Invoke() != true) return false;
        SendSnare(SilkSnareRules.Request, token, path, Points(left, right, start, landing));
        _snareRequestedUntil = Time.unscaledTime + CrossSilk.Lease;
        return true;
    }

    private static List<float> Points(Vector2 left, Vector2 right, Vector2 start, Vector2 floor) =>
        [left.x, left.y, right.x, right.y, start.x, start.y, floor.y];

    private bool AuthorizeSnare(HealthManager enemy, Guid token, string path, Vector2 left, Vector2 right,
        Vector2 start, Vector2 landing) {
        if (!BeginSnare(enemy, token, null, left, right, start, landing, 0f)) return false;
        SendSnare(SilkSnareRules.Capture, token, path, Points(left, right, start, landing));
        ConsumeSilk(token);
        return true;
    }

    private void ConsumeSilk(Guid token) {
        _silkHistory.Spend(token, Time.unscaledTime);
        var signal = _cross.Signal;
        if (signal.Paid && (signal.Leader ? signal.Token : signal.Echo) == token.ToString("N")) StopCrossSilk();
    }

    private bool BeginSnare(HealthManager enemy, Guid token, ushort? source, Vector2 left, Vector2 right,
        Vector2 start, Vector2 landing, float delay) {
        if (_silkTraps.ContainsKey(enemy) || _silkLandings.ContainsKey(enemy) ||
            SilkPrisoner.Catch(enemy, start, landing) is not { } hold) return false;
        try {
            var trap = new SilkTrap(enemy, hold, token, source, start, landing, left, right, delay);
            var entry = start - Vector2.up * SilkSnareRules.Drop(start.y - landing.y, delay);
            trap.Draw(entry, delay);
            _silkTraps.Add(enemy, trap);
            _silkLandings[enemy] = trap.Started + trap.Touchdown;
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
                ActionSettings() is not { CoopActions: true, CoopCrossSilk: true, IsPvpEnabled: false } ||
                !SharesVitals(from) || !_playerData[from].IsInLocalScene ||
                (!host && IsSceneClient?.Invoke() != true) || !SilkSnareRules.Route(message.Part, !host, host) ||
                !SilkSnareRules.Read(message, _checkKey, _visitRoom, _visit, out var token) ||
                !_silkHistory.NewMessage(from, message.Sequence)) return;
            var now = Time.unscaledTime;
            var clock = GuardClock.ClashClockOffset(from, unchecked((uint) message.Amounts[1]));
            var lag = clock.HasValue ? now - message.PlayTime - clock.Value : 0f;
            if (message.Part == SilkSnareRules.Cut) {
                foreach (var trap in _silkTraps.Values)
                    if (trap.Host == from && trap.Token == token) trap.Clear();
                return;
            }
            if (!float.IsFinite(lag) || lag > CrossSilk.Lease || _silkHistory.Spent(token, now)) return;
            if (!host) ConsumeSilk(token);
            var obj = OwnCreatures.FindTold(_visitRoom, message.ObjectPath);
            if (obj == null || !obj.TryGetComponent<HealthManager>(out var enemy)) return;
            var v = message.Values;
            var a = new Vector2(v[0], v[1]);
            var b = new Vector2(v[2], v[3]);
            var start = new Vector2(v[4], v[5]);
            if (!host) {
                BeginSnare(enemy, token, from, a, b, start, new Vector2(start.x, v[6]), Mathf.Max(0f, lag));
                return;
            }
            if (!ActionPeer(from, out var leader)) return;
            GameObject partner;
            if (_cross.Peer == from && _cross.Signal.Paid && !_cross.Signal.Leader &&
                _cross.Signal.Echo == message.PartnerKey) {
                partner = HeroController.instance.gameObject;
            } else {
                var seen = SilkAt(from, now);
                if (seen.Pair != token.GetHashCode() || !seen.Matches(from, SilkAt(seen.Peer, now)) ||
                    !ActionPeer(seen.Peer, out partner)) return;
            }
            var pos = (Vector2) enemy.transform.position;
            if (((Vector2) SilkHand(leader) - a).sqrMagnitude > 16f ||
                ((Vector2) SilkHand(partner) - b).sqrMagnitude > 16f ||
                (pos - start).sqrMagnitude > 9f || !SilkPath(leader, partner) ||
                !SilkSnareRules.NearLine(v, pos.x, pos.y, 2.5f) || !SilkPrisoner.TryLand(enemy, out var floor)) return;
            AuthorizeSnare(enemy, token, message.ObjectPath, a, b, pos, floor);
        } catch (Exception error) {
            Logger.Warn($"Silk snare rejected: {error.Message}");
        }
    }
}
