using System;
using System.Collections.Generic;
using System.Reflection;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopSave {
    private const string VineRoar = "Vine Summon Roar";
    private static bool _markerHooked;
    private static bool _vineHooked;
    private static readonly Type? ChildPool = typeof(Walker).Assembly.GetType("ChildList");
    private static readonly FieldInfo? AvailableVines = ChildPool?.GetField("children", InstanceFlags);
    private static readonly FieldInfo? SpawnedVines = ChildPool?.GetField("spawnedChildren", InstanceFlags);
    private static readonly Dictionary<GameObject, Dictionary<int, GameObject?>> VineChoices = new();

    private void RegisterRoomChoiceHooks() {
        var marker = CreateHook(typeof(GetRandomChildOffScreen).GetMethod("OnEnter", InstanceFlags),
            new Action<Action<GetRandomChildOffScreen>, GetRandomChildOffScreen>(OnMarkerPick));
        _markerHooked = marker != null;
        _ownCreatureHooks.Add(marker);

        _vineHooked = false;
        if (AvailableVines?.FieldType == typeof(List<Transform>) &&
            SpawnedVines?.FieldType == typeof(HashSet<Transform>) &&
            ChildPool?.GetMethod("GetRandomChild", InstanceFlags, null, Type.EmptyTypes, null) is { } pick) {
            var hook = CreateHook(pick, new Func<Func<Component, GameObject?>, Component, GameObject?>(OnVinePick));
            _vineHooked = hook != null;
            _ownCreatureHooks.Add(hook);
        }
    }

    private static GameObject? ChooseOffScreen(GetRandomChildOffScreen action) {
        var folder = action.Target.GetSafe(action);
        var camera = Camera.main;
        if (folder == null || camera == null) {
            return null;
        }

        var padding = action.ViewportPadding.Value;
        var candidates = new List<GameObject>();
        foreach (Transform marker in folder.transform) {
            var point = camera.WorldToViewportPoint(marker.position);
            if (RoomChoice.Outside(point.x, point.y, padding.x, padding.y)) {
                candidates.Add(marker.gameObject);
            }
        }

        // Match the original action's exclusive upper bound, including the single-marker case.
        return candidates.Count == 0 ? null : candidates[UnityEngine.Random.Range(0, candidates.Count - 1)];
    }

    private static bool IsMarkerIndex(Fsm fsm, string state, int index) =>
        fsm.GetState(state)?.Actions is { } actions && index >= 0 && index < actions.Length &&
        actions[index] is GetRandomChildOffScreen;

    private static void OnMarkerPick(Action<GetRandomChildOffScreen> orig, GetRandomChildOffScreen self) {
        if (!TakeChildChoice(self, out var marker)) {
            orig(self);
            return;
        }

        var folder = self.Target.GetSafe(self);
        self.StoreObject.Value = marker != null && folder != null && marker.transform.parent == folder.transform
            ? marker
            : null;
        self.Finish();
    }

    private static bool IsVineSummon(FsmState state) =>
        state.Name == VineRoar && IsVineController(state.Fsm);

    private static bool IsVineController(Fsm fsm) =>
        _vineHooked && fsm is { Name: "Control" } && fsm.GameObject != null &&
        fsm.GameObject.scene.name == "Bay_Island_Basement_boss" && fsm.GameObject.name == "Head";

    private static GameObject? VineFolder(Fsm fsm) {
        if (!IsVineController(fsm)) {
            return null;
        }

        var folder = fsm.Variables.GetFsmGameObject("Vine Sets")?.Value;
        return folder != null && folder.name == "Vine Sets" && folder.scene == fsm.GameObject.scene
            ? folder
            : ScenePath.Find("Boss Scene/Vine Sets", fsm.GameObject.scene.name);
    }

    private static Dictionary<int, GameObject?>? PlanVineChoices(Fsm fsm) {
        var folder = VineFolder(fsm);
        if (folder == null) {
            return null;
        }

        var pool = folder.GetComponent(ChildPool!);
        var available = new List<GameObject>();
        // The first native pick creates the list from the folder's children.
        if (pool != null && AvailableVines!.GetValue(pool) is List<Transform> remaining) {
            foreach (var child in remaining) {
                if (child != null && child.parent == folder.transform) {
                    available.Add(child.gameObject);
                }
            }
        } else {
            foreach (Transform child in folder.transform) {
                available.Add(child.gameObject);
            }
        }

        var picks = RoomChoice.Plan(available, ChildDice);
        RememberVines(folder, picks);
        return picks;
    }

    private static void RememberVines(GameObject folder, Dictionary<int, GameObject?> picks) {
        VineChoices.Remove(folder);
        if (picks.ContainsKey(-1)) {
            VineChoices.Add(folder, new Dictionary<int, GameObject?>(picks));
        }
    }

    private static GameObject? OnVinePick(Func<Component, GameObject?> orig, Component pool) {
        if (VineChoices.Count == 0 || !VineChoices.TryGetValue(pool.gameObject, out var plan) ||
            FsmExecutionStack.ExecutingAction is not { Fsm.Name: "Control" } action ||
            action.Fsm.GameObject != pool.gameObject || action.GetType().Name != "GetRandomFromChildList") {
            return orig(pool);
        }

        var index = 0;
        foreach (var other in action.State.Actions) {
            if (other == action) {
                break;
            }
            if (other.Enabled && other.GetType() == action.GetType()) {
                index++;
            }
        }

        var slot = RoomChoice.VineSlot(action.State.Name, index);
        if (slot == 0) {
            return orig(pool);
        }

        if (!plan.Remove(slot, out var child) || child == null || child.transform.parent != pool.transform ||
            AvailableVines!.GetValue(pool) is not List<Transform> available ||
            SpawnedVines!.GetValue(pool) is not HashSet<Transform> spawned) {
            return null;
        }

        return RoomChoice.Reserve(available, spawned, child.transform) ? child : null;
    }
}
