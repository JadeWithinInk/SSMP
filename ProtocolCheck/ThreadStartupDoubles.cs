using SSMP.Game.Client.Entity;
using UnityEngine;

internal sealed class PlayerData {
    internal static PlayerData instance { get; } = new();
    internal bool blackThreadWorld { get; set; }
}

internal sealed class BlackThreadState : MonoBehaviour {
    internal readonly HealthManager healthManager = new() { hp = 28, initHp = 28, hasStarted = true };
    internal GameObject gameObject => healthManager.gameObject;
    internal readonly PlayMakerFSM singFsm;
    internal bool hasStarted { get; set; } = true;
    internal bool didStart { get; private set; }
    internal bool isBlackThreadWorld = true;
    internal bool force, Roll, isThreaded, hasChosenAttack;
    internal bool willBeThreaded => false;
    internal bool startAlreadyBlackThreadedOnEnable => false;
    internal bool IsVisiblyThreaded => false;
    internal bool useCustomHPMultiplier;
    internal float customHPMultiplier;
    internal BlackThreadAttack? chosenAttack;
    internal BlackThreadAttack[] attacks => [];
    internal object? becomeThreadedRoutine => null;
    internal object? waitRangeRoutine { get; set; }

    internal BlackThreadState() {
        gameObject.Thread = this;
        singFsm = gameObject.AddMachine("Sing");
        isActiveAndEnabled = false;
    }

    internal void Enable() {
        isActiveAndEnabled = true;
        OwnThreads.OnSwitchedOn(this);
    }

    internal void Start() {
        Enable();
        hasStarted = true;
        didStart = true;
        SetupThreaded(true);
    }

    internal void SetupThreaded(bool first) {
        if (!OwnThreads.SetUp(this, first, NativeSetup)) {
            throw new InvalidOperationException("The test creature was not registered.");
        }
    }

    private static void NativeSetup(BlackThreadState state, bool first) {
        if (!state.isBlackThreadWorld || state.isThreaded) return;
        var creature = state.gameObject;
        var saved = SceneData.instance.PersistentBools.TryGetValue(creature.scene.name, creature.name + "_BlackThread",
            out var value);
        state.isThreaded = state.force || (saved ? value.Value : state.Roll);
        if (state.isThreaded) {
            var multiplier = state.useCustomHPMultiplier ? state.customHPMultiplier : 2f;
            state.healthManager.hp = (int) MathF.Floor(state.healthManager.hp * multiplier);
        }
    }

    internal void StartCoroutine(object routine) => throw new NotSupportedException();
    internal void StopCoroutine(object routine) => throw new NotSupportedException();
    internal object WaitForActive() => throw new NotSupportedException();
    internal void SetBlackThreadAmount(float amount) => throw new NotSupportedException();
    internal void StartAttackTest() => throw new NotSupportedException();
    internal void BecomeThreaded() => throw new NotSupportedException();
    internal void BecomeThreadedNoSing() => throw new NotSupportedException();
    internal void SetAttackQueued(bool queued) => throw new NotSupportedException();
}

namespace SSMP.Game.Client.Save {
    internal partial class CoopSave {
        internal void SendStartup(CoopSave member, GameObject creature, string scene, string place) =>
            SendCreatureEntry(member.Self, creature, scene, place);

        private void TellEntryCreature(ClientPlayerData player, GameObject creature, string scene, string place, bool nativeHealth) {
            if (nativeHealth) return;
            var word = EntryHealthOf(creature.Health!)!;
            word.TargetId = player.Id;
            Send(word);
        }
    }
}

internal sealed class BlackThreadAttack;

internal static class BlackThreadCore {
    internal static bool IsAnyActive => false;
}

namespace GlobalSettings {
    internal static class Effects {
        internal static BlackThreadAttack[] BlackThreadAttacksDefault => [];
    }
}

internal struct PersistentItemData<T> {
    internal string SceneName, ID;
    internal T Value;
    internal bool IsSemiPersistent;
}

internal sealed class SceneData {
    internal static SceneData instance = new();
    internal readonly Bools PersistentBools = new();

    internal sealed class Bools {
        private readonly Dictionary<(string, string), PersistentItemData<bool>> _values = [];
        internal bool TryGetValue(string scene, string id, out PersistentItemData<bool> value) =>
            _values.TryGetValue((scene, id), out value);
        internal void SetValue(PersistentItemData<bool> value) => _values[(value.SceneName, value.ID)] = value;
    }
}
