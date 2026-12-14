using System.Collections.Generic;
using GlobalSettings;
using SSMP.Util;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly NeedleClash _needleClash = new();
    private readonly List<NailSlash> _localBlades = [];
    private readonly List<(NeedleClash.Swing Swing, Collider2D Blade, Transform Owner)> _needleBlades = [];
    private readonly List<RaycastHit2D> _needleBarriers = [];

    private void ClearNeedleClash() {
        _needleClash.Clear();
        _localBlades.Clear();
        _needleBlades.Clear();
        _needleBarriers.Clear();
    }

    private void TickNeedleClash(HeroController hero, bool enabled, float now) {
        if (!enabled) {
            ClearNeedleClash();
            return;
        }
        _needleClash.BeginFrame(now);
        _needleBlades.Clear();
        if (hero.cState.attacking && !hero.cState.upAttacking && !hero.cState.downAttacking) {
            hero.GetComponentsInChildren(false, _localBlades);
            foreach (var slash in _localBlades) {
                if (slash.isActiveAndEnabled && slash.IsDamagerActive && slash.EnemyDamager != null &&
                    slash.TryGetComponent<PolygonCollider2D>(out var blade) && blade.enabled)
                    AddBlade(hero.transform, blade, slash.EnemyDamager.direction, hero.cState.facingRight);
            }
            _localBlades.Clear();
        }
        foreach (var attack in RemoteAttackComponent.Active) {
            if (attack == null || !attack.TryGetComponent<PolygonCollider2D>(out var blade) || !blade.enabled ||
                attack.transform.parent is not { name: "Slash Parent" } parent ||
                !attack.TryGetComponent<DamageEnemies>(out var damager) ||
                !attack.TryGetComponent<MeshRenderer>(out var mesh) || !mesh.enabled || mesh.forceRenderingOff)
                continue;
            foreach (var id in _checkedMembers) {
                if (!ActionPeer(id, out var actor) || !parent.IsChildOf(actor.transform)) continue;
                AddBlade(actor.transform, blade, damager.direction, actor.transform.localScale.x < 0);
                break;
            }
        }

        for (var i = 0; i < _needleBlades.Count; i++) {
            var (first, a, owner) = _needleBlades[i];
            for (var j = i + 1; j < _needleBlades.Count; j++) {
                var (second, b, other) = _needleBlades[j];
                if (!NeedleClash.Facing(first, second, other.position.x - owner.position.x)) continue;
                var distance = a.Distance(b);
                if (!distance.isValid || distance.distance > .02f || !OpenNeedlePath(owner, other)) continue;
                if (_needleClash.Touch(first, second, now) is { } beat)
                    PlayNeedleClash((distance.pointA + distance.pointB) * .5f, beat);
            }
        }

        void AddBlade(Transform owner, Collider2D blade, float direction, bool right) {
            if (direction != (right ? 0f : 180f)) return;
            var swing = _needleClash.Track(owner.GetInstanceID(), blade.GetInstanceID(), right, now);
            _needleBlades.Add((swing, blade, owner));
        }
    }

    private bool OpenNeedlePath(Transform a, Transform b) {
        Physics2D.Linecast(a.position, b.position, new ContactFilter2D().NoFilter(), _needleBarriers);
        foreach (var hit in _needleBarriers) {
            var obstacle = hit.collider;
            if (!obstacle.transform.IsChildOf(a) && !obstacle.transform.IsChildOf(b) &&
                (IsGroundForThePlayer(obstacle) || obstacle.GetComponentInParent<TransitionPoint>() != null)) return false;
        }
        return true;
    }

    private static void PlayNeedleClash(Vector3 point, NeedleClash.Beat beat) {
        var spark = beat.Precise || beat.Streak >= 3 ? Effects.NailClashParryEffect : Effects.NailClashParryEffectSmall;
        if (spark != null) spark.Spawn(point);
        var sound = Effects.NailClashParrySound;
        if (sound.Clip == null) return;
        var pitch = 1f + .045f * (beat.Streak - 1) + (beat.Precise ? .06f : 0f);
        sound.PitchMin *= pitch;
        sound.PitchMax *= pitch;
        sound.Volume *= beat.Precise ? .85f : .65f;
        sound.SpawnAndPlayOneShot(point);
    }
}

internal sealed class NeedleClash {
    internal readonly record struct Swing(int Owner, int Blade, bool Right, float Started);
    internal readonly record struct Beat(bool Precise, int Streak);
    private readonly record struct Contact(Swing A, Swing B, float At, int Streak);
    private Dictionary<int, Swing> _previous = [];
    private Dictionary<int, Swing> _active = [];
    private readonly List<Contact> _contacts = [];

    internal void Clear() {
        _active.Clear();
        _previous.Clear();
        _contacts.Clear();
    }

    internal void BeginFrame(float now) {
        (_previous, _active) = (_active, _previous);
        _active.Clear();
        for (var i = _contacts.Count - 1; i >= 0; i--) {
            var c = _contacts[i];
            if (now - c.At > 1.2f && (!_previous.ContainsKey(c.A.Blade) || !_previous.ContainsKey(c.B.Blade)))
                _contacts.RemoveAt(i);
        }
    }

    internal Swing Track(int owner, int blade, bool right, float now) {
        if (!_previous.TryGetValue(blade, out var swing) || swing.Owner != owner)
            swing = new Swing(owner, blade, right, now);
        return _active[blade] = swing;
    }

    internal static bool Facing(Swing a, Swing b, float dx) =>
        a.Owner != b.Owner && a.Right != b.Right && (a.Right ? dx > 0 : dx < 0);

    internal Beat? Touch(Swing a, Swing b, float now) {
        if (a.Owner > b.Owner) (a, b) = (b, a);
        var streak = 1;
        for (var i = 0; i < _contacts.Count; i++) {
            var prior = _contacts[i];
            if (prior.A.Owner != a.Owner || prior.B.Owner != b.Owner) continue;
            if (prior.A == a || prior.B == b) return null;
            if (now - prior.At <= 1.2f) streak = System.Math.Min(5, prior.Streak + 1);
            _contacts.RemoveAt(i);
            break;
        }
        _contacts.Add(new Contact(a, b, now, streak));
        return new Beat(System.Math.Abs(a.Started - b.Started) <= .045f, streak);
    }
}
