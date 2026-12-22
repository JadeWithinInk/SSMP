using System;
using System.Collections.Generic;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal static class CreatureMotion {
    private static readonly HashSet<string> StandNames = new(StringComparer.OrdinalIgnoreCase) {
        "Idle", "Pause", "Wait", "Lurking", "Underground"
    };

    internal static bool IsStand(string state) => StandNames.Contains(state);

    internal static bool RepeatsStand(CoopSaveUpdate step) =>
        step.PartCount == 0 && step.PartnerKey == step.StateName && IsStand(step.StateName);

    internal static bool IsEffect(string machine) => machine is "Multicircle" or "Fly Anim";

    internal static bool WaitForWindUp(CoopSaveUpdate step, float played, float length, float now) {
        if (!(played >= 0f && played < length) || !float.IsFinite(length)) return false;
        step.WindUpUntil ??= now + (length - played) + 0.25f;
        return now < step.WindUpUntil;
    }

    private const float JellyLaunchSeconds = .05f;
    private const float JellyMaxTurn = 30f;

    internal static float? LaunchRotation(string? from, CoopSaveUpdate step, float elapsed, float? current = null) {
        if (step.StateName != "Fire" || from != "Antic" || step.PartnerKey != from || step.FsmName != "Control" ||
            step.PartCount != 0 || elapsed is not (>= 0f and < JellyLaunchSeconds) || current == null && elapsed != 0f ||
            step.Values.Count < 4 || !float.IsFinite(step.Values[3])) {
            return null;
        }

        if (current is { } angle) {
            if (!float.IsFinite(angle)) return null;
            var delta = System.Math.IEEERemainder((double) step.Values[3] - angle, 360d);
            if (System.Math.Abs(delta) > JellyMaxTurn) return null;
        }

        var creature = step.ObjectPath.Substring(step.ObjectPath.LastIndexOf('/') + 1);
        return creature.StartsWith("Bay Jelly Tiny", StringComparison.Ordinal) ? step.Values[3] : null;
    }

    internal static bool ContinuesFlight(string creature, CoopSaveUpdate step) =>
        step.PartCount == 0 && step.FsmName == "Control" && (step.PartnerKey, step.StateName) switch {
            ("Point A", "Point B") or ("Point B", "Point A") =>
                creature.StartsWith("Bay Gull Small", StringComparison.Ordinal),
            ("Fly To Shoot", "Shoot Antic") => creature.StartsWith("Bay Pirate Cannon", StringComparison.Ordinal),
            ("Fly Aggro", "Attack Type") => creature.StartsWith("Bay Pirate Hook Fly", StringComparison.Ordinal),
            _ => false
        };

    internal static bool IsAuxiliary(string machine, CoopSaveUpdate step, bool isStateStep) =>
        RepeatsStand(step) || isStateStep && IsEffect(machine);

    internal static bool AlreadySettled(string? current, CoopSaveUpdate step) =>
        step.PartCount == 0 && step.Sequence == 0 && step.Key == 0 && step.Names.Count == 0 &&
        current == step.StateName && IsStand(step.StateName);

    internal static bool SameEntrance(string? from, CoopSaveUpdate step) =>
        string.IsNullOrEmpty(from) || step.PartnerKey.Length == 0 || step.PartnerKey == from;

    internal static int ReplayStart(
        IReadOnlyList<(ClientPlayerData Player, CoopSaveUpdate Step)> steps, IReadOnlyList<(string? From, string State)> played,
        Predicate<string> isAttack
    ) {
        var past = 0;
        var next = 0;
        for (var i = 0; i < steps.Count && next < played.Count; i++) {
            var step = steps[i].Step;
            for (var j = next; j < played.Count; j++) {
                var local = played[j];
                if (local.State != step.StateName ||
                    step.PartCount == 0 && !SameEntrance(local.From, step) && isAttack(step.StateName)) {
                    continue;
                }

                past = i + 1;
                next = j + 1;
                break;
            }
        }

        return past;
    }

    internal static float FacingBeforeExit(float hostScale, bool hostFlips, bool localFlips) =>
        hostFlips == localFlips ? hostScale : -hostScale;

    internal static (CoopSaveUpdate Through, CoopSaveUpdate? Exit) ReplayThrough(
        IReadOnlyList<(ushort Sender, CoopSaveUpdate Step)> pending, HashSet<CoopSaveUpdate>? skipped,
        Predicate<string> activatesHit
    ) {
        var (host, last) = pending[^1];
        var next = last;
        for (var i = pending.Count - 1; i >= 0; i--) {
            var (sender, step) = pending[i];
            if (sender != host || step.PlayerId != last.PlayerId ||
                step.Scene != last.Scene || step.ObjectPath != last.ObjectPath ||
                step.FsmName != last.FsmName || step.Kind != CoopSaveUpdateKind.OwnCreature ||
                step.PartCount != 0 || step.Sequence != 0 || step.Key != 0 || step.Names.Count != 0 ||
                skipped?.Contains(step) == true ||
                step.PartnerKey.Length == 0 || step.PartnerKey == step.StateName ||
                IsStand(step.StateName) || step != last && next.PartnerKey != step.StateName) {
                break;
            }
            if (IsAttackWindUp(step.StateName)) {
                if (step != last && activatesHit(last.StateName)) return (step, next);
                break;
            }
            next = step;
        }
        return (last, null);
    }

    internal static bool IsAttackWindUp(string stateName) {
        for (var i = stateName.IndexOf("antic", StringComparison.OrdinalIgnoreCase); i >= 0;
             i = stateName.IndexOf("antic", i + 5, StringComparison.OrdinalIgnoreCase)) {
            if (i == 0 || !char.IsLetter(stateName[i - 1]) ||
                char.IsLower(stateName[i - 1]) && char.IsUpper(stateName[i])) {
                return true;
            }
        }
        return false;
    }

    // A later position confirms completed travel. Keep its destination and any unfinished move after it.
    internal static HashSet<CoopSaveUpdate> SupersededTravel(
        IEnumerable<(ushort Sender, CoopSaveUpdate Step)> steps, CoopSaveUpdate first,
        float distance, Predicate<string> inMove
    ) {
        var skipped = new HashSet<CoopSaveUpdate>();
        var pending = new List<CoopSaveUpdate>();
        ushort? previousSender = null;
        foreach (var (sender, step) in steps) {
            if (step.Kind != CoopSaveUpdateKind.OwnCreature || step.Scene != first.Scene ||
                step.ObjectPath != first.ObjectPath || step.FsmName != first.FsmName ||
                step.PartCount != 0 || step.Sequence != 0 || step.Key != 0 || step.Names.Count != 0 ||
                step.Values.Count != 10 || step.PartnerKey.Length == 0 || step.PartnerKey == step.StateName) {
                pending.Clear();
                continue;
            }

            if (pending.Count > 0) {
                var previous = pending[^1];
                if (sender != previousSender || step.PlayerId != previous.PlayerId || step.PartnerKey != previous.StateName) {
                    pending.Clear();
                } else {
                    var dx = step.Values[0] - previous.Values[0];
                    var dy = step.Values[1] - previous.Values[1];
                    if (dx * dx + dy * dy >= distance * distance && inMove(step.StateName)) {
                        for (var i = pending.Count - 1; i >= 0 && inMove(pending[i].StateName); i--) {
                            skipped.Add(pending[i]);
                        }
                        pending.Clear();
                    }
                }
            }

            previousSender = sender;
            pending.Add(step);
        }

        return skipped;
    }
}
