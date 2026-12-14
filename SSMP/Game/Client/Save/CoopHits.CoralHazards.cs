using System;
using System.Linq;
using System.Runtime.CompilerServices;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using SSMP.Game.Client.Entity;
using UnityEngine;
using Logger = SSMP.Logging.Logger;
using Random = UnityEngine.Random;
using Roll = SSMP.Game.Client.Save.CoralHazards.Roll;

namespace SSMP.Game.Client.Save;

internal partial class CoopHits {
    private sealed class Spear(string path) {
        internal string Path { get; } = path;
        internal float? InitialAngle { get; set; }
    }

    private readonly ConditionalWeakTable<GameObject, Spear> _coralSpears = new();

    private void RegisterCoralHazards() {
        AddILHook(typeof(MegaJellyZap).GetMethod("OnEnable", InstanceFlags),
            il => ShareHazardRolls(il, Roll.ZapX, Roll.ZapY));
        AddILHook(typeof(ActivateObjectRandomDelay).GetMethod("OnEnable", InstanceFlags),
            il => ShareHazardRolls(il, Roll.Delay));
        AddILHook(typeof(RandomRotationRange).GetMethod("RandomRotate", InstanceFlags),
            il => ShareHazardRolls(il, Roll.Rotation, Roll.Rotation));
    }

    // Only replace Range calls, leaving coroutines and nested activations on their own random stream.
    private void ShareHazardRolls(ILContext il, params Roll[] rolls) {
        var sites = il.Body.Instructions.Where(i =>
            i.MatchCall(typeof(Random), nameof(Random.Range)) && i.Operand is MethodReference method &&
            method.ReturnType.MetadataType == MetadataType.Single).ToArray();
        if (sites.Length != rolls.Length) {
            Logger.Warn($"Unexpected roll count in {il.Method.FullName}, keeping the game's random choices.");
            return;
        }

        var cursor = new ILCursor(il);
        for (var i = 0; i < sites.Length; i++) {
            cursor.Goto(sites[i]);
            cursor.Remove();
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.Emit(OpCodes.Ldc_I4, (int) rolls[i]);
            cursor.EmitDelegate<Func<float, float, Component, Roll, float>>(HazardRange);
        }
    }

    private float HazardRange(float min, float max, Component source, Roll roll) {
        if (!_netClient.IsConnected || OwnCreatures.VisitOf is not { } visitOf) {
            return Random.Range(min, max);
        }

        var obj = source.gameObject;
        var scene = obj.scene.name;
        if (roll is Roll.ZapX or Roll.ZapY) {
            if (scene == CoralHazards.Nest && SharedDice.ZapAttack(obj) is { } attack) {
                var path = ScenePath.Get(obj.transform);
                var visit = visitOf(obj);
                if (visit > 0 && CoralHazards.IsZap(path)) {
                    return RollRange(CoralHazards.Seed(path, visit, roll, attack), min, max);
                }
            }

            return Random.Range(min, max);
        }

        if (scene != CoralHazards.Tower) {
            return Random.Range(min, max);
        }

        // The original path includes the wave. A spear can later detach from it and be enabled again.
        if (!_coralSpears.TryGetValue(obj, out var spear)) {
            var path = ScenePath.Get(obj.transform);
            if (!CoralHazards.IsSpear(path)) {
                return Random.Range(min, max);
            }

            spear = new Spear(path);
            _coralSpears.Add(obj, spear);
        }

        var room = visitOf(obj);
        if (room <= 0) {
            return Random.Range(min, max);
        }

        var value = RollRange(CoralHazards.Seed(spear.Path, room, roll), min, max);
        if (source is RandomRotationRange { relativeToStartRotation: true }) {
            var current = obj.transform.localEulerAngles.z;
            return CoralHazards.RotationDelta(spear.InitialAngle ??= current, current, value);
        }

        return value;
    }

    private static float RollRange(int seed, float min, float max) {
        var value = 0f;
        ThrownThings.Rolling(seed, () => value = Random.Range(min, max));
        return value;
    }
}

internal static partial class SharedDice {
    // Read the cluster pick already included in creature snapshots. A late joiner has no local zap history.
    internal static int? ZapAttack(GameObject zap) {
        if (FsmExecutionStack.ExecutingAction is not HutongGames.PlayMaker.Actions.ActivateAllChildren {
            activate: true, State: { Name: "Attack" } state, Fsm: { Name: "Control" } fsm
        } action || action.gameObject?.Value != zap.transform.parent?.gameObject ||
            fsm.FsmComponent is not { } machine || machine == null || machine.gameObject.name != "Zap Core Enemy" ||
            !OwnCreatures.RollsUnderPlace(machine.gameObject) ||
            !NamedRollers.TryGetValue(machine.gameObject, out var named) ||
            Array.Find(state.Actions, a => a is GetRandomChild { Enabled: true }) is not { } pick) {
            return null;
        }

        return named.Times.TryGetValue(Identify(pick, machine), out var count) && count > 0 ? count : null;
    }
}
