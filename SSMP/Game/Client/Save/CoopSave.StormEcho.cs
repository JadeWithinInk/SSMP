using System;
using System.Collections.Generic;
using SSMP.Networking.Packet.Data;
using UnityEngine;
using Point = System.Numerics.Vector2;

namespace SSMP.Game.Client.Save;

internal readonly record struct StormEchoNotice(ushort Owner, ulong Serial, Point Centre) {
    internal const string Name = "Storm Echo";
    internal bool Opening { get; init; }

    internal CoopSaveUpdate Packet(ulong key, string scene, int visit, uint run, ulong revision, float ended) => new() {
        Kind = CoopSaveUpdateKind.SilkCombo, Key = key, Scene = scene, Part = ComboWire.Result,
        PartCount = ushort.MaxValue, StateName = Name, Sequence = revision, PlayTime = ended,
        Amounts = [visit, unchecked((int) run), Owner, unchecked((int) Serial), unchecked((int) (Serial >> 32))],
        Values = Opening ? [] : [Centre.X, Centre.Y]
    };

    internal static bool Read(CoopSaveUpdate data, ulong key, string scene, int visit, out StormEchoNotice notice) {
        notice = default;
        if (data.Part != ComboWire.Result || data.StateName != Name || data.PartCount != ushort.MaxValue ||
            data.TargetId == ComboWire.Self || data.TargetId == data.PlayerId || data.PlayerId == ComboWire.Self ||
            data.Amounts is not [_, _, var owner, var low, var high] || owner is < 0 or > ushort.MaxValue ||
            owner == data.PlayerId || (low | high) == 0 || data.Values.Count is not (0 or 2) ||
            !ComboWire.Valid(data, key, scene, visit)) return false;
        var local = owner == data.TargetId ? ComboWire.Self : owner == ComboWire.Self ? data.PlayerId : (ushort) owner;
        var opened = data.Values.Count == 0;
        var centre = opened ? default : new Point(data.Values[0], data.Values[1]);
        notice = new(local, unchecked((uint) low | ((ulong) high << 32)), centre) { Opening = opened };
        return true;
    }
}

internal sealed class StormEchoUse {
    private float? _preview;
    private float? _taken;
    internal bool Spent => _taken != null;

    internal void Preview(float now) => _preview = now;
    internal void CancelPreview() => _preview = null;
    internal float? FoldedAt(float now) => _taken ?? (now - _preview < .16f ? _preview : null);
    internal void Consume(float now) => _taken ??= FoldedAt(now) ?? now;
    internal void Discard() => _taken = float.NegativeInfinity;
}

internal sealed class StormEchoClock {
    internal const float Duration = .12f;
    private float _next;
    private Guid _last;

    internal bool Grant(ComboShow show, float now) {
        if (!show.CanResonate || show.Phase != ComboPhase.Live || show.Token == Guid.Empty ||
            show.Token == _last || now < _next) return false;
        _next = now + 4f;
        _last = show.Token;
        return true;
    }

    internal static float Remaining(ComboShow show, float age) =>
        show.CanResonate && show.Phase == ComboPhase.Live &&
        age is >= 0f and < Duration ? Duration - age : 0f;
}

internal partial class CoopSave {
    private sealed class EchoMark(Point centre, float ended) {
        internal readonly Point Centre = centre;
        internal readonly float Ended = ended;
        internal readonly StormEchoUse Use = new();
        internal StormEchoView? View;
    }

    private sealed class EchoCue {
        internal readonly StormEchoView View = new();
        internal float? Antic;
        internal float? Ready;
    }

    private readonly Dictionary<(ushort Peer, ulong Serial), EchoMark> _echoes = [];
    private readonly List<(ushort Peer, ulong Serial)> _oldEchoes = [];
    private readonly Dictionary<ushort, EchoCue> _echoCues = [];
    private StormEchoClock _echoClock = new();
    private TimeManager.TimeControlInstance? _echoSlow;
    private float _echoRelease;

    private void ReleaseEchoSlow() {
        _echoSlow?.Release();
        _echoSlow = null;
    }

