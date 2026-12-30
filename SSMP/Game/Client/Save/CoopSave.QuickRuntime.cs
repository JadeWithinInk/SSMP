using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GlobalEnums;
using MonoMod.RuntimeDetour;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SSMP.Util;
using UnityEngine;
using UnityEngine.SceneManagement;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private sealed class QuickMember {
        public int Version { get; set; }
        public int Slot { get; set; }
        public string Player { get; set; } = "";
        public string Scene { get; set; } = "";
        public string? EntryGate { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public bool FacingRight { get; set; }
        public JObject? Transient { get; set; }
        public QuickLayout? Layout { get; set; }
        public string[] SettledGifts { get; set; } = [];
        public CoopSaveMarker? Marker { get; set; }
        public JObject? Game { get; set; }
        internal long Generation;

        internal QuickMember PositionOnly(long generation) => new() {
            Generation = generation, Player = Player, Slot = Slot, Scene = Scene, EntryGate = EntryGate,
            X = X, Y = Y, FacingRight = FacingRight, Layout = Layout
        };
    }

    private sealed record QuickLayout(string Decider, Dictionary<string, List<int>> Rolls,
        Dictionary<string, LayoutDoor> Doors, Dictionary<string, TakenDoor>? Taken);

    private sealed class QuickRestore {
        public QuickMember Member { get; }
        public SaveGameData Data { get; }
        public string? RespawnGate { get; }
        public string LoadScene { get; }
        public bool ReturnsToAnchor { get; }
        public bool Rematch { get; init; }
        public bool Released;
        public bool Committed;

        public QuickRestore(QuickMember member, SaveGameData data, string? respawnGate, string loadScene, bool returnsToAnchor) {
            Member = member;
            Data = data;
            RespawnGate = respawnGate;
            LoadScene = loadScene;
            ReturnsToAnchor = returnsToAnchor;
        }
    }

    private const int BenchRespawnType = 1;
    private QuickMember? _quickReturn;
    private string? _quickReturnBench;
    private bool _quickReturnNoticed;
    private float _quickReturnRetry;
    private string? _quickArrivalScene;
    private float _quickArrivalSeen = -1f;

    private sealed class QuickSceneLoadInfo(global::GameManager manager) : global::GameManager.SceneLoadInfo {
        public bool FadeRequested { get; private set; }

        public override void NotifyFinished() {
            manager.FadeSceneIn();
            FadeRequested = true;
        }
    }

    private string? _quickFightScene;
    private QuickRestore? _quickRuntime;
    private HeroController? _quickInputOwner;
    private string? _quickFrozenScene;
    private static readonly FieldInfo[] QuickPlayerFields = SaveFields(typeof(PlayerData));
    private static readonly FieldInfo[] QuickTransientFields = typeof(PlayerData).GetFields(InstanceFlags)
        .Where(f => f.IsNotSerialized && !f.IsInitOnly && (f.FieldType.IsPrimitive || f.FieldType == typeof(string) ||
            f.Name == "toolAmountsOverride")).ToArray();
    private static readonly FieldInfo[] QuickSceneFields = SaveFields(typeof(SceneData));
    private static readonly Action<global::GameManager>? ResetGameTimer =
        (Action<global::GameManager>?) typeof(global::GameManager).GetMethod("ResetGameTimer", InstanceFlags)
            ?.CreateDelegate(typeof(Action<global::GameManager>));

    private static FieldInfo[] SaveFields(Type type) =>
        type.GetFields(InstanceFlags).Where(f => !f.IsInitOnly && !f.IsNotSerialized && f.DeclaringType == type)
            .ToArray();

    private bool _quickHeld;
    private bool _steelHeld;
    private bool _runtimeHeld;

    private void HoldQuickRuntime() {
        _quickHeld = true;
        UpdateRuntimeHold();
    }

    private void UnholdQuickRuntime() {
        _quickHeld = false;
        UpdateRuntimeHold();
    }

    private void UpdateRuntimeHold() {
        var finishingReleasedLoad = _quickRuntime is { Committed: true, Released: true };
        var hold = _quickHeld || (_steelHeld && !finishingReleasedLoad);
        if (_runtimeHeld == hold) return;
        _runtimeHeld = hold;
        if (!hold) {
            PauseManager.ReleaseQuickTime();
            if (_quickInputOwner != null && !_quickInputOwner.cState.dead && !_quickInputOwner.controlReqlinquished) {
                _quickInputOwner.AcceptInput();
            }
            _quickInputOwner = null;
            return;
        }
        var hero = HeroController.UnsafeInstance;
        if (hero != null && hero.CanInput()) {
            _quickInputOwner = hero;
            hero.IgnoreInputWithoutReset();
        }
        PauseManager.HoldQuickTime();
    }

    private void FreezeQuickMember(string scene) {
        var gm = global::GameManager.UnsafeInstance;
        var hero = HeroController.UnsafeInstance;
        if (gm == null || hero == null || gm.profileID != _sessionSlot || _sessionSlot < 1 ||
            GetCurrentMarker() == null || GetHostSaveWait() != HostSaveWait.None ||
            IsSceneWithoutRoom(scene) || SceneUtil.GetCurrentSceneName() != scene) {
            throw new InvalidOperationException(Lang.Pick("Wait for everyone to enter the same room.", "请等全队进入同一个房间。"));
        }
        if (_quickFightScene == scene || IsInBossFight() || hero.cState.dead || _rescue != null) {
            throw new InvalidOperationException(Lang.Pick("Save outside the boss fight with everyone alive.", "请在 Boss 战外、全员存活时存档。"));
        }
        if (UIManager.instance?.uiState == UIState.PAUSED) PauseManager.ImmediateUnpauseIfPaused();
        if (_held || !hero.CanInspect() || hero.controlReqlinquished || PlayerData.instance.disablePause) {
            throw new InvalidOperationException(Lang.Pick("Get back on the ground and regain control before saving.",
                "请等角色落地并恢复控制后再存档。"));
        }
        if (IsLayoutScene(scene) && !_layouts.ContainsKey(scene)) {
            throw new InvalidOperationException(Lang.Pick("Wait for the maze room to finish loading.", "请等迷宫房间生成完毕。"));
        }
        if (_savingGift || _savedGiftRevision != _giftRevision || CurrencyIsSettling) {
            throw new InvalidOperationException(Lang.Pick("Wait for the rosary transfer to finish.", "请等念珠结算结束。"));
        }

        HoldQuickRuntime();
        _quickFrozenScene = scene;
    }

    private bool CanCommitQuickSave(string scene) =>
        global::GameManager.UnsafeInstance is { } gm && gm.profileID == _sessionSlot && gm.playerData is { health: > 0 } &&
        !gm.IsInSceneTransition && HeroController.UnsafeInstance is { cState.dead: false } && _rescue == null &&
        SceneUtil.GetCurrentSceneName() == scene && _quickFightScene != scene && !IsInBossFight() &&
        GetCurrentMarker() != null && GetHostSaveWait() == HostSaveWait.None &&
        !_waitingMembers.Keys.Any(_checkedMembers.Contains);

    private string CaptureQuickMember(string scene, out QuickMember captured, bool forRematch = false) {
        var gm = global::GameManager.UnsafeInstance;
        var hero = HeroController.UnsafeInstance;
        if (_quickFrozenScene != scene || gm == null || hero == null || GetCurrentMarker() is not { } marker ||
            !CanCommitQuickSave(scene)) {
            throw new InvalidOperationException(Lang.Pick("The room changed while saving. Try again.", "房间状态已变化，请重新快速存档。"));
        }
        try {
            var position = hero.transform.position;
            QuickLayout? layout = null;
            if (_layouts.TryGetValue(scene, out var savedLayout)) {
                _takenDoors.TryGetValue(scene, out var taken);
                layout = new QuickLayout(savedLayout.DeciderKey, savedLayout.Rolls, savedLayout.Doors, taken);
            }
            var transient = new JObject();
            foreach (var field in QuickTransientFields) {
                var value = field.GetValue(gm.playerData);
                transient[field.Name] = value == null ? JValue.CreateNull() : JToken.FromObject(value);
            }
            SlotContinuation.ClearMapState(transient);
            captured = new QuickMember {
                Version = 1, Player = LocalKey, Slot = _sessionSlot, Scene = scene,
                EntryGate = CheckpointGate(scene, gm.GetEntryGateName()),
                X = position.x, Y = position.y, FacingRight = hero.cState.facingRight,
                Transient = transient, Layout = layout, Marker = marker, SettledGifts = _settledTalkGifts.ToArray(),
                Game = CaptureUnifiedGame(gm, _sessionSlot, forRematch)
            };
            return JsonConvert.SerializeObject(captured);
        } catch {
            UnholdQuickRuntime();
            throw;
        }
    }

    private void PrepareQuickRestore(string json, string scene) {
        if (ResetGameTimer == null) {
            throw new NotSupportedException(Lang.Pick(
                "This game version cannot restore the save timer.", "当前游戏版本无法恢复存档时间。"));
        }
        var gm = global::GameManager.UnsafeInstance;
        if (_quickRuntime != null || gm == null || gm.profileID != _sessionSlot || _sessionSlot <= 0 ||
            HeroController.UnsafeInstance == null || GetCurrentMarker() == null || IsSceneWithoutRoom(scene) && scene != ActOpening) {
            throw new InvalidOperationException(Lang.Pick("Load the matching co-op slot first.", "请先进入对应的联机档位。"));
        }
        var (member, data, gate) = ResolveSlotLoad(json, scene);
        if (_steelProtectedSlot > 0 && data.playerData.permadeathMode != gm.playerData.permadeathMode) {
            throw new InvalidOperationException(Lang.Pick("The checkpoint was saved in a different mode.", "这个快速档与当前存档的游戏模式不同。"));
        }
        if (UIManager.instance?.uiState == UIState.PAUSED) PauseManager.ImmediateUnpauseIfPaused();
        var loadScene = member.Scene;
        var returnsToAnchor = false;
        if (gate == null && FindQuickWake(data) is { } wake) {
            loadScene = wake.Scene;
            gate = wake.Gate;
            returnsToAnchor = true;
        }
        ForgetQuickReturn();
        _quickRuntime = new QuickRestore(member, data, gate, loadScene, returnsToAnchor);
        HoldQuickRuntime();
    }

    private static (string Scene, string Gate)? FindQuickWake(SaveGameData data) {
        (string Scene, string Gate) wake;
        try {
            wake = ResolveSlotWake(data);
        } catch (Exception ex) {
            Logger.Warn($"Quick load cannot find the bench of the save, entering the saved room directly: {ex.Message}");
            return null;
        }
        if (string.IsNullOrEmpty(wake.Scene) || string.IsNullOrEmpty(wake.Gate) || wake.Scene == ActOpening ||
            IsSceneWithoutRoom(wake.Scene)) {
            Logger.Warn($"Quick load has no bench to wake at ('{wake.Scene}', '{wake.Gate}'), entering the saved room directly.");
            return null;
        }
        data.playerData.atBench = data.playerData.respawnType == BenchRespawnType;
        return wake;
    }

    private void CommitQuickRestore(Action<bool> done) {
        var restore = _quickRuntime ?? throw new InvalidOperationException("No prepared quick save.");
        if (restore.Committed) return;
        restore.Committed = true;
        _steelHeld = false;
        UnholdQuickRuntime();
        var routine = ReloadQuickScene(restore);
        MonoBehaviourUtil.Instance.StartCoroutine(Run());

        IEnumerator Run() {
            var success = false;
            try {
                while (true) {
                    object? next;
                    try {
                        if (!routine.MoveNext()) {
                            success = true;
                            break;
                        }
                        next = routine.Current;
                    } catch (Exception ex) {
                        Logger.Error($"Could not restore the quick save: {ex}");
                        break;
                    }
                    yield return next;
                }
            } finally {
                (routine as IDisposable)?.Dispose();
                restore.Committed = false;
                if (restore.Released) {
                    if (ReferenceEquals(_quickRuntime, restore)) _quickRuntime = null;
                    UpdateRuntimeHold();
                } else if (success) HoldQuickRuntime();
                done(success);
            }
        }
    }

    private IEnumerator ReloadQuickScene(QuickRestore restore) {
        if (restore.Rematch) yield return null;
        var gm = global::GameManager.instance;
        var member = restore.Member;
        var originalPlayer = gm.playerData;
        bool SameSlot() => gm != null && gm.profileID == member.Slot && _sessionSlot == member.Slot &&
            ReferenceEquals(originalPlayer, gm.playerData);
        bool StillActive() => SameSlot() && !restore.Released &&
            (restore.Rematch ? RematchProtected && !_rematchLeaving : _netClient.IsConnected);
        bool InLoadedRoom() => SameSlot() && gm == global::GameManager.UnsafeInstance &&
            !gm.IsInSceneTransition && SceneUtil.GetCurrentSceneName() == restore.LoadScene;
        if (_rescue is { Outcome: RescueOutcome.Waiting } lying) lying.Outcome = RescueOutcome.Rescued;
        var deadline = Time.realtimeSinceStartup + 45f;
        while (gm.IsInSceneTransition || IsGameSaving() || _rescue != null ||
               HeroController.UnsafeInstance is not { } ready || ready.cState.dead || ready.cState.hazardDeath ||
               ready.cState.hazardRespawning) {
            if (Time.realtimeSinceStartup >= deadline || !StillActive()) {
                throw new InvalidOperationException("The current respawn or scene did not finish.");
            }
            yield return null;
        }

        if (!StillActive()) throw new InvalidOperationException("Quick load cancelled before scene transition.");
        var hero = HeroController.instance;
        var installed = false;
        var positioned = restore.RespawnGate != null;
        Exception? installError = null;
        void Install() {
            gm.NextSceneWillActivate -= Install;
            try {
                if (!StillActive()) throw new InvalidOperationException("The quick-load slot is no longer active.");
                ReleaseStaleHeroLocks(hero);
                ClearQuickWorldState();
                // The outgoing room has saved its objects. Install the checkpoint before the new room reads them.
                // Keep the singletons themselves: the hero and persistent HUD objects still refer to them.
                foreach (var field in QuickPlayerFields) field.SetValue(gm.playerData, field.GetValue(restore.Data.playerData));
                foreach (var field in QuickSceneFields) field.SetValue(gm.sceneData, field.GetValue(restore.Data.sceneData));
                foreach (var field in QuickTransientFields) field.SetValue(gm.playerData, field.GetValue(restore.Data.playerData));
                ResetGameTimer!(gm);
                if (!restore.Rematch && GetMarker(member.Slot) is { } current) {
                    member.Marker!.GiftWalletId = current.GiftWalletId;
                }
                GetMarkers().Slots[GetSlotKey(member.Slot)] = member.Marker!;
                _loadedWithCheckpoint = restore.RespawnGate != null && !restore.ReturnsToAnchor && member.Marker?.BossScene != null;
                if (_loadedWithCheckpoint) _checkpointMoveTime = Time.unscaledTime;
                _settledTalkGifts.UnionWith(member.SettledGifts);
                if (member.Scene == ActOpening) {
                    typeof(global::GameManager).GetMethod("StartAct3", InstanceFlags)!.Invoke(gm, null);
                }
                _roundState = null;
                _agreedStoryValues = null;
                _sentWorldItems = GetWorldItems();
                foreach (var (scene, id) in _sentWorldItems) _knownWorldItems.Add(GetItemKey(scene, id));
                _sentWishEntries = GetWishEntries();
                foreach (var (name, value) in _sentWishEntries) RememberWish(name, value);
                RememberLoadedStory();
                installed = true;
            } catch (Exception ex) {
                installError = ex;
            }
        }
        void Place(bool _) {
            if (restore.RespawnGate != null || !SameSlot() || HeroController.UnsafeInstance != hero || gm.GetEntryGateName() != "dreamGate" ||
                SceneUtil.GetCurrentSceneName() != member.Scene) return;
            ResetHeroAsAtBench(hero);
            PlaceAtAnchor(hero, member);
            positioned = true;
        }

        using var entry = new Hook(
            typeof(global::GameManager).GetMethod("PositionHeroAtSceneEntrance", InstanceFlags)!,
            new Action<Action<global::GameManager>, global::GameManager>((orig, self) => {
                if (restore.RespawnGate == null && self == gm && SameSlot() && SceneUtil.GetCurrentSceneName() == member.Scene &&
                    gm.GetEntryGateName() == "dreamGate") {
                    hero.transform.position = new Vector3(member.X, member.Y, hero.transform.position.z);
                } else {
                    orig(self);
                }
            }));
        gm.NextSceneWillActivate += Install;
        hero.preHeroInPosition += Place;
        try {
            ResetRoomLayouts();
            ForgetLocalLayout();
            RestoreAnchorLayout(member);
            var load = new QuickSceneLoadInfo(gm) {
                SceneName = restore.LoadScene, EntryGateName = restore.RespawnGate ?? "dreamGate", WaitForSceneTransitionCameraFade = true
            };
            gm.RespawningHero = restore.RespawnGate != null && member.Scene != ActOpening;
            if (member.Scene == ActOpening) {
                load.Visualization = (global::GameManager.SceneLoadVisualizations) (-1);
                load.IsFirstLevelForPlayer = true;
                load.AlwaysUnloadUnusedAssets = true;
            }
            if (!BeginMove(hero, load)) {
                gm.RespawningHero = false;
                throw new InvalidOperationException("The game declined the quick-load scene transition.");
            }
            while (gm.IsInSceneTransition || !restore.Released && (!positioned || member.Scene != ActOpening && !gm.HasFinishedEnteringScene)) {
                if (Time.realtimeSinceStartup >= deadline || !SameSlot()) {
                    throw new TimeoutException("The quick-load scene did not become ready.");
                }
                yield return null;
            }

            if (load.FadeRequested && InLoadedRoom()) {
                var fadeDeadline = Time.realtimeSinceStartup + 2f;
                hero.AddInputBlocker(restore);
                try {
                    while (InLoadedRoom() && ScreenFaderUtils.GetColour().a > .001f) {
                        if (Time.realtimeSinceStartup >= fadeDeadline) {
                            ScreenFaderUtils.SetColour(Color.clear);
                            Logger.Warn($"Cleared the quick-load fade that did not finish in '{restore.LoadScene}'.");
                            break;
                        }
                        yield return null;
                    }
                } finally {
                    if (hero != null) hero.RemoveInputBlocker(restore);
                }
            }

            if (installError != null) throw installError;
            if (!installed || !load.FadeRequested || !InLoadedRoom() || !StillActive()) {
                throw new InvalidOperationException("The quick load was cancelled.");
            }
            RestoreHeroGravity(hero);
            ToolItemManager.SendEquippedChangedEvent(true);
            EventRegister.SendEvent(EventRegisterEvents.HealthUpdate);
            EventRegister.SendEvent(EventRegisterEvents.UpdateBlueHealth);
            CurrencyCounter.RefreshStartCount(CurrencyType.Money);
            CurrencyCounter.RefreshStartCount(CurrencyType.Shard);
            if (restore.Rematch) {
                PlaceAtAnchor(hero, member);
                yield break;
            }
            SaveMarkers();
            _savedPosition = member.Generation > 0 ? member.PositionOnly(member.Generation) : null;
            if (restore.RespawnGate == null) _quickSavedScene = member.Scene;
            if (restore.ReturnsToAnchor) {
                _quickReturn = member;
                _quickReturnBench = restore.LoadScene;
                Logger.Info($"Quick load woke at the bench in '{restore.LoadScene}', returning to '{member.Scene}' after getting up.");
            } else {
                Logger.Info($"Quick load entered '{member.Scene}' and restored the screen.");
            }
        } finally {
            gm.NextSceneWillActivate -= Install;
            hero.preHeroInPosition -= Place;
        }
    }

    private void ForgetQuickReturn() {
        _deathReturn = null;
        _quickReturn = null;
        _quickReturnBench = null;
        _quickReturnNoticed = false;
        _quickReturnRetry = 0f;
        _quickArrivalScene = null;
        _quickArrivalSeen = -1f;
    }

    private void UpdateQuickReturn(HeroController hero) {
        var gm = global::GameManager.instance;
        if (_quickReturn == null && _quickArrivalScene == null && _deathReturn == null) return;
        if (_quickRuntime != null || gm.GameState != GameState.PLAYING || gm.IsInSceneTransition) return;
        var scene = SceneUtil.GetCurrentSceneName();
        if (_quickArrivalScene != null) {
            FinishQuickArrival(hero, scene);
            return;
        }
        if (_quick != null || hero.cState.dead || hero.cState.transitioning || hero.cState.hazardRespawning ||
            PlayerTargetRegistry.IsPlayerDown(hero.gameObject)) return;
        if (_deathReturn != null) {
            var ready = gm.HasFinishedEnteringScene && !PlayerData.instance.atBench && !hero.controlReqlinquished && !_held;
            if (TakeDeathReturn(SceneManager.GetActiveScene().handle, scene, ready) is not { } position) return;
            _quickReturn = position;
            _quickReturnBench = scene;
            Logger.Info($"Returning from a normal death in '{scene}' to the saved position in '{position.Scene}'.");
        }

        var member = _quickReturn!;
        if (member.Slot != gm.profileID || member.Slot != _sessionSlot || scene != _quickReturnBench) {
            Logger.Info($"Quick load no longer returns to '{member.Scene}': the hero is in '{scene}' of slot {gm.profileID}.");
            ForgetQuickReturn();
            return;
        }
        if (PlayerData.instance.atBench || hero.controlReqlinquished) {
            if (PlayerData.instance.atBench && !_quickReturnNoticed) {
                _quickReturnNoticed = true;
                Notify(Lang.Pick("Get up to go back to where the save was made.", "站起来就会回到快速存档的位置。"));
            }
            return;
        }
        if (Time.unscaledTime < _quickReturnRetry) return;

        if (_startingHero != null) _startingHero.preHeroInPosition -= PlaceStartingHero;
        _startingHero = hero;
        _startingAnchor = member;
        hero.preHeroInPosition += PlaceStartingHero;
        if (!_layouts.ContainsKey(member.Scene)) RestoreAnchorLayout(member);
        var back = new QuickSceneLoadInfo(gm) {
            SceneName = member.Scene, EntryGateName = "dreamGate", WaitForSceneTransitionCameraFade = true
        };
        if (!BeginMove(hero, back)) {
            hero.preHeroInPosition -= PlaceStartingHero;
            _startingHero = null;
            _startingAnchor = null;
            _quickReturnRetry = Time.unscaledTime + MoveRetryInterval;
            Logger.Warn($"The game did not start the quick-load return to '{member.Scene}', trying again.");
            return;
        }
        _quickReturn = null;
        _quickReturnBench = null;
        _quickArrivalScene = member.Scene;
        _quickArrivalSeen = -1f;
        Logger.Info($"Quick load returns the hero from the bench to the save position in '{member.Scene}'.");
    }

    private void FinishQuickArrival(HeroController hero, string scene) {
        if (scene != _quickArrivalScene) {
            ForgetQuickReturn();
            return;
        }
        _quickSavedScene = scene;
        if (_quickArrivalSeen < 0f) _quickArrivalSeen = Time.unscaledTime;
        if (ScreenFaderUtils.GetColour().a > .001f) {
            if (Time.unscaledTime - _quickArrivalSeen < 2f) return;
            ScreenFaderUtils.SetColour(Color.clear);
            Logger.Warn($"Cleared the quick-load return fade that did not finish in '{scene}'.");
        }
        RestoreHeroGravity(hero);
        ForgetQuickReturn();
    }

    private static void ReleaseStaleHeroLocks(HeroController hero) {
        var stale = hero.HeroLockState;
        if (stale != HeroLockStates.None) {
            Logger.Info($"Quick load released hero locks '{stale}' left by the previous room.");
            hero.SetLockStates(HeroLockStates.None);
        }
        hero.RemoveUnlockRequest(HeroLockStates.All);
    }

    private static void ResetHeroAsAtBench(HeroController hero) {
        var body = hero.rb2d;
        if (body.bodyType != RigidbodyType2D.Dynamic || HeroBox.Inactive || hero.cState.dead) {
            Logger.Info($"Quick load resets the hero as a bench does: body {body.bodyType}, hit box " +
                $"{(HeroBox.Inactive ? "off" : "on")}, dead {hero.cState.dead}, layer {hero.gameObject.layer}");
        }
        hero.gameObject.layer = PlayerLayer;
        hero.renderer.enabled = true;
        HeroBox.Inactive = false;
        hero.heroBox.HeroBoxNormal();
        body.bodyType = RigidbodyType2D.Dynamic;
        body.linearVelocity = Vector2.zero;
        hero.RemoveInvulnerabilitySource(RescueInvulnerability);
        hero.ResetLook();
        var state = hero.cState;
        state.dead = false;
        state.isFrostDeath = false;
        state.hazardDeath = false;
        state.recoiling = false;
        state.falling = false;
        hero.airDashed = false;
        hero.doubleJumped = false;
        hero.ResetHardLandingTimer();
        hero.ResetAttacks(true);
        hero.ResetInput();
        hero.ResetLavaBell();
        ResetDamageBuildup(hero);
        if (PlayerData.instance is { } data) data.isInvincible = false;
    }

    private static void RestoreHeroGravity(HeroController hero) {
        if (hero.rb2d.bodyType != RigidbodyType2D.Dynamic && !hero.cState.dead) {
            Logger.Warn("Quick load found the hero body kinematic after entering, making it dynamic.");
            hero.rb2d.bodyType = RigidbodyType2D.Dynamic;
        }
        if (hero.controlReqlinquished || hero.cState.dead || hero.IsGravityApplied && hero.rb2d.gravityScale > Mathf.Epsilon) {
            return;
        }
        Logger.Warn($"Quick load found the hero without gravity (locks '{hero.HeroLockState}'), restoring it.");
        hero.RemoveLockStates(HeroLockStates.GravityLocked);
        hero.RemoveUnlockRequest(HeroLockStates.GravityLocked);
        hero.AffectedByGravity(true);
        if (hero.rb2d.gravityScale <= Mathf.Epsilon) hero.ResetGravity();
    }

    private void ClearQuickWorldState() {
        _bossWishDrops = null;
        ResetBoardAvailability();
        _worldStateSends.Clear();
        _mergedWishKeys.Clear();
        _giftedWishKeys.Clear();
        _flagSequences.Clear();
        _wishSequences.Clear();
        _heldBeastLocation = null;
        ResetWishProgress();
        ResetTrapdoors();
        ResetTollBenches();
        _updatesOutOfRoom.Clear();
        _questShopChanges.Clear();
        EndHeldStep(null, false);
        ResetWishConfirm();
        ResetCheckpointSession();
        ResetWorldChanges();
        ResetInteractionSession();
        ResetWishes();
        ResetStoryFlags();
        ResetWishTalk();
        ResetLifts();
        ResetDeliveries();
        ResetStoryItems();
        ResetRescue();
        ResetRaces();
        ResetPrisonCapture();
        ResetClothesGrab();
        ResetGiftWallet();
    }

    private void ReleaseQuickRuntime() {
        _netClient.UpdateManager.RestoringQuickWorld = false;
        _quickFrozenScene = null;
        if (_quickRuntime is { Committed: true } restore) restore.Released = true;
        else _quickRuntime = null;
        UnholdQuickRuntime();
    }
}
