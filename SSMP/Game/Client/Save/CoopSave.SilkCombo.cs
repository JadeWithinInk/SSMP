using System;
using System.Collections.Generic;
using SSMP.Networking.Packet.Data;
using UnityEngine;
using Logger = SSMP.Logging.Logger;
using Point = System.Numerics.Vector2;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private sealed class ComboEffect(ComboShow show, float started, ComboPair? pair) {
        internal ComboShow Show = show;
        internal readonly ComboPair? Pair = pair;
        internal readonly SilkComboView View = new();
        internal readonly StormMotion? Storm = show.LiveStorm ? new(started, show.Radius) : null;
        internal readonly StormVisibility? Visibility = show.LiveStorm ? new() : null;
        internal readonly PierceSpin? Spin = pair != null && show.Form == ComboForm.Pierce ? new() : null;
        internal LanceAttack? Lance;
        internal LanceContact NailTarget;
        internal readonly GuardBattle? Guard = show.Form == ComboForm.StormGuard ? new() : null;
        internal readonly RuneBattle? Rune = show.Form == ComboForm.RuneSurge ? new() : null;
        internal float Started = started;
        internal float NextHit;
        internal float GrewAt = pair is { } active ? Mathf.Max(active.A.At, active.B.At) : float.NegativeInfinity;
        internal bool Hit;
        internal bool Includes(ushort id) => Show.First == id || Show.Second == id;
    }

    private readonly SilkCombo _combos = new();
    private readonly List<ComboEffect> _comboEffects = [];
    private readonly Dictionary<Guid, ulong> _comboVersions = [];
    private readonly Queue<(Guid Token, ulong Version, float Until)> _comboReceipts = new();
    private ulong _comboCastId;
    private ulong _comboRevision;
    private bool _comboEnabled;
    private bool _comboHost;
    private bool _comboPlaying;
    private bool _comboError;
    private float _comboSince;

    private bool ComboSession => _comboEnabled && _actionCheck != 0 && _checkKey == _actionCheck &&
        _actionRoom == ClientManager.RoomsEntered && InActionSession && _visit > 0 &&
        ActionSettings() is { CoopActions: true, CoopSilkCombos: true } && EncounterDps.Paused?.Invoke() != true;

    private bool ComboReady => ComboSession && PlayingActions(HeroController.instance);

    private static Point ComboPoint(Vector2 v) => new(v.x, v.y);
    private static Vector2 ComboVector(Point p) => new(p.X, p.Y);

    internal static bool ComboIntersection(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 left,
        out Vector2 right) {
        var hit = SilkCombo.Intersection(ComboPoint(a), ComboPoint(b), ComboPoint(c), ComboPoint(d), out var l, out var r);
        left = ComboVector(l);
        right = ComboVector(r);
        return hit;
    }

    private bool CrossedComboStorm(Vector2 start, Vector2 current, out Vector2 entry, out GameObject caster,
        out Vector2 eye) {
        var nearest = float.PositiveInfinity;
        var linked = false;
        var hit = default(Vector2);
        var centre = default(Vector2);
        GameObject? source = null;
        EchoMark? selected = null;
        foreach (var id in _checkedMembers) {
            if (!ActionPeer(id, out var actor) || !_combos.CanEnterStorm(id, _comboHost) ||
                actor.GetComponent<tk2dSpriteAnimator>()?.CurrentClip?.name != "AirSphere Attack") continue;
            Consider(id, actor, SilkHand(actor), null);
        }
        var now = Time.unscaledTime;
        foreach (var (key, mark) in _echoes) {
            if (key.Peer == ComboWire.Self || mark.Use.Spent || now < mark.Ended ||
                now >= SilkCombo.EchoUntil(mark.Ended, EchoWindup(false)) || !ActionPeer(key.Peer, out var actor))
                continue;
            Consider(key.Peer, actor, ComboVector(mark.Centre), mark);
        }
        if (selected != null) selected.Use.Preview(Time.time);
        entry = hit;
        eye = centre;
        caster = source!;
        return source != null;

        void Consider(ushort id, GameObject actor, Vector2 origin, EchoMark? mark) {
            if (!SilkCombo.ThroughStorm(ComboPoint(start), ComboPoint(current), ComboPoint(origin), out var point))
                return;
            var relation = ComboRelation(ComboWire.Self, id);
            var paired = relation == ComboLink.Linked;
            var distance = (ComboVector(point) - start).sqrMagnitude;
            if (relation == ComboLink.Blocked || linked && !paired || linked == paired && distance >= nearest) return;
            nearest = distance;
            hit = ComboVector(point);
            centre = origin;
            source = actor;
            selected = mark;
            linked = paired;
        }
    }

    private bool HasComboWeb(ushort first, ushort second) {
        foreach (var fx in _comboEffects) {
            if (fx.Show.Form == ComboForm.Web && fx.Includes(first) && fx.Includes(second)) return true;
        }
        return false;
    }

    private SeenSilk? WebPartner(ushort caster) {
        var now = Time.unscaledTime;
        if (caster == ComboWire.Self || caster == _cross.Peer) {
            if (!_cross.Joined || _cross.Suspended || _cross.Peer is not { } peer ||
                !_vitals.TryGetValue(peer, out var sample) || !_playerData.TryGetValue(peer, out var player) ||
                !sample.RecentSilk(player.LastRoomOrder, now) || !sample.Silk.IsLive ||
                sample.Silk.Token != _cross.Signal.Echo || sample.Silk.Echo != _cross.Signal.Token) return null;
            return new(caster == ComboWire.Self ? peer : ComboWire.Self, _cross.Signal.Pair);
        }
        var seen = SilkAt(caster, now);
        return seen != default && seen != SeenSilk.Pending && seen.Matches(caster, SilkAt(seen.Peer, now))
            ? seen : null;
    }

    private bool ComboActor(ushort peer, out GameObject body) {
        if (peer != ComboWire.Self) return ActionPeer(peer, out body);
        var hero = HeroController.instance;
        body = hero.gameObject;
        return _rescue == null && hero.isActiveAndEnabled && !hero.cState.dead && !hero.cState.hazardDeath &&
            !hero.cState.hazardRespawning && !hero.cState.transitioning && PlayerData.instance.health > 0;
    }

    private bool PierceAlive(ushort id, float now) => id == ComboWire.Self ||
        _vitals.TryGetValue(id, out var sample) && sample.Read(_playerData[id].LastRoomOrder, now) is { Health: > 0 };

    private bool StillCastingStorm(ushort id) => id == ComboWire.Self
        ? _comboCasting == ComboAction.Storm
        : ActionPeer(id, out var actor) && actor.GetComponent<tk2dSpriteAnimator>()?.CurrentClip?.name == "AirSphere Attack";

    private ComboLink ComboRelation(ushort a, ushort b) {
        if (!ComboActor(a, out var first) || !ComboActor(b, out var second) ||
            !OpenNeedlePath(first.transform, second.transform)) return ComboLink.Blocked;
        return ComboLinkFor(a, b);
    }

    private ComboLink EchoRelation(ComboCast wind, ComboCast echo) {
        if (!ComboActor(wind.Peer, out var first) || !ComboActor(echo.Peer, out var second)) return ComboLink.Blocked;
        Physics2D.Linecast(ComboVector(wind.Start.Position), ComboVector(echo.End),
            new ContactFilter2D().NoFilter(), _needleBarriers);
        foreach (var hit in _needleBarriers) {
            if (!hit.transform.IsChildOf(first.transform) && !hit.transform.IsChildOf(second.transform) &&
                BlocksSilk(hit.collider)) return ComboLink.Blocked;
        }
        return ComboLinkFor(wind.Peer, echo.Peer);
    }

    private ComboLink ComboLinkFor(ushort a, ushort b) {
        var now = Time.unscaledTime;
        var linked = a == ComboWire.Self || b == ComboWire.Self
            ? _cross.Joined && !_cross.Suspended && _cross.Peer == (a == ComboWire.Self ? b : a)
            : SilkAt(a, now).Matches(a, SilkAt(b, now)) && SilkAt(a, now).Peer == b;
        return linked ? ComboLink.Linked : ComboLink.Free;
    }

    private ulong StartCombo(ComboAction action) {
        if (!ComboReady || action == ComboAction.Dash &&
            (!ActionSettings().CoopCrossSilk || !_cross.Joined || _cross.Suspended)) return 0;
        var serial = ++_comboCastId;
        UpdateCombo(serial, action);
        return serial;
    }

    private void UpdateCombo(ulong serial, ComboAction action, float? castTime = null) {
        if (serial == 0 || !ComboSession || action != ComboAction.Cancel && !ComboReady) return;
        var hero = HeroController.instance;
        var now = Time.unscaledTime;
        var input = new ComboInput(action, GuardClock.RunId, serial, castTime ?? now, ComboPoint(SilkHand(hero.gameObject)),
            hero.cState.facingRight);
        var link = input.CanWeave && ActionSettings().CoopCrossSilk ? WebPartner(ComboWire.Self) : null;
        PublishCombo(input with {
            LinkPair = link?.Pair,
            EchoStart = action == ComboAction.Dart ? EchoWindup(false) :
                action == ComboAction.Storm && _stormWindup is { } t && now - t is >= 0f and <= SilkCombo.EchoGrace ? t : null
        }, link);
    }

    private void PublishCombo(ComboInput input, SeenSilk? link) {
        if (IsSceneHost?.Invoke() == true) {
            AcceptCombo(ComboWire.Self, input, input.Time, Time.unscaledTime, link);
        } else if (IsSceneClient?.Invoke() == true) {
            if (input.Action is ComboAction.Bind or ComboAction.Heal or ComboAction.HealFull ||
                input.Action == ComboAction.Cancel && _bindPreviews.TryGetValue(ComboWire.Self, out var preview) &&
                preview.Cue.Serial == input.Serial) {
                var action = input.Action == ComboAction.HealFull ? ComboAction.Heal : input.Action;
                ShowBindCue(new(ComboWire.Self, input.Serial, action), input.Time);
            }
            SendToRoomMembers(input.Packet(_checkKey, _visitRoom, _visit));
        }
    }

    private void ReceiveSilkCombo(CoopSaveUpdate data) {
        try {
            var peer = data.PlayerId;
            var host = IsSceneHost?.Invoke() == true;
            if (!ComboSession || host != _comboHost || !host && IsSceneClient?.Invoke() != true ||
                !SharesVitals(peer) || !_playerData[peer].IsInLocalScene ||
                !ComboWire.Route(data.Part, !host, host)) return;
            var now = Time.unscaledTime;
            if (!ComboWire.Valid(data, _checkKey, _visitRoom, _visit)) return;
            var offset = GuardClock.ClashClockOffset(peer, unchecked((uint) data.Amounts[1]));
            if (offset == null && _vitals.TryGetValue(peer, out var sample) &&
                sample.Read(_playerData[peer].LastRoomOrder, now) != null) offset = now - sample.EstimatedTime(now);
            if (offset == null) return;
            var at = data.PlayTime + offset.Value;
            if (!float.IsFinite(at) || at < _comboSince || now - at is < -.1f or > 1f) return;
            if (data.StateName == StormContact.Name) {
                if (host || !StormContact.Read(data, out var contact)) return;
                var elapsed = Mathf.Max(0f, now - at);
                foreach (var fx in _comboEffects) {
                    if (fx.Show.Token != contact.Token || fx.Storm == null ||
                        !fx.Storm.AcceptContact(data.Sequence, elapsed)) continue;
                    fx.View.StormBeat(ComboVector(contact.Position), elapsed);
                    break;
                }
                return;
            }
            if (data.StateName == BindCue.Name) {
                if (!host && BindCue.Read(data, _checkKey, _visitRoom, _visit, out var cue) &&
                    (cue.Owner == ComboWire.Self || _checkedMembers.Contains(cue.Owner))) ShowBindCue(cue, at);
                return;
            }
            if (data.StateName == StormEchoNotice.Name) {
                if (!host && StormEchoNotice.Read(data, _checkKey, _visitRoom, _visit, out var notice))
                    RememberEcho(notice, at);
                return;
            }
            if (data.StateName == NailContact.Name) {
                if (host && NailContact.Read(data, out var hit)) _nailInbox.Report(peer, hit, at);
                return;
            }
            if (data.StateName == StormReport.Name) {
                if (StormReport.Read(data, out var report)) ReceiveStormReport(peer, report, at);
                return;
            }
            if (host) {
                if (data.StateName == RuneReport.Name) {
                    if (RuneReport.Read(data, out var report) && ActionPeer(peer, out _)) AcceptRunes(peer, report);
                    return;
                }
                if (!ComboInput.Read(data, _checkKey, _visitRoom, _visit, out var input) ||
                    !ActionPeer(peer, out var player)) return;
                var tolerance = 8f + 48f * Mathf.Max(0f, now - at);
                if (((Vector2) SilkHand(player) - ComboVector(input.Position)).sqrMagnitude > tolerance * tolerance)
                    return;
                if (input.Action == ComboAction.Block) {
                    SpendCocoonShield(peer, input);
                    return;
                }
                var link = input.LinkPair.HasValue && ActionSettings().CoopCrossSilk ? WebPartner(peer) : null;
                AcceptCombo(peer, input, at, now, link);
                return;
            }
            if (!ComboShow.Read(data, _checkKey, _visitRoom, _visit, out var wire) ||
                data.TargetId == ComboWire.Self || data.TargetId == peer ||
                _comboVersions.TryGetValue(wire.Token, out var last) && last >= data.Sequence) return;
            var show = wire.Localize(data.TargetId, peer);
            if (show.First == show.Second || show.Form is ComboForm.Web or ComboForm.Sever &&
                !ActionSettings().CoopCrossSilk) return;
            _comboVersions[show.Token] = data.Sequence;
            _comboReceipts.Enqueue((show.Token, data.Sequence, now + 2f));
            if (show.LiveStorm && (_combos.Superseded(show.First, show.FirstCast) ||
                !show.FromEcho && _combos.Superseded(show.Second, show.SecondCast))) return;
            _combos.ObserveStormUse(show, StillCastingStorm);
            if (show.LiveStorm) {
                DiscardPriorEchoes(show.First);
                if (!show.FromEcho) DiscardPriorEchoes(show.Second);
            }
            ApplyCombo(show, Time.time - Mathf.Max(0f, now - at), null);
            if (_pendingTwinHit?.Granted != null) SettleTwinHit();
        } catch (Exception error) {
            ComboFailure(error);
        }
    }

    private void SendCombo(ComboShow show, ComboPair? pair, LanceAttack? lance = null, LanceContact nail = default,
        float age = 0f) {
        SendToRoomMembers(show.Packet(_checkKey, _visitRoom, _visit, GuardClock.RunId, ++_comboRevision, Time.unscaledTime - age));
        ApplyCombo(show, Time.time - age, pair, lance, nail);
    }

    private void ApplyCombo(ComboShow show, float started, ComboPair? pair, LanceAttack? lance = null,
        LanceContact nail = default) {
        if (show.FromEcho) TakeEcho(show);
        if (_pendingTwinHit is { } pending) pending.Granted ??= pending.Claim.Result(show);
        if (show.Form == ComboForm.Cocoon) {
            ShowBindCue(new(show.First, show.FirstCast, ComboAction.Cancel), started);
            ShowBindCue(new(show.Second, show.SecondCast, ComboAction.Cancel), started);
        }
        var impact = show.WebImpact;
        var latency = Time.time - started;
        CocoonCrack? crack = show is { Form: ComboForm.Cocoon, Phase: ComboPhase.Live, Mask: 1 or 2 }
            ? new(started, show.Radius) : null;
        if (impact) {
            started -= show.D.Y;
            if (Time.time - started >= show.Duration) return;
        }
        if (show.Form == ComboForm.Lance && show.Phase == ComboPhase.Live) {
            if (latency + show.Lance.Age >= show.Duration) return;
            started = Time.time - show.Lance.PlaybackStartAge(latency);
        }
        if (show.Form == ComboForm.RuneSurge && show.Phase == ComboPhase.Live) {
            started -= show.C.X;
            if (Time.time - started >= show.Duration) return;
        }
        for (var i = _comboEffects.Count - 1; i >= 0; i--) {
            var prior = _comboEffects[i];
            if (prior.Show.Token == show.Token && show.Form == ComboForm.Pierce &&
                prior.Show.Form == ComboForm.Pierce && show.Phase != ComboPhase.Stop) {
                // Live and Burst share one clock and one set of per-enemy contacts.
                if (show.ReplacesPierceTrail(prior.Show)) prior.Show = show;
                return;
            }
            if (prior.Show.Token == show.Token && (prior.Rune != null || show.Form == ComboForm.RuneSurge)) {
                if (!RuneSurge.Follows(prior.Show, show)) return;
                if (show.Phase == ComboPhase.Stop) RemoveCombo(i);
                else ApplyRunes(prior, show, started);
                return;
            }
            if (show is { Form: ComboForm.DoubleStitch, Phase: ComboPhase.Burst, StitchIndex: 3 } &&
                prior.Show is { Form: ComboForm.DoubleStitch, Phase: ComboPhase.Burst, StitchIndex: < 3 } &&
                prior.Show.First == show.First && prior.Show.FirstCast == show.FirstCast &&
                prior.Show.StitchTarget == show.StitchTarget) prior.View.CutDoubleStitch();
            if (prior.Show.Token == show.Token && (prior.Guard != null || show.Form == ComboForm.StormGuard)) {
                if (StormGuard.Follows(prior.Show, show)) ApplyStormGuard(prior, show, started);
                return;
            }
            if (prior.Show.Token == show.Token && show.Phase == ComboPhase.Live &&
                prior.Show.Phase == ComboPhase.Live) {
                if (show.Form == ComboForm.Lance || prior.Show.Form == ComboForm.Lance) {
                    UpdateLance(prior, show, latency);
                    return;
                }
                if (show.Form == ComboForm.Web) {
                    if (impact) prior.View.WebHit(ComboVector(show.C), latency);
                    prior.Show = show;
                    prior.Started = started;
                    return;
                }
                prior.Show = show;
                if (prior.Storm != null) {
                    prior.Storm.Refresh(started, show.Radius, show.Mask != 0);
                    prior.Started = started;
                } else if (crack.HasValue) {
                    prior.View.BrokenShell ??= crack;
                    if (prior.Includes(ComboWire.Self)) {
                        _twin.Arm(show.First == ComboWire.Self ? show.FirstCast : show.SecondCast, false);
                    }
                }
                return;
            }
            if (prior.Show.Token == show.Token || show.ReplacesPierceTrail(prior.Show) ||
                show.SupersedesWeb(prior.Show) ||
                show.Form == ComboForm.Web && show.Phase == ComboPhase.Live &&
                prior.Show.Form == ComboForm.Web && prior.Includes(show.First) && prior.Includes(show.Second)) {
                if (prior.View.BrokenShell is { } hit && hit.Carries(prior.Show, show, Time.time)) crack = hit;
                RemoveCombo(i, prior.Show.Token != show.Token);
            }
        }
        if (show.Phase != ComboPhase.Stop && (!ComboActor(show.First, out _) || !ComboActor(show.Second, out _)))
            return;
        if (show.Form == ComboForm.Cocoon && (show.First == ComboWire.Self || show.Second == ComboWire.Self)) {
            var mine = show.First == ComboWire.Self;
            var serial = mine ? show.FirstCast : show.SecondCast;
            var chosen = (show.Mask & (mine ? 1 : 2)) != 0;
            if (show.Phase == ComboPhase.Live) {
                _twin.Arm(serial, show.Mask == 0);
            } else {
                var success = show.Phase == ComboPhase.Burst;
                if (success) _twin.Arm(serial, false);
                EndTwinCocoon(serial, success, chosen);
            }
        }
        if (show.Phase == ComboPhase.Stop) return;
        if (show.Form == ComboForm.DoubleStitch && show.Phase == ComboPhase.Burst) {
            if (latency >= show.Duration) return;
            started = Mathf.Max(started, Time.time - .025f);
        }
        var effect = new ComboEffect(show, started, pair) { Lance = lance, NailTarget = nail };
        effect.View.BrokenShell = crack;
        _comboEffects.Add(effect);
        if (!show.FromEcho) TakeEcho(show);
        if (show.EchoBeat) ShowEchoBeat(show, latency + show.Lance.Age);
        if (effect.Rune != null) ApplyRunes(effect, show, started);
        if (effect.Guard != null) ApplyStormGuard(effect, show, started);
        if (show.Form == ComboForm.Lance) ShowLanceContact(effect, show, 0, latency);
        if (impact) effect.View.WebHit(ComboVector(show.C), latency);
        if (show.LiveStorm && show.Mask != 0) effect.Storm!.Refresh(started, show.Radius, true);
        if (show.Phase == ComboPhase.Burst &&
            show.Form is ComboForm.Storm or ComboForm.Corridor or ComboForm.Pierce or ComboForm.Cocoon or ComboForm.DoubleStitch) {
            var carrier = show.Form == ComboForm.Pierce && ComboActor(show.First, out var dart)
                ? (Vector2) SilkHand(dart) : default;
            effect.View.Draw(show, ComboVector(show.A), ComboVector(show.B), ComboVector(show.C), ComboVector(show.D),
                Time.time - started, carrier: carrier);
        }
    }

    private void RemoveCombo(int index, bool cancel = true) {
        var effect = _comboEffects[index];
        _comboEffects.RemoveAt(index);
        var show = effect.Show;
        if (effect.Guard != null) EndStormGuard(effect);
        if (cancel && show.Form == ComboForm.Cocoon && show.Phase == ComboPhase.Live) {
            if (show.First == ComboWire.Self) EndTwinCocoon(show.FirstCast, false, false);
            if (show.Second == ComboWire.Self) EndTwinCocoon(show.SecondCast, false, false);
        }
        effect.Visibility?.Clear();
        effect.View.Clear();
        EndComboStrikes(show.Token);
    }

    private void ForgetComboPlayer(ushort peer) {
        ForgetEchoes(peer);
        ForgetBindCue(peer);
        _nailInbox.Forget(peer);
        _combos.Forget(peer, Time.unscaledTime);
        for (var i = _comboEffects.Count - 1; i >= 0; i--) {
            if (_comboEffects[i].Includes(peer)) RemoveCombo(i);
        }
    }

    private void ClearSilkCombos() {
        ClearStormEchoes();
        _comboEnabled = false;
        _comboPlaying = false;
        _comboSince = Time.unscaledTime;
        _combos.Clear(_comboSince);
        _comboVersions.Clear();
        _comboReceipts.Clear();
        while (_comboEffects.Count != 0) RemoveCombo(_comboEffects.Count - 1);
        ClearTwinCocoon();
        ClearStormGuard();
        foreach (var cast in _runeCasts) cast.Watch.Dispose();
        _runeCasts.Clear();
        _nailInbox.Clear();
        _paleBlades.Clear();
        ClearComboCasts();
    }

    private void BeginCombo(ComboPair pair) {
        var a = pair.A;
        var b = pair.B;
        if (pair.Form == ComboForm.Pierce && b.Start.Action == ComboAction.Dart ||
            pair.Form == ComboForm.Lance && b.Start.Action == ComboAction.Silk ||
            pair.Form is ComboForm.StormGuard or ComboForm.RuneSurge && b.Start.Action == ComboAction.Storm) (a, b) = (b, a);
        var (radius, duration) = pair.Form switch {
            ComboForm.Web => (SilkCombo.WebRadius, SilkCombo.WebDuration),
            ComboForm.Storm => (StormMotion.VortexRadius, 2f),
            ComboForm.Corridor => (1.65f, 2f),
            ComboForm.Cross => (1.45f, .55f),
            ComboForm.Pierce => (PierceSpin.PathRadius, SilkComboView.RiftDuration),
            ComboForm.Lance => (SpiralLance.Radius, SpiralLance.Lifetime),
            ComboForm.StormGuard => (SilkCombo.StormRadius, StormGuard.Window),
            ComboForm.RuneSurge => (RuneSurge.Range, RuneSurge.Wait),
            ComboForm.Sever => (.55f, .42f),
            _ => (1.45f, 3f)
        };
        var show = new ComboShow(Guid.NewGuid(), pair.Form, ComboPhase.Live, 0, a.Peer, b.Peer,
            a.Start.Serial, b.Start.Serial, a.Start.Position, b.Start.Position, default, default, radius, duration);
        LanceAttack? lance = null;
        if (pair.Form == ComboForm.Web && (a.Start.Nails || b.Start.Nails)) show = show with { Mask = 2 };
        if (pair.Form == ComboForm.RuneSurge) {
            var ended = a.State == ComboAction.StormEnd;
            show = show with {
                A = ended ? a.End : a.Start.Position,
                Mask = ended ? 1 : 0,
                C = new(Mathf.Max(0f, Time.unscaledTime - b.At), 0f)
            };
        } else if (pair.Form == ComboForm.StormGuard) {
            show = show with { C = new(Mathf.Max(0f, Time.unscaledTime - b.At), 0f) };
        } else if (pair.Form == ComboForm.Lance) {
            show = show with { B = pair.Eye };
            lance = BeginLance(ref show, pair.Entry);
            if (lance == null) return;
        } else if (pair.Form == ComboForm.Cross) {
            show = show with { B = a.End, C = b.Start.Position, D = b.End };
        } else if (pair.Form == ComboForm.Pierce) {
            show = show with { A = pair.Entry, B = a.End, C = pair.Eye };
        }
        if (pair.EchoTwin) show = show with { B = b.End };
        if (show.CanResonate) {
            show = show with {
                FromEcho = pair.EchoTwin || !show.TwinStorm && b.State == ComboAction.StormEnd,
                EchoBeat = _echoClock.Grant(show, Time.unscaledTime)
            };
        }
        StopReplacedWebs(show);
        SendCombo(show, pair, lance);
    }

    private void StopReplacedWebs(ComboShow show) {
        for (var i = _comboEffects.Count - 1; i >= 0; i--) {
            var prior = _comboEffects[i].Show;
            if (show.SupersedesWeb(prior)) SendCombo(prior with { Phase = ComboPhase.Stop }, null);
        }
    }

    private void BeginLinkedWeb(ComboShow web) {
        if (!ComboActor(web.First, out var first) || !ComboActor(web.Second, out var second)) return;
        foreach (var fx in _comboEffects) {
            if (!fx.Show.LinkedWeb || !fx.Includes(web.First) || !fx.Includes(web.Second) ||
                fx.Show.SecondCast != web.SecondCast) continue;
            web = web with { Token = fx.Show.Token };
            break;
        }
        SendCombo(web with { A = ComboPoint(SilkHand(first)), B = ComboPoint(SilkHand(second)) }, null);
    }

    private void TickSilkCombos(bool enabled, bool playing, bool silk, float now) {
        try {
            var host = IsSceneHost?.Invoke() == true;
            if (!enabled || !host && IsSceneClient?.Invoke() != true) {
                if (_comboEnabled) ClearSilkCombos();
                return;
            }
            if (!_comboEnabled || _comboHost != host) {
                ClearSilkCombos();
                _comboHost = host;
                _comboEnabled = true;
            }
            if (_echoSlow != null && (!playing || now >= _echoRelease)) ReleaseEchoSlow();
            if (EncounterDps.Paused?.Invoke() == true) return;
            if (host) PublishEchoes(now);
            else _combos.ReleaseStorms(StillCastingStorm);
            TickComboCasts();
            SettleStormHit();
            TickTwinCocoon();
            if (_comboPlaying && !playing) {
                _stormWindup = null;
                _echoAntic = null;
                ForgetEchoes(ComboWire.Self);
                ForgetBindCue(ComboWire.Self);
                _combos.Forget(ComboWire.Self, now);
                _nailInbox.Forget(ComboWire.Self);
            }
            _comboPlaying = playing;
            TickPaleNails(playing, now);
            while (_comboReceipts.Count != 0 && _comboReceipts.Peek().Until <= now) {
                var item = _comboReceipts.Dequeue();
                if (_comboVersions.TryGetValue(item.Token, out var version) && item.Version == version)
                    _comboVersions.Remove(item.Token);
            }
            if (host) {
                while (_combos.Match(now, silk, ComboRelation, StillCastingStorm, StillBinding,
                    LanceOpen, GuardOpen, RuneOpen, EchoRelation, BindDistanceSquared) is { } pair)
                    BeginCombo(pair);
                PublishBindCues(now);
                while (_combos.TakeLinkedWeb(WebPartner) is { } web) {
                    if (silk) BeginLinkedWeb(web);
                }
            }
            DrawStormEchoes(now);
            DrawBindCues(now);
            CollectRuneCasts();
            for (var i = _comboEffects.Count - 1; i >= 0; --i) {
                var fx = _comboEffects[i];
                var show = fx.Show;
                if (!ComboActor(show.First, out var first) || !ComboActor(show.Second, out var second) ||
                    show.LiveStorm && (_combos.Superseded(show.First, show.FirstCast) ||
                        !show.FromEcho && _combos.Superseded(show.Second, show.SecondCast)) ||
                    show.Form == ComboForm.Pierce && (fx.Pair is { Cancelled: true } ||
                        !PierceAlive(show.First, now) || !PierceAlive(show.Second, now)) ||
                    !playing && fx.Includes(ComboWire.Self) && show.Form is not ComboForm.Web ||
                    !silk && show.Form is ComboForm.Web or ComboForm.Sever ||
                    show.LinkedWeb && (host || fx.Includes(ComboWire.Self)) && !show.MatchesLink(WebPartner(show.First)) ||
                    show.Phase == ComboPhase.Live && show.Form == ComboForm.Cocoon &&
                    (((Vector2) (first.transform.position - second.transform.position)).sqrMagnitude > 36f ||
                     !OpenNeedlePath(first.transform, second.transform))) {
                    if (host && fx.Guard == null) SendCombo(show with { Phase = ComboPhase.Stop }, fx.Pair);
                    else {
                        if (host) StopStormGuard(fx);
                        RemoveCombo(i);
                    }
                    continue;
                }
                if (fx.Guard != null) {
                    if (!TickStormGuard(fx, first, second)) RemoveCombo(i);
                    continue;
                }
                if (fx.Rune != null) {
                    if (!TickRunes(fx, first, second)) RemoveCombo(i);
                    continue;
                }
                var age = Time.time - fx.Started;
                if (host && show.Form == ComboForm.DoubleStitch && show.Phase == ComboPhase.Live &&
                    fx.Pair is { } stitch && (age >= DoubleStitch.Delay || !stitch.B.Storming || stitch.Cancelled)) {
                    FinishDoubleStitch(fx, stitch, second, age);
                    continue;
                }
                if (age >= show.Duration) {
                    RemoveCombo(i);
                    continue;
                }
                if (show.Form == ComboForm.Lance) {
                    TickLance(fx, first, second, age, i);
                    continue;
                }
                var a = ComboVector(show.A);
                var b = ComboVector(show.B);
                if (show.Phase == ComboPhase.Live && show.Form is not (ComboForm.Cross or ComboForm.Pierce or ComboForm.DoubleStitch) &&
                    !(show.LiveStorm && show.Mask != 0)) {
                    a = SilkHand(first);
                    if (!show.FromEcho || !show.LiveStorm) b = SilkHand(second);
                }
                if (host && show.Form == ComboForm.Web) {
                    if (fx.Pair is { Cancelled: true }) {
                        SendCombo(show with { Phase = ComboPhase.Stop }, fx.Pair);
                        continue;
                    }
                    _webHits.Clear();
                    StrikeCombo(show.Form, a, b, show.Radius, 10, show.Token);
                    foreach (var hit in _webHits) SendCombo(show.WithWebHit(ComboPoint(hit), age), fx.Pair);
                } else if (fx.Pair is { } active && (show.Phase == ComboPhase.Live || fx.Spin != null) &&
                    !TickComboHit(fx, active, a, b, age, now)) continue;
                if (fx.Storm is { } motion)
                    fx.Visibility!.Apply(first, second, motion.Opacity(Time.time), show.Form == ComboForm.Corridor, show.FromEcho);
                var transfer = show.Form == ComboForm.Cocoon && show.Phase == ComboPhase.Burst && show.Mask != 0;
                var carrier = show.Form == ComboForm.Pierce ? (Vector2) SilkHand(first) : default;
                if (host && fx.Spin is { } spin && age < PierceSpin.Window) {
                    StrikeCombo(ComboForm.Pierce, carrier, carrier, PierceSpin.Radius + PierceSpin.Margin, 0,
                        show.Token, spin: spin, spinAge: age, right: b.x >= a.x);
                }
                fx.View.Draw(fx.Show, a, b, ComboVector(show.C), ComboVector(fx.Show.D), Time.time - fx.Started, fx.Storm,
                    transfer ? (Vector2) SilkHand(first) - a : default,
                    transfer ? (Vector2) SilkHand(second) - b : default, carrier);
                if (show.Form == ComboForm.Pierce) fx.View.SetRiftVisibility(first, second, age);
            }
        } catch (Exception error) {
            ClearSilkCombos();
            ComboFailure(error);
        }
    }

    private bool TickComboHit(ComboEffect fx, ComboPair pair, Vector2 a, Vector2 b, float age, float now) {
        var show = fx.Show;
        var form = show.Form;
        var radius = show.Radius;
        var token = show.Token;
        if (pair.Cancelled) {
            SendCombo(show with { Phase = ComboPhase.Stop }, pair);
            return false;
        }
        switch (form) {
            case ComboForm.Sever:
                if (!fx.Hit && age >= .08f) {
                    fx.Hit = true;
                    StrikeCombo(form, a, b, radius, 15, token);
                }
                break;
            case ComboForm.Cross:
                if (!fx.Hit && age >= .2f && ComboIntersection(a, b, ComboVector(show.C), ComboVector(show.D),
                    out var left, out var right)) {
                    fx.Hit = true;
                    StrikeCombo(form, left, right, radius, 20, token);
                }
                break;
            case ComboForm.Pierce:
                var damage = fx.Spin!.TakePass(age);
                if (damage == 0) break;
                var impact = StrikeCombo(form, a, b, PierceSpin.PathRadius, damage, token);
                if (show.Phase == ComboPhase.Burst || impact is not { } centre) break;
                var bloom = show with {
                    Phase = ComboPhase.Burst,
                    D = ComboPoint(centre),
                    Radius = PierceSpin.Radius
                };
                SendCombo(bloom, pair, age: age);
                break;
            case ComboForm.Storm:
            case ComboForm.Corridor:
                return TickStorm(fx, pair, a, b, now);
            case ComboForm.Cocoon:
                if (pair.Healed) {
                    var burst = show with {
                        Phase = ComboPhase.Burst,
                        Mask = pair.BlueMask,
                        C = new(show.Mask, 0f),
                        A = ComboPoint(a),
                        B = ComboPoint(b),
                        Radius = 2.8f,
                        Duration = .62f
                    };
                    StrikeCombo(form, a, b, burst.Radius, 0, token, true);
                    SendCombo(burst, pair);
                    return false;
                }
                break;
        }
        return true;
    }

    private bool TickStorm(ComboEffect fx, ComboPair pair, Vector2 a, Vector2 b, float now) {
        var show = fx.Show with { EchoBeat = false };
        var left = a;
        var right = b;
        if (show.Form == ComboForm.Storm) left = right = (a + b) * .5f;
        if (pair.EchoTwin) {
            var age = fx.Storm!.Age(Time.time);
            if (pair.FoldEcho(age)) {
                if (show.Mask == 0) SendCombo(show with { Mask = 2, A = ComboPoint(a), B = ComboPoint(b) }, pair);
                if (fx.Storm.Fold(Time.time) >= 1f) {
                    SendCombo(show with { Phase = ComboPhase.Stop }, pair);
                    return false;
                }
                return true;
            }
        } else if (pair.FinalWave) {
            var wave = show with {
                Phase = ComboPhase.Burst,
                A = ComboPoint(a),
                B = ComboPoint(b),
                Radius = show.Radius + 1.15f,
                Duration = .42f
            };
            StrikeCombo(show.Form, left, right, wave.Radius, 10, show.Token, true);
            SendCombo(wave, pair);
            return false;
        }
        if (!pair.EchoTwin && pair.EndedStorm != 0) {
            if (pair.StormWaitExpired(now)) {
                SendCombo(show with { Phase = ComboPhase.Stop }, pair);
                return false;
            }
            if (show.Mask == 0) {
                SendCombo(show with { Mask = pair.EndedStorm, A = ComboPoint(a), B = ComboPoint(b) }, pair);
            }
            return true;
        }
        var extension = Mathf.Min(pair.A.Extended, pair.B.Extended);
        if (pair.Grow && extension > fx.GrewAt) {
            fx.GrewAt = Mathf.Max(pair.A.Extended, pair.B.Extended);
            show = show with {
                Radius = show.Form == ComboForm.Storm
                    ? StormMotion.ExtendVortex(show.Radius)
                    : Mathf.Min(show.Radius + .48f, 2.7f)
            };
            SendCombo(show, pair);
        }
        if (Time.time >= fx.NextHit) {
            fx.NextHit = Time.time + SilkCombo.StormInterval;
            var impact = StrikeCombo(show.Form, left, right, show.Radius, 4, show.Token);
            fx.View.StormBeat(impact);
            if (impact is { } point) {
                var contact = new StormContact(show.Token, ComboPoint(point));
                SendToRoomMembers(contact.Packet(_checkKey, _visitRoom, _visit, GuardClock.RunId, ++_comboRevision, now));
            }
        }
        return true;
    }

    private void ComboFailure(Exception error) {
        if (_comboError) return;
        _comboError = true;
        Logger.Warn($"Silk combo skipped: {error}");
    }
}
