using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx;
using HutongGames.PlayMaker;
using SSMP.Game;
using SSMP.Game.Client.Entity;
using SSMP.Util;

namespace SSMP.Logging;

using Fsm = HutongGames.PlayMaker.Fsm;

internal static class CombatSurvey {
    private static readonly char[] QuoteCharacters = [',', '"', '\r', '\n'];
    private static readonly string[] Identity = ["game_version", "mod_version", "scene", "instance", "object_path", "fsm"];
    private static readonly string[] TemplateHeader = [
        .. Identity, "state", "status", "machine_enabled", "serialized_actions", "enabled_actions", "disabled_actions",
        "keeps_after_a_player", "looks_at_players", "looks_at_players_at_times", "places_by_player", "checks_repeat",
        "looked_up_by", "lookup_sources"
    ];
    private static readonly string[] TransitionHeader = [
        .. Identity, "from_state", "event", "to_state", "role", "is_waited_for", "ends_run", "goes_on_by_itself",
        "by_beat", "by_wave", "by_hit", "outcome", "count"
    ];
    private static readonly ConditionalWeakTable<PlayMakerFSM, Machine> Machines = new();
    private static readonly ConditionalWeakTable<FsmState, Template> States = new();
    private static readonly ConditionalWeakTable<FsmStateAction, ActionObservation> Actions = new();
    private static readonly HashSet<Template> Changed = [];
    private static readonly Dictionary<string, int> Counts = [];
    private static string _directory = "";
    private static int _instance;
    private static volatile bool _enabled;
    internal static bool Enabled => _enabled;

    private sealed class Machine(CombatMetrics.Location location, string path) {
        internal readonly CombatMetrics.Location Location = location;
        internal readonly string[] Identity = [
            GameVersion.Running ?? "unknown", SteamManager.LocalModVersion,
            location.Scene, location.Instance, path, location.Fsm
        ];
        internal readonly Dictionary<string, Template> Templates = [];
        internal bool SawInitializedFsm;
    }

    private sealed class Template(Machine owner, string state) {
        internal int EnabledCount, LooksFalseCount, AtTimesFalseCount;
        internal readonly HashSet<string> Sources = [];
        internal string Status = "", MachineEnabled = "", Serialized = "", Enabled = "", Disabled = "";
        internal string Follow = "", Looks = "", AtTimes = "", Place = "", Repeat = "", LookedUp = "", LookupSources = "";

        internal string[] Fields() => [
            .. owner.Identity, state, Status, MachineEnabled, Serialized, Enabled, Disabled, Follow, Looks, AtTimes,
            Place, Repeat, LookedUp, LookupSources
        ];

        internal void Set(ref string field, string value) {
            if (field != value) {
                field = value;
                Changed.Add(this);
            }
        }
    }

    private sealed class ActionObservation(Template template) {
        internal readonly Template Template = template;
        internal bool SawLooksFalse, SawAtTimesFalse;
    }

    private static Machine? Registered(Fsm? fsm) =>
        fsm?.FsmComponent is { } machine && Machines.TryGetValue(machine, out var owner) &&
        machine != null && ReferenceEquals(machine.Fsm, fsm) ? owner : null;

    internal static CombatMetrics.Location? LocationOf(Fsm? fsm, string state) =>
        Registered(fsm) is { } owner ? owner.Location with { State = state } : null;

