using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using MonoMod.RuntimeDetour;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;
using UnityEngine.Events;
using Logger = SSMP.Logging.Logger;
using Object = UnityEngine.Object;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private sealed class LocalFish(Component body, PlayMakerFSM control, CollectableItemPickup pickup,
        tk2dSprite sprite, tk2dSpriteAnimator animator, SavedItem item) {
        internal readonly Guid Id = Guid.NewGuid();
        internal readonly Component Body = body;
        internal readonly PlayMakerFSM Control = control;
        internal readonly CollectableItemPickup Pickup = pickup;
        internal readonly tk2dSprite Sprite = sprite;
        internal readonly tk2dSpriteAnimator Animator = animator;
        internal readonly SavedItem Item = item;
        internal readonly FishingCatch Catch = new();
        internal FishingFrame Last;
        internal float Next;
        internal float Refresh;
        internal float ClaimedAt;

        internal bool Ready => Pickup != null && Pickup.isActiveAndEnabled && Pickup.Item == Item;
    }

    private sealed class RemoteFish(ushort owner, Guid id, GameObject root, CollectableItemPickup pickup) {
        internal readonly ushort Owner = owner;
        internal readonly Guid Id = id;
        internal readonly GameObject Root = root;
        internal readonly CollectableItemPickup Pickup = pickup;
        internal tk2dSprite? Sprite;
        internal ulong Sequence;
        internal float Seen;
        internal ulong Attempt;
        internal bool Granted;
        internal bool Denied;
        internal bool Collected;
    }

    private readonly Dictionary<Guid, LocalFish> _fishing = [];
    private readonly Dictionary<(ushort, Guid), RemoteFish> _remoteFish = [];
    private readonly HashSet<(ushort, Guid)> _goneFish = [];
    private readonly List<Guid> _removeFish = [];
    private readonly List<(ushort, Guid)> _removeViews = [];
    private Type? _fishType;
    private IList? _activeFish;
    private FieldInfo? _pickupRoutine;
    private FieldInfo? _pickupStart;
    private MethodInfo? _endInteraction;
    private CollectableItemPickup? _fishPrefab;
    private tk2dSpriteAnimator? _fishClips;
    private Hook? _fishBeginHook;
    private Hook? _fishRoutineHook;
    private Hook? _fishAwardHook;
    private ulong _fishCheck;
    private ulong _fishAttempt;
    private bool _fishError;

    private void RegisterFishing() {
        var game = typeof(CollectableItemPickup).Assembly;
        var enemy = game.GetType("ReelbugEnemy");
        _fishType = game.GetType("CollectableItemReelbug");
        var pickup = typeof(CollectableItemPickup);
        _pickupRoutine = pickup.GetField("pickupRoutine", InstanceFlags);
        _pickupStart = pickup.GetField("OnPickupStart", InstanceFlags);
        _endInteraction = pickup.GetMethod("EndInteraction", InstanceFlags, null, [typeof(bool)], null);
        if (_fishType == null || _pickupRoutine == null || _pickupStart?.FieldType != typeof(UnityEvent) ||
            _endInteraction == null || enemy?.GetField("reelbugs", StaticFlags)?.GetValue(null) is not IList fish)
            return;
        _activeFish = fish;
        _fishAwardHook = CreateHook(pickup.GetMethod("DoPickupAction", InstanceFlags, null, [typeof(bool)], null),
            new Func<Func<CollectableItemPickup, bool, bool>, CollectableItemPickup, bool, bool>(AwardFish));
        if (_fishAwardHook == null) return;
        _fishRoutineHook = CreateHook(pickup.GetMethod("Pickup", InstanceFlags, null, Type.EmptyTypes, null),
            new Func<Func<CollectableItemPickup, IEnumerator>, CollectableItemPickup, IEnumerator>(FishingRoutine));
        if (_fishRoutineHook == null) return;
        _fishBeginHook = CreateHook(pickup.GetMethod("DoPickup", InstanceFlags, null, Type.EmptyTypes, null),
            new Action<Action<CollectableItemPickup>, CollectableItemPickup>(BeginFishingPickup));
        if (_fishBeginHook != null) MonoBehaviourUtil.Instance.OnLateUpdateEvent += TickFishing;
    }

    private bool CanTrackFish => InActionSession && _visit > 0 && _visitRoom == SceneUtil.GetCurrentSceneName();
    private bool FishingSession => _fishCheck != 0 && _fishCheck == _checkKey && CanTrackFish;

    private void ResetFishing() {
        foreach (var fish in _fishing.Values) {
            if (fish.Catch.Close() && fish.Control != null && fish.Control.isActiveAndEnabled)
                fish.Control.SendEvent("PICKUP");
        }
        foreach (var view in _remoteFish.Values) RemoveFishView(view);
        _remoteFish.Clear();
        _goneFish.Clear();
        _fishing.Clear();
        _fishCheck = 0;
    }

    private void TickFishing() {
        try {
            var active = CanTrackFish;
            if (_fishCheck != 0 && (_fishCheck != _checkKey || !active)) ResetFishing();
            if (!active) return;
            _fishCheck = _checkKey;
            if (_activeFish!.Count == 0 && _fishing.Count == 0 && _remoteFish.Count == 0) return;
            var now = Time.unscaledTime;
            _removeFish.Clear();
            foreach (var fish in _fishing.Values) {
                if (fish.Body == null || !fish.Body.gameObject.activeInHierarchy || !_activeFish!.Contains(fish.Body)) {
                    if (!fish.Catch.Taken) ForgetFish(fish);
                    _removeFish.Add(fish.Id);
                } else if (!fish.Catch.Taken) {
                    if (fish.Catch.Holder is { } holder && (now - fish.ClaimedAt > 10 || !FishingPeer(holder)) &&
                        fish.Catch.Close()) {
                        CollectForPartner(fish);
                    } else if (now >= fish.Next) {
                        ShowFish(fish, now);
                    }
                }
            }
            foreach (var id in _removeFish) _fishing.Remove(id);
            for (var i = 0; i < _activeFish!.Count; ++i) {
                if (_activeFish[i] is Component body && body != null) TrackFish(body, now);
            }

            _removeViews.Clear();
            foreach (var pair in _remoteFish) {
                var view = pair.Value;
                var busy = view.Pickup != null && PickingUp(view.Pickup);
                if (view.Attempt != 0 && !busy) FinishFishingPickup(view, false);
                if (view.Root == null || view.Pickup == null || !FishingPeer(view.Owner) ||
                    (view.Collected || now - view.Seen > 4) && !busy) {
                    RemoveFishView(view);
                    _removeViews.Add(pair.Key);
                }
            }
            foreach (var key in _removeViews) _remoteFish.Remove(key);
        } catch (Exception error) {
            FishingError(error);
        }
    }

    private bool FishingPeer(ushort peer) => SharesVitals(peer) && _playerData[peer].IsInLocalScene;

    private void FishingError(Exception error) {
        if (_fishError) return;
        _fishError = true;
        Logger.Warn($"Could not synchronize a fishing catch: {error}");
    }

    private void TrackFish(Component body, float now) {
        foreach (var current in _fishing.Values) {
            if (current.Body == body) return;
        }
        var control = MachineKeys.Find(body.gameObject, "Control");
        if (control == null || control.FsmVariables.FindFsmObject("Collectible Item")?.Value is not SavedItem item ||
            item == null || item.GetType() != _fishType ||
            body.transform.Find("Reelbug Pickup")?.GetComponent<CollectableItemPickup>() is not { } pickup ||
            body.transform.Find("Sprite")?.GetComponent<tk2dSprite>() is not { } sprite ||
            !sprite.TryGetComponent<tk2dSpriteAnimator>(out var animator)) return;
        var fish = new LocalFish(body, control, pickup, sprite, animator, item);
        _fishing.Add(fish.Id, fish);
        ShowFish(fish, now);
    }

    private void ShowFish(LocalFish fish, float now) {
        fish.Next = now + .075f;
        var sprite = fish.Sprite;
        if (sprite == null || fish.Pickup == null || !sprite.gameObject.activeInHierarchy ||
            sprite.Collection == null || (uint) sprite.spriteId >= sprite.Collection.spriteDefinitions.Length ||
            fish.Animator.CurrentClip?.name is not { Length: > 0 } clip) return;
        var point = sprite.transform.position;
        var pickup = fish.Pickup.transform.position;
        var scale = Vector3.Scale(sprite.transform.lossyScale, sprite.scale);
        var frame = new FishingFrame(fish.Id, fish.Last.Sequence, fish.Item.name, point.x, point.y,
            fish.Ready, scale.x, scale.y, sprite.transform.eulerAngles.z, clip,
            sprite.Collection.spriteDefinitions[sprite.spriteId].name, pickup.x, pickup.y);
        if (frame == fish.Last && now < fish.Refresh) return;
        fish.Last = frame with { Sequence = frame.Sequence + 1 };
        fish.Refresh = now + 1f;
        SendToRoomMembers(fish.Last.Packet(_checkKey, _visitRoom, _visit));
    }

    private CoopSaveUpdate FishMessage(FishingMessage kind, Guid id, ulong sequence, ushort target) => new() {
        Kind = CoopSaveUpdateKind.Fishing, Key = _checkKey, Scene = _visitRoom, Amounts = [_visit],
        ObjectPath = id.ToString("N"), Sequence = sequence, Part = (ushort) kind, TargetId = target
    };

    private void ForgetFish(LocalFish fish) => SendToRoomMembers(
        FishMessage(FishingMessage.Gone, fish.Id, fish.Last.Sequence + 1, CoopTargets.Everyone));

    private bool PickingUp(CollectableItemPickup pickup) => _pickupRoutine!.GetValue(pickup) != null;

    private void BeginFishingPickup(Action<CollectableItemPickup> orig, CollectableItemPickup pickup) {
        foreach (var fish in _fishing.Values) {
            if (fish.Pickup == pickup && pickup.Item == fish.Item && (fish.Catch.Taken || fish.Catch.Holder != null)) {
                _endInteraction!.Invoke(pickup, [false]);
                return;
            }
        }
        orig(pickup);
    }

    private void RequestFish(RemoteFish view) {
        if (view.Attempt != 0 || view.Collected || !FishingSession || !FishingPeer(view.Owner) ||
            !view.Pickup.Item.CanGetMore()) return;
        view.Attempt = ++_fishAttempt;
        view.Denied = false;
        Send(FishMessage(FishingMessage.Claim, view.Id, view.Attempt, view.Owner));
    }

    private IEnumerator FishingRoutine(Func<CollectableItemPickup, IEnumerator> orig, CollectableItemPickup pickup) {
        var routine = orig(pickup);
        foreach (var view in _remoteFish.Values) {
            if (view.Pickup == pickup) return WaitForFishingGrant(view, routine);
        }
        return routine;
    }

    private IEnumerator WaitForFishingGrant(RemoteFish view, IEnumerator routine) {
        var requested = false;
        while (routine.MoveNext()) {
            yield return routine.Current;
            if (requested || view.Attempt == 0 || routine.Current is not WaitForSeconds ||
                !FishingSession || !FishingPeer(view.Owner) || !view.Pickup.Item.CanGetMore()) continue;
            requested = true;
            Send(FishMessage(FishingMessage.Confirm, view.Id, view.Attempt, view.Owner));
            var until = Time.unscaledTime + 3f;
            while (!view.Granted && !view.Denied && Time.unscaledTime < until) yield return null;
        }
    }

    private void FinishFishingPickup(RemoteFish view, bool success) {
        var attempt = view.Attempt;
        view.Attempt = 0;
        view.Granted = false;
        if (success) {
            view.Collected = true;
            _goneFish.Add((view.Owner, view.Id));
            if (view.Sprite != null) view.Sprite.gameObject.SetActive(false);
        }
        Send(FishMessage(success ? FishingMessage.Taken : FishingMessage.Release, view.Id, attempt, view.Owner));
    }

    private bool AwardFish(Func<CollectableItemPickup, bool, bool> orig, CollectableItemPickup pickup, bool instant) {
        foreach (var view in _remoteFish.Values) {
            if (view.Pickup != pickup) continue;
            if (!view.Granted || view.Attempt == 0 || view.Collected || !FishingSession ||
                !FishingPeer(view.Owner) || !pickup.Item.CanGetMore()) return false;
            view.Granted = false;
            try {
                return orig(pickup, instant);
            } finally {
                FinishFishingPickup(view, view.Collected);
            }
        }
        foreach (var fish in _fishing.Values) {
            if (fish.Pickup != pickup || pickup.Item != fish.Item) continue;
            var attempt = ++_fishAttempt;
            if (!fish.Catch.TakeLocally(attempt)) return false;
            var count = fish.Item.GetSavedAmount();
            try {
                return orig(pickup, instant);
            } finally {
                var taken = fish.Item.GetSavedAmount() > count;
                fish.Catch.Finish(CoopTargets.Everyone, attempt, taken);
                if (taken) ForgetFish(fish);
            }
        }
        return orig(pickup, instant);
    }

    private void ReceiveFishing(CoopSaveUpdate update) {
        try {
            var peer = update.PlayerId;
            if (!FishingSession || !FishingPeer(peer) ||
                !FishingFrame.InRoom(update, _checkKey, _visitRoom, _visit, out var id)) return;
            var kind = (FishingMessage) update.Part;
            var attempt = update.Sequence;
            var key = (peer, id);
            switch (kind) {
                case FishingMessage.Show:
                    if (!_goneFish.Contains(key) && FishingFrame.Read(update, _checkKey, _visitRoom, _visit, out var frame))
                        RenderFish(peer, frame);
                    return;
                case FishingMessage.Gone:
                    _goneFish.Add(key);
                    if (_remoteFish.TryGetValue(key, out var old) && !old.Collected) {
                        _remoteFish.Remove(key);
                        RemoveFishView(old);
                    }
                    return;
                case FishingMessage.Grant or FishingMessage.Denied:
                    if (_remoteFish.TryGetValue(key, out var view) && view.Attempt == attempt && !view.Collected) {
                        view.Granted = kind == FishingMessage.Grant;
                        view.Denied = !view.Granted;
                    }
                    return;
            }
            if (!_fishing.TryGetValue(id, out var fish) || fish.Catch.Taken) return;
            if (kind is FishingMessage.Claim or FishingMessage.Confirm) {
                var player = _playerData[peer].PlayerObject;
                var near = fish.Ready && !PickingUp(fish.Pickup) && player != null &&
                    ((Vector2) (player.transform.position - fish.Pickup.transform.position)).sqrMagnitude <= 36f;
                if (near && fish.Catch.Claim(peer, attempt)) fish.ClaimedAt = Time.unscaledTime;
                if (kind == FishingMessage.Confirm && !fish.Catch.Granted) {
                    var granted = near && fish.Catch.Grant(peer, attempt);
                    if (granted) fish.ClaimedAt = Time.unscaledTime;
                    Send(FishMessage(granted ? FishingMessage.Grant : FishingMessage.Denied, id, attempt, peer));
                }
            } else if (kind is FishingMessage.Taken or FishingMessage.Release &&
                       fish.Catch.Finish(peer, attempt, kind == FishingMessage.Taken) && fish.Catch.Taken) {
                CollectForPartner(fish);
            }
        } catch (Exception error) {
            FishingError(error);
        }
    }

    private void CollectForPartner(LocalFish fish) {
        ForgetFish(fish);
        if (fish.Control != null) fish.Control.SendEvent("PICKUP");
    }

    private bool FindFishPrefab() {
        if (_fishPrefab != null && _fishClips != null) return true;
        foreach (var candidate in Resources.FindObjectsOfTypeAll<CollectableItemPickup>()) {
            if (candidate == null || candidate.name != "Reelbug Pickup" || candidate.transform.parent == null ||
                candidate.transform.parent.Find("Sprite")?.GetComponent<tk2dSpriteAnimator>() is not { } clips)
                continue;
            _fishPrefab = candidate;
            _fishClips = clips;
            if (!candidate.gameObject.scene.IsValid()) break;
        }
        return _fishPrefab != null && _fishClips != null;
    }

    private void RenderFish(ushort peer, FishingFrame frame) {
        var key = (peer, frame.Id);
        if (_remoteFish.TryGetValue(key, out var view) &&
            (view.Collected || view.Sequence >= frame.Sequence || view.Pickup.Item.name != frame.Item)) return;
        if (!FindFishPrefab() || _fishClips!.GetClipByName(frame.Clip)?.frames is not { Length: > 0 } frames)
            return;
        var sheet = frames[0].spriteCollection;
        if (sheet == null || sheet.GetSpriteIdByName(frame.Sprite, -1) is not (>= 0 and var index)) return;
        if (view == null) {
            if (_remoteFish.Count >= 64 || FindSavedItem(_fishType!.FullName!, frame.Item) is not { } item ||
                item.GetType() != _fishType) return;
            var root = new GameObject("Partner catch");
            root.SetActive(false);
            try {
                var pickup = Object.Instantiate(_fishPrefab!, root.transform, false);
                pickup.gameObject.SetActive(false);
                pickup.SetItem(item, false);
                pickup.SetFling(false);
                pickup.SetActivation(false);
                var start = new UnityEvent();
                _pickupStart!.SetValue(pickup, start);
                pickup.OnPickup = new UnityEvent();
                pickup.OnPickupEnd = new UnityEvent();
                pickup.OnPickedUp = new UnityEvent();
                view = new RemoteFish(peer, frame.Id, root, pickup);
                start.AddListener(() => RequestFish(view));
                pickup.OnPickedUp.AddListener(() => view.Collected = true);
                var child = new GameObject("Sprite") { layer = _fishClips.gameObject.layer };
                child.transform.SetParent(root.transform, false);
                view.Sprite = tk2dBaseSprite.AddComponent<tk2dSprite>(child, sheet, index);
                root.SetActive(true);
                _remoteFish.Add(key, view);
            } catch {
                Object.Destroy(root);
                throw;
            }
        }
        view.Sequence = frame.Sequence;
        view.Seen = Time.unscaledTime;
        var depth = _playerData[peer].PlayerObject?.transform.position.z ?? 0f;
        view.Root.transform.position = new Vector3(frame.X, frame.Y, depth);
        view.Sprite!.SetSprite(sheet, index);
        view.Sprite.scale = new Vector3(frame.ScaleX, frame.ScaleY, 1);
        view.Sprite.transform.rotation = Quaternion.Euler(0, 0, frame.Angle);
        view.Pickup.transform.position = new Vector3(frame.PickupX, frame.PickupY, depth + .001f);
        if (!PickingUp(view.Pickup)) view.Pickup.gameObject.SetActive(frame.Ready);
    }

    private static void RemoveFishView(RemoteFish view) {
        if (view.Root == null) return;
        view.Root.SetActive(false);
        Object.Destroy(view.Root);
    }
}
