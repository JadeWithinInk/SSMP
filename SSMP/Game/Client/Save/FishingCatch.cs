using System;
using System.Collections.Generic;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal sealed class FishingCatch {
    private readonly Dictionary<ushort, ulong> _last = [];
    internal ushort? Holder { get; private set; }
    private ulong _attempt;
    internal bool Taken { get; private set; }
    internal bool Granted { get; private set; }

    internal bool Claim(ushort player, ulong attempt) {
        if (Taken || attempt == 0 || _last.TryGetValue(player, out var last) && attempt <= last) return false;
        _last[player] = attempt;
        if (Holder != null) return false;
        Holder = player;
        _attempt = attempt;
        return true;
    }

    internal bool Finish(ushort player, ulong attempt, bool success) {
        if (!success && (!_last.TryGetValue(player, out var last) || last < attempt)) _last[player] = attempt;
        if (Holder != player || _attempt != attempt || success && !Granted) return false;
        Taken = success;
        Granted = false;
        Holder = null;
        return true;
    }

    internal bool Grant(ushort player, ulong attempt) {
        if (Granted || Holder != player || _attempt != attempt) return false;
        Granted = true;
        return true;
    }

    internal bool TakeLocally(ulong attempt) =>
        Claim(CoopTargets.Everyone, attempt) && Grant(CoopTargets.Everyone, attempt);

    internal bool Close() => Holder is { } player && Finish(player, _attempt, Granted) && Taken;
}

internal enum FishingMessage : ushort { Show, Gone, Claim, Confirm, Grant, Release, Taken, Denied }

internal readonly record struct FishingFrame(Guid Id, ulong Sequence, string Item, float X, float Y, bool Ready,
    float ScaleX, float ScaleY, float Angle, string Clip, string Sprite, float PickupX, float PickupY) {
    internal CoopSaveUpdate Packet(ulong key, string scene, int visit) => new() {
        Kind = CoopSaveUpdateKind.Fishing, Key = key, Scene = scene, Amounts = [visit],
        ObjectPath = Id.ToString("N"), Sequence = Sequence, Part = (ushort) FishingMessage.Show,
        PartCount = Ready ? (ushort) 1 : (ushort) 0, PartnerKey = Item, FsmName = Clip, StateName = Sprite,
        Values = [X, Y, ScaleX, ScaleY, Angle, PickupX, PickupY]
    };

    internal static bool ValidRoute(CoopSaveUpdate data) =>
        (FishingMessage) data.Part switch {
            FishingMessage.Show or FishingMessage.Gone => true,
            FishingMessage.Claim or FishingMessage.Confirm or FishingMessage.Grant or FishingMessage.Release or
                FishingMessage.Taken or FishingMessage.Denied =>
                data.RoomTargets == null && data.TargetId != CoopTargets.Everyone,
            _ => false
        };

    internal static bool InRoom(CoopSaveUpdate data, ulong key, string scene, int visit, out Guid id) {
        id = default;
        return data.Kind == CoopSaveUpdateKind.Fishing && key != 0 && data.Key == key &&
            scene.Length > 0 && data.Scene == scene && visit > 0 && data.Amounts is [var room] && room == visit &&
            data.Sequence != 0 && Guid.TryParseExact(data.ObjectPath, "N", out id) && id != Guid.Empty;
    }

    internal static bool Read(CoopSaveUpdate data, ulong key, string scene, int visit, out FishingFrame frame) {
        frame = default;
        if (!InRoom(data, key, scene, visit, out var id) || (FishingMessage) data.Part != FishingMessage.Show ||
            data.PartCount > 1 || data.PartnerKey.Length is 0 or > 128 || data.FsmName.Length is 0 or > 128 ||
            data.StateName.Length is 0 or > 128 ||
            data.Values is not [var x, var y, var sx, var sy, var angle, var px, var py] ||
            !(MathF.Abs(x) < 100000 && MathF.Abs(y) < 100000 && MathF.Abs(sx) is > 0 and <= 10 &&
              MathF.Abs(sy) is > 0 and <= 10 && MathF.Abs(angle) <= 360 &&
              MathF.Abs(px - x) < 10 && MathF.Abs(py - y) < 10)) return false;
        frame = new(id, data.Sequence, data.PartnerKey, x, y, data.PartCount == 1, sx, sy, angle,
            data.FsmName, data.StateName, px, py);
        return true;
    }
}