    private void ShowEchoBeat(ComboShow show, float age) {
        var left = StormEchoClock.Remaining(show, age);
        if (left <= 0f || _echoSlow != null || !ComboReady) return;
        _echoRelease = Time.unscaledTime + left;
        _echoSlow = TimeManager.CreateTimeControl(.35f, TimeManager.TimeControlInstance.Type.MinValue);
    }

    private void ClearStormEchoes() {
        ReleaseEchoSlow();
        _echoClock = new();
        _stormWindup = null;
        _echoAntic = null;
        foreach (var cue in _echoCues.Values) cue.View.Clear();
        foreach (var mark in _echoes.Values) mark.View?.Clear();
        _echoCues.Clear();
        _echoes.Clear();
        _oldEchoes.Clear();
    }

    private void ForgetEchoes(ushort peer) {
        if (_echoCues.Remove(peer, out var cue)) cue.View.Clear();
        _oldEchoes.Clear();
        foreach (var key in _echoes.Keys) {
            if (key.Peer == peer) _oldEchoes.Add(key);
        }
        DropOldEchoes();
    }

    private void DropOldEchoes() {
        foreach (var key in _oldEchoes) {
            _echoes[key].View?.Clear();
            _echoes.Remove(key);
        }
        _oldEchoes.Clear();
    }

    private bool DiscardPriorEchoes(ushort owner) {
        var changed = false;
        foreach (var (key, mark) in _echoes) {
            if (key.Peer != owner || mark.Use.Spent || !_combos.Superseded(owner, key.Serial)) continue;
            mark.Use.Discard();
            mark.View?.Hide();
            changed = true;
        }
        return changed;
    }

    private void AcceptCombo(ushort peer, ComboInput input, float at, float now, SeenSilk? link) {
        if (!_combos.Accept(peer, input, at, now, link) ||
            input.Action is not (ComboAction.Storm or ComboAction.StormEnd or ComboAction.Extend) ||
            !DiscardPriorEchoes(peer)) return;
        var notice = new StormEchoNotice(peer, input.Serial, default) { Opening = true };
        SendToRoomMembers(notice.Packet(_checkKey, _visitRoom, _visit, GuardClock.RunId, ++_comboRevision, now));
    }

    private bool RememberEcho(StormEchoNotice notice, float ended) {
        var key = (notice.Owner, notice.Serial);
        if (_combos.Superseded(notice.Owner, notice.Serial) || _echoes.ContainsKey(key) ||
            !ComboActor(notice.Owner, out _)) return false;
        if (_combos.NoteStorm(notice.Owner, notice.Serial)) DiscardPriorEchoes(notice.Owner);
        if (notice.Opening) return false;
        _echoes.Add(key, new(notice.Centre, ended));
        return true;
    }

    private void PublishEchoes(float now) {
        foreach (var cast in _combos.Casts) {
            if (cast.State != ComboAction.StormEnd || cast.Used || now - cast.Changed is < 0f or >= 1f) continue;
            var notice = new StormEchoNotice(cast.Peer, cast.Start.Serial, cast.End);
            if (RememberEcho(notice, cast.Changed))
                SendToRoomMembers(notice.Packet(_checkKey, _visitRoom, _visit, GuardClock.RunId,
                    ++_comboRevision, cast.Changed));
        }
    }

    private void TakeEcho(ComboShow show) {
        if (show.FromEcho) {
            var key = (show.Second, show.SecondCast);
            if (!_echoes.TryGetValue(key, out var mark)) {
                mark = new(default, Time.unscaledTime);
                mark.Use.Discard();
                _echoes.Add(key, mark);
            }
            if (show.Phase == ComboPhase.Stop) mark.Use.Discard();
            else mark.Use.Consume(Time.time);
        } else if (show.Phase == ComboPhase.Live && !show.LinkedWeb && !show.WebImpact) {
            if (_echoes.TryGetValue((show.First, show.FirstCast), out var first)) first.Use.Discard();
            if (_echoes.TryGetValue((show.Second, show.SecondCast), out var second)) second.Use.Discard();
        }
    }