    internal static void Start(bool enabled) {
        if (!enabled) return;
        try {
            _directory = Path.Combine(Paths.BepInExRootPath, "SSMPCombatSurvey",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            Write("templates.csv", TemplateHeader, []);
            Write("transitions.csv", TransitionHeader, []);
            CombatMetrics.Start();
            _enabled = true;
            Logger.Info($"[Combat survey] Recording in {_directory}");
        } catch (Exception e) {
            Stop(e);
        }
    }

    internal static void Register(PlayMakerFSM machine, string path) {
        try {
            if (Machines.TryGetValue(machine, out _)) return;
            var owner = new Machine(new CombatMetrics.Location(machine.gameObject.scene.name,
                (++_instance).ToString(CultureInfo.InvariantCulture), machine.FsmName, ""), path);
            Machines.Add(machine, owner);
            var states = machine.FsmStates;
            var template = machine.FsmTemplate != null && !states.Any(state => state.IsInitialized)
                ? machine.FsmTemplate
                : null;
            owner.SawInitializedFsm = template == null && states.All(state => state.IsInitialized && state.ActionsLoaded);
            foreach (var state in template != null ? template.fsm.States : states) {
                ReadState(owner, machine, state, template != null);
            }
        } catch (Exception e) {
            Stop(e);
        }
    }

    private static void ReadState(Machine owner, PlayMakerFSM machine, FsmState state, bool template) {
        if (!owner.Templates.TryGetValue(state.Name, out var row)) {
            owner.Templates.Add(state.Name, row = new Template(owner, state.Name));
        }
        row.Set(ref row.MachineEnabled, Flag(machine.enabled));
        if (template || !state.IsInitialized || !state.ActionsLoaded) {
            row.Set(ref row.Status, state.ActionData?.ActionNames == null ? "unreadable" : "uninitialized");
            row.Set(ref row.Serialized, string.Join("|", state.ActionData?.ActionNames ?? Enumerable.Empty<string>()));
            return;
        }

        if (States.TryGetValue(state, out _)) return;
        States.Add(state, row);
        var actions = state.Actions;
        var hasMissing = actions.Any(action => action == null);
        row.Set(ref row.Status, hasMissing ? "partial" : "initialized");
        var enabled = actions.Where(a => a != null && a.Enabled).ToArray();
        row.Set(ref row.Enabled, string.Join("|", enabled.Select(a => a.GetType().Name)));
        row.Set(ref row.Disabled, string.Join("|", actions.Where(a => a != null && !a.Enabled).Select(a => a.GetType().Name)));
        foreach (var action in enabled) {
            if (!Actions.TryGetValue(action, out _)) {
                Actions.Add(action, new ActionObservation(row));
                row.EnabledCount++;
            }
        }
    }

    internal static void Enter(FsmState state) {
        try {
            if (!state.IsInitialized || state.Fsm is not { } fsm || Registered(fsm) is not { } owner) return;
            var machine = fsm.FsmComponent!;
            if (!owner.SawInitializedFsm && fsm.Initialized) {
                foreach (var other in fsm.States) ReadState(owner, machine, other, false);
                owner.SawInitializedFsm = true;
            }
            if (!States.TryGetValue(state, out _)) ReadState(owner, machine, state, false);
            Count(owner, fsm.PreviousActiveState?.Name, "", state.Name, "entered", "", "", "", "", "", "");
        } catch (Exception e) {
            Stop(e);
        }
    }

    internal static void Decision(Fsm fsm, FsmState to, string outcome, bool? waitedFor,
        bool? endsRun, bool? byItself, bool byBeat, bool byWave, bool? byHit) {
        try {
            if (Registered(fsm) is { } owner) {
                var current = fsm.ActiveState;
                var way = fsm.LastTransition is { } last && last.ToState == to.Name &&
                          (current != null && Array.IndexOf(current.Transitions, last) >= 0 ||
                           Array.IndexOf(fsm.GlobalTransitions, last) >= 0) ? last.EventName : "";
                Count(owner, current?.Name, way, to.Name, outcome, Flag(waitedFor), Flag(endsRun),
                    Flag(byItself), Flag(byBeat), Flag(byWave), Flag(byHit));
            }
        } catch (Exception e) {
            Stop(e);
        }
    }

    private static void Count(Machine owner, string? from, string? way, string to, string outcome,
        string waitedFor, string endsRun, string byItself, string byBeat, string byWave, string byHit) {
        var role = OwnCreatures.SceneRole?.Invoke() switch { true => "host", false => "follower", _ => "unknown" };
        string[] fields = [.. owner.Identity, from ?? "", way ?? "", to, role, waitedFor, endsRun, byItself,
            byBeat, byWave, byHit, outcome];
        var key = Line(fields);
        Counts.TryGetValue(key, out var n);
        Counts[key] = n + 1;
    }

    internal static void SawFollow(FsmState state, bool value) {
        if (States.TryGetValue(state, out var row)) row.Set(ref row.Follow, Flag(value));
    }

    internal static void SawPlace(FsmState state, bool value) {
        if (States.TryGetValue(state, out var row)) row.Set(ref row.Place, Flag(value));
    }

    internal static void SawRepeat(FsmState state, bool value) {
        if (States.TryGetValue(state, out var row)) row.Set(ref row.Repeat, Flag(value));
    }

    internal static void SawLook(FsmStateAction action, bool value, bool atTimes) {
        if (!Actions.TryGetValue(action, out var observation)) return;
        var row = observation.Template;
        ref var field = ref (atTimes ? ref row.AtTimes : ref row.Looks);
        if (value) {
            row.Set(ref field, "true");
        } else if (field != "true") {
            ref var seen = ref (atTimes ? ref observation.SawAtTimesFalse : ref observation.SawLooksFalse);
            if (seen) return;
            seen = true;
            ref var count = ref (atTimes ? ref row.AtTimesFalseCount : ref row.LooksFalseCount);
            if (++count == row.EnabledCount && row.Status == "initialized") row.Set(ref field, "false");
        }
    }

    internal static void LookupSource(FsmState state, string source, IEnumerable<string> variables) {
        if (!States.TryGetValue(state, out var row)) return;
        foreach (var name in variables) {
            if (row.Sources.Add(name + "=" + source)) row.Set(ref row.LookupSources, Join(row.Sources));
        }
    }

    internal static void SawLookup(FsmState state, IEnumerable<string> variables) {
        if (States.TryGetValue(state, out var row)) row.Set(ref row.LookedUp, variables.Any() ? Join(variables) : "[]");
    }

    private static string Join(IEnumerable<string> values) => string.Join("|", values.OrderBy(s => s, StringComparer.Ordinal));
    private static string Flag(bool? value) => value switch { true => "true", false => "false", null => "" };

    internal static void ClearScene() {
        Machines.Clear();
        States.Clear();
        Actions.Clear();
    }

    internal static void Flush() {
        if (!Enabled) return;
        try {
            if (Changed.Count > 0) Write("templates.csv", TemplateHeader, Changed.Select(row => Line(row.Fields())));
            Changed.Clear();
            if (Counts.Count > 0) Write("transitions.csv", TransitionHeader,
                Counts.Select(pair => pair.Key + "," + pair.Value.ToString(CultureInfo.InvariantCulture)));
            Counts.Clear();
            CombatMetrics.Flush();
        } catch (Exception e) {
            Stop(e);
        }
    }

    internal static void AppendMetrics(string[] columns, IEnumerable<string[]> rows) {
        if (Enabled) Write("metrics.csv", columns, rows.Select(Line));
    }

    private static void Write(string file, string[] columns, IEnumerable<string> rows) {
        var path = Path.Combine(_directory, file);
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        if (stream.Length == 0) writer.WriteLine(Line(columns));
        foreach (var row in rows) writer.WriteLine(row);
    }

    private static string Line(IEnumerable<string> fields) => string.Join(",", fields.Select(
        s => s.IndexOfAny(QuoteCharacters) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\""
    ));

    internal static void Stop() {
        _enabled = false;
        _directory = "";
        ClearScene();
        Changed.Clear();
        Counts.Clear();
    }

    private static void Stop(Exception e) {
        Stop();
        Logger.Warn($"[Combat survey] Stopped recording: {e.GetType().Name}: {e.Message}");
    }
}
