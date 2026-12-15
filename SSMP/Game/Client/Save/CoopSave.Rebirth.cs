using System;
using System.Collections.Generic;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly CocoonRebirth _observedCocoons = new();
    private readonly List<RebirthView> _rebirths = [];

    private Vector3? CocoonCentre(GameObject? cocoon) {
        try {
            if (cocoon == null || !cocoon.activeInHierarchy) return null;
            return cocoon.GetComponentInChildren<Collider2D>() is { enabled: true } body
                ? body.bounds.center
                : cocoon.transform.position + Vector3.up;
        } catch (Exception error) {
            ReportRescueViewError(error);
            return null;
        }
    }

    private void NoteOpening(RescueTarget target) {
        if (!target.KnockedOut && CocoonCentre(target.Cocoon) is { } centre) {
            _observedCocoons.Close(target.PlayerId, centre.x, centre.y, Time.unscaledTime);
        }
    }

    private bool CanShowRebirth(string scene) {
        try {
            return InActionSession && !ActionSettings().IsPvpEnabled && scene == SceneUtil.GetCurrentSceneName();
        } catch (Exception error) {
            ReportRescueViewError(error);
            return false;
        }
    }

    private void ConfirmRebirth(ClientPlayerData player, CoopSaveUpdate update) {
        try {
            if (!_checkedMembers.Contains(player.Id) || update.Key == 0 ||
                update.Key != _rescueUpdateKeys.GetValueOrDefault(player.Id)) return;
            if (_rescueTargets.TryGetValue(player.Id, out var visible)) NoteOpening(visible);
            if (!_observedCocoons.Confirm(player.Id, update.Key, update.Scene, SceneUtil.GetCurrentSceneName(),
                    Time.unscaledTime, out var point) || !player.IsInLocalScene || !CanShowRebirth(update.Scene)) return;
            var body = player.PlayerObject;
            var z = body == null ? 0f : body.transform.position.z;
            BeginRebirth(player.Id, body, new Vector3(point.X, point.Y, z));
        } catch (Exception error) {
            ReportRescueViewError(error);
        }
    }

    private void BeginRebirth(ushort? member, GameObject? actor, Vector3 centre) {
        try {
            EndRebirth(member);
            _rebirths.Add(new RebirthView(member, actor, centre));
        } catch (Exception error) {
            ReportRescueViewError(error);
        }
    }

    private void TickRebirths() {
        for (var i = _rebirths.Count - 1; i >= 0; i--) {
            var view = _rebirths[i];
            try {
                if (InActionSession && !ActionSettings().IsPvpEnabled && view.Tick()) continue;
            } catch (Exception error) {
                ReportRescueViewError(error);
            }
            RemoveRebirth(i);
        }
    }

    private void RemoveRebirth(int index) {
        var view = _rebirths[index];
        _rebirths.RemoveAt(index);
        try {
            view.Clear();
        } catch (Exception error) {
            ReportRescueViewError(error);
        }
    }

    private void EndRebirth(ushort? member) {
        if (member is { } id) _observedCocoons.Forget(id);
        for (var i = _rebirths.Count - 1; i >= 0; i--) {
            if (_rebirths[i].Member == member) RemoveRebirth(i);
        }
    }

    private void ResetRebirths() {
        _observedCocoons.Clear();
        while (_rebirths.Count != 0) RemoveRebirth(_rebirths.Count - 1);
    }
}