    private void DrawStormEchoes(float now) {
        var hero = HeroController.instance.gameObject;
        GameObject? nearest = null;
        var best = float.PositiveInfinity;
        var localAntic = hero.GetComponent<tk2dSpriteAnimator>()?.CurrentClip?.name == "AirSphere Antic" ||
            _echoCues.TryGetValue(ComboWire.Self, out var own) && own.Antic != null;
        foreach (var peer in _checkedMembers) {
            if (!ActionPeer(peer, out var other)) {
                if (_echoCues.Remove(peer, out var stale)) stale.View.Clear();
                continue;
            }
            DrawEchoCue(peer, other, hero, now);
            if (!localAntic) continue;
            var distance = (other.transform.position - hero.transform.position).sqrMagnitude;
            if (distance < best && OpenNeedlePath(hero.transform, other.transform)) {
                nearest = other;
                best = distance;
            }
        }
        if (localAntic) DrawEchoCue(ComboWire.Self, hero, nearest, now);
        foreach (var (key, mark) in _echoes) {
            var age = now - mark.Ended;
            if (age > 1.6f || !ComboActor(key.Peer, out var owner)) {
                _oldEchoes.Add(key);
                continue;
            }
            var fold = mark.Use.FoldedAt(Time.time);
            if (fold is { } taken && Time.time - taken >= .16f) {
                mark.View?.Hide();
                continue;
            }
            float? start = key.Peer == ComboWire.Self ? null : EchoWindup(_echoThrow);
            if (key.Peer != ComboWire.Self && _stormWindup is { } stormStart &&
                now - stormStart is >= 0f and < SilkCombo.EchoGrace) start = stormStart;
            foreach (var (id, cue) in _echoCues) {
                if (id == key.Peer || cue.Ready is not { } ready || ready >= mark.Ended + SilkCombo.EchoDuration ||
                    now - ready >= SilkCombo.EchoGrace) continue;
                if (start == null || ready > start) start = ready;
            }
            var primed = start < mark.Ended + SilkCombo.EchoDuration;
            var until = SilkCombo.EchoUntil(mark.Ended, primed ? start : null);
            var point = new Vector3(mark.Centre.X, mark.Centre.Y, owner.transform.position.z);
            mark.View ??= new StormEchoView();
            mark.View.Draw(point, age, until - now, primed, fold is { } at ? Time.time - at : -1f);
        }
        DropOldEchoes();
    }

    private void DrawEchoCue(ushort peer, GameObject caster, GameObject? target, float now) {
        var anim = caster.GetComponent<tk2dSpriteAnimator>();
        var clip = anim?.CurrentClip?.name;
        var storm = clip == "AirSphere Antic";
        var windup = peer != ComboWire.Self && clip is "AirSphere Antic" or "Silk Charge Antic" or "Silk Charge Antic Zap" or
            "NeedleThrow AnticG" or "NeedleThrow AnticA";
        if (!_echoCues.TryGetValue(peer, out var cue)) {
            if (!storm && !windup) return;
            _echoCues[peer] = cue = new();
        }
        if (windup) cue.Ready ??= now - anim!.ClipTimeSeconds;
        else if (clip is not ("AirSphere Attack" or "Silk Charge" or "Silk Charge Zap" or "NeedleThrow Throwing" or
            "NeedleThrow Out" or "NeedleThrow Thread" or "NeedleThrow Burst")) cue.Ready = null;
        if (storm) cue.Antic ??= now - anim!.ClipTimeSeconds;
        if (cue.Antic is not { } began) return;
        var fraction = (now - began) * 3f;
        if (target == null || fraction >= 1f || !storm && clip != "AirSphere Attack" ||
            (caster.transform.position - target.transform.position).sqrMagnitude > 19f * 19f ||
            !OpenNeedlePath(caster.transform, target.transform)) {
            if (!storm) cue.Antic = null;
            cue.View.Hide();
            return;
        }
        var a = SilkHand(caster);
        var b = SilkHand(target);
        var sign = Mathf.Sign(b.x - a.x);
        cue.View.Antic(a + Vector3.right * (.49f * sign), b - Vector3.right * (.56f * sign), fraction);
    }
}
