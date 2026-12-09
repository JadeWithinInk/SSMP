extern alias production;
using Newtonsoft.Json;
using LastRoom = production::SSMP.Game.Settings.LastRoom;
using RoomEntry = production::SSMP.Game.Settings.RoomEntry;
using RoomJoin = production::SSMP.Game.Settings.RoomJoin;

namespace ProtocolCheck;

internal static class RoomRejoinCheck {
    public static void Run() {
        foreach (var entry in new[] { RoomEntry.Direct, RoomEntry.RoomCode, RoomEntry.Steam }) {
            LastRoom Route(string key = "") => new() {
                Entry = entry, Destination = entry == RoomEntry.Direct ? "localhost" : "AB12",
                Port = 26960, SteamHost = entry == RoomEntry.Steam ? 42ul : 0,
                SteamLobby = entry == RoomEntry.Steam ? 123ul : 0, HostKey = key
            };
            var initial = new RoomJoin(Route("host"));
            Require(!initial.Room.CanReturn && initial.PlayedSlot(0) == null, "no played slot");
            var played = initial.PlayedSlot(3)!;
            Require(played.CanReturn && !initial.TakeReady(), "manual connection");
            Require(!initial.ShouldForget(played, lost: true), "timeout or unannounced loss");
            Require(initial.ShouldForget(played, lost: false), "leave, kick, ban or shutdown");

            var saved = JsonConvert.DeserializeObject<LastRoom>(JsonConvert.SerializeObject(played))!;
            var retry = new RoomJoin(Route(), saved);
            Require(!retry.TakeReady() && retry.TakeSlot() == 0, "waiting for host identity");
            Require(!retry.ShouldForget(saved, lost: true), "retry lost before host announced");
            Require(retry.ShouldForget(saved, lost: false), "explicit exit before save selection");
            if (entry == RoomEntry.Steam) {
                Require(!retry.AcceptsSteamOwner(84) && retry.AcceptsSteamOwner(42), "Steam lobby ownership changed");
                retry.Room.SteamLobby++;
            }
            retry.Room.HostKey = "host";
            Require(retry.TakeReady() && !retry.TakeReady(), "ready once for a verified host");
            Require(retry.TakeSlot() == 3 && retry.TakeSlot() == 0 && retry.CanSubmit, "choose once after restart");
            retry.CancelAutomation();
            Require(!retry.CanSubmit, "disconnect or manual input between black-thread impacts");

            var manual = new RoomJoin(Route("host"));
            Require(!manual.TakeReady() && manual.TakeSlot() == 0, "manual join to same room");
            var replacement = new RoomJoin(Route("different-host"), saved);
            Require(!replacement.TakeReady() && replacement.TakeSlot() == 0 &&
                    !replacement.ShouldForget(saved, false), "address or code reused by another host");
            var cancelled = new RoomJoin(Route("host"), saved);
            cancelled.CancelAutomation();
            Require(!cancelled.TakeReady() && cancelled.TakeSlot() == 0, "late callback after cancellation");

            var elsewhere = Route("host");
            if (entry == RoomEntry.Steam) elsewhere.SteamHost++;
            else if (entry == RoomEntry.Direct) elsewhere.Port++;
            else elsewhere.Destination = "another-code";
            var other = new RoomJoin(elsewhere, saved);
            Require(!other.TakeReady() && !other.ShouldForget(saved, false), "different destination");

            saved.Slot = 5;
            Require(!saved.CanReturn && !new RoomJoin(Route("host"), saved).TakeReady(), "invalid persisted slot");
        }
        CheckHostAnnouncement();
        Console.WriteLine("Room rejoin lifecycle passed for Steam, room code and direct joins.");
    }

    private static void CheckHostAnnouncement() {
        var host = new SSMP.Game.Client.Save.CoopSave(0);
        var guest = new SSMP.Game.Client.Save.CoopSave(1);
        host.Connect(guest, loaded: false);
        guest.Connect(host, loaded: false);
        var route = new LastRoom { Entry = RoomEntry.RoomCode, Destination = "AB12" };
        var saved = new LastRoom { Entry = RoomEntry.RoomCode, Destination = "AB12", HostKey = host.Self.SaveKey, Slot = 2 };
        var join = new RoomJoin(route, saved);
        var ready = 0;
        guest.RoomHostAnnounced += (key, _) => {
            join.Room.HostKey = key;
            if (join.TakeReady()) ready++;
        };
        host.Tick();
        Require(host.Sent.Count > 0, "host publishes identity before choosing a save");
        while (host.Sent.TryDequeue(out var packet)) {
            guest.Receive(host, packet);
            guest.Receive(host, packet);
        }
        Require(ready == 1 && join.TakeSlot() == 2, "host catalog drives one ready and the correct slot");
    }

    private static void Require(bool passed, string scenario) {
        if (!passed) throw new InvalidOperationException("Room rejoin: " + scenario);
    }
}
