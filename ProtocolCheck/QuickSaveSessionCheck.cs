using SSMP.Game.Client.Save;
using SSMP.Networking.Packet.Data;
using UnityEngine;
using Random = System.Random;

namespace ProtocolCheck;

internal static class QuickSaveSessionCheck {
    public static void Run() {
        Application.persistentDataPath = Path.Combine(Path.GetTempPath(), "ssmp-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Application.persistentDataPath);
        try {
            CheckTransfer();
            CheckAuthority();
            CheckFeedbackSession();
            CheckSession();
            CheckBossSave();
            CheckDeathReturn();
            CheckDepartures();
        } finally {
            Directory.Delete(Application.persistentDataPath, true);
        }
        Console.WriteLine("Team quick save passed: chunk integrity, role checks, three-player capture and repeated rollback, request approval, prepare refusal, transfer timeout and commit failure.");
    }

    private static void CheckFeedbackSession() {
        var host = new CoopSave(0);
        var guest = new CoopSave(1);
        var other = new CoopSave(2);
        var team = new[] { host, guest, other };
        foreach (var player in team) {
            foreach (var peer in team.Where(p => p != player)) player.Connect(peer);
        }

        Pump(team, (_, packet) => {
            if ((QuickAction) packet.Part == QuickAction.Catalog) {
                Expect(packet.Names.Count == 2, "The host changed the catalog shape for older clients.");
            }
            return true;
        });
        var session = host.FeedbackSession;
        Expect(Guid.TryParseExact(session, "N", out var id) && id != Guid.Empty &&
            team.All(p => p.FeedbackSession == session), "Reports from the same room must share a random ID.");
        host.SitOnBench();
        Pump(team);
        Expect(team.All(p => p.FeedbackSession == session), "Refreshing a save catalog changed the room ID.");

        guest.LoseConnection();
        Expect(guest.FeedbackSession == session, "A disconnected guest cannot report the last room.");
        guest.BeginConnectionAttempt();
        Expect(guest.FeedbackSession == null, "A connection attempt reused the previous room.");
        guest.Connect(host);
        Expect(guest.FeedbackSession == null, "A guest reported a previous room before receiving the catalog.");
        Pump(team);
        Expect(guest.FeedbackSession == session, "A returning guest missed the original room ID.");

        host.LoseConnection();
        guest.LoseConnection();
        host.Connect(guest);
        guest.Connect(host);
        Pump([host, guest]);
        Expect(host.FeedbackSession != null && host.FeedbackSession != session &&
            guest.FeedbackSession == host.FeedbackSession, "A new room reused the previous room ID.");
        guest.Receive(host, new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.QuickSession, Part = (ushort) QuickAction.Catalog,
            Key = 1, Names = ["", ""], ObjectPath = session!
        });
        Expect(guest.FeedbackSession == host.FeedbackSession, "An obsolete catalog changed the room ID.");
        guest.LoseConnection();
        guest.Connect(host);
        ulong catalog = 0;
        foreach (var value in new[] { "", "not a room ID", Guid.Empty.ToString("N") }) {
            guest.Receive(host, new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.QuickSession, Part = (ushort) QuickAction.Catalog,
                Key = ++catalog, Names = ["BossGate", DateTime.UtcNow.Ticks.ToString()], ObjectPath = value
            });
            Expect(guest.FeedbackSession == null && guest.QuickSlotLabel() != "",
                "A legacy or invalid room ID must not affect the save catalog.");
        }
    }

    private static void CheckDepartures() {
        var host = new CoopSave(0) { State = "host", SavedDepartures = true };
        var guest = new CoopSave(1) { State = "guest", SavedDepartures = true };
        var team = new[] { host, guest };
        host.Connect(guest);
        guest.Connect(host);
        host.QuickSaveNow();
        Pump(team);
        host.QuickLoadNow();
        Pump(team);
        foreach (var player in team) {
            player.CheckDepartures();
            Expect(player.DepartureCount == 4, "Quick load undid departures that were already in the save.");
            player.SavedDepartures = false;
        }

        host.QuickLoadNow();
        Pump(team);
        Expect(team.All(p => p.DepartureCount == 0), "An earlier save inherited later departures.");
        host.TryDeparture(guest, false, true);
        Expect(host.DepartureCount == 0, "A new departure ignored the local player's missing conversation.");
        guest.TryDeparture(host, true, false);
        Expect(guest.DepartureCount == 0, "A new departure ignored the partner's missing conversation.");
        guest.TryDeparture(host, true, true);
        Expect(guest.DepartureCount == 4, "A new departure was blocked with everyone ready.");
    }

    private static void CheckDeathReturn() {
        var host = new CoopSave(0) { State = "host position" };
        var guest = new CoopSave(1) { State = "guest position" };
        var team = new[] { host, guest };
        host.Connect(guest);
        guest.Connect(host);
        host.QuickSaveNow();
        ulong anchor = 0;
        Pump(team, (sender, packet) => {
            if (sender == host && (QuickAction) packet.Part == QuickAction.Catalog) anchor = packet.Sequence;
            return true;
        });
        Expect(guest.Generation > 0 && anchor == (ulong) guest.Generation,
            "After a death the guest cannot distinguish an active team position from a bench save.");
        host.State = guest.State = "uncommitted";
        host.RejectSlotWrite = true;
        host.QuickSaveNow();
        Pump(team);
        host.RejectSlotWrite = false;
        foreach (var player in team) {
            var place = player == host ? "host position" : "guest position";
            player.State = "after death";
            Expect(player.GetUp(1) == null, "An ordinary bench visit started a return.");
            player.DieAt(1);
            Expect(player.GetUp(1) == null && player.GetUp(2, ready: false) == null,
                "The return moved a dead or seated player.");
            Expect(player.GetUp(2) == place && player.GetUp(2) == null && player.State == "after death",
                "Getting up must return each player once to their own position without rolling back progress.");
            player.DieAt(3);
            Expect(player.GetUp(4, scene: "Elsewhere") == null && player.GetUp(5) == null,
                "A special respawn kept a stale return.");
            player.DieAt(6);
        }
        host.SitOnBench();
        Pump(team);
        Expect(team.All(player => player.GetUp(7) == null), "The host's new bench must supersede the old team position.");
        guest.Receive(host, new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.QuickSession, Part = (ushort) QuickAction.Catalog,
            Key = ulong.MaxValue, Sequence = anchor + 1, Names = ["BossGate", guest.Generation.ToString()]
        });
        guest.DieAt(8);
        Expect(guest.GetUp(9) == null, "Another save in the same room must not reuse stale coordinates.");
    }

    private static void CheckBossSave() {
        var bossWaiting = true;
        var host = new CoopSave(0) { State = "host checkpoint", HasPendingBossFight = _ => bossWaiting };
        var guest = new CoopSave(1) { State = "guest checkpoint" };
        var team = new[] { host, guest };
        host.Connect(guest);
        guest.Connect(host);

        host.SaveBeforeBoss();
        Pump(team);
        Expect(team.All(player => player.QuickSavedScene == "BossGate" && !player.Frozen),
            "The pre-fight save was not committed for the full team.");

        host.State = guest.State = "later";
        host.SaveBeforeBoss();
        Pump(team, (sender, packet) => {
            if (sender == guest && (QuickAction) packet.Part == QuickAction.CapturedPart)
                bossWaiting = false;
            return true;
        });
        Expect(team.All(player => !player.Frozen), "A boss that started during capture left the team frozen.");
        bossWaiting = true;

        host.SaveBeforeBoss();
        Pump(team, (sender, packet) => {
            if (sender == guest && (QuickAction) packet.Part == QuickAction.CapturedPart)
                host.RoomSafeForSave = false;
            return true;
        });
        Expect(team.All(player => !player.Frozen), "A changed room left the team frozen.");
        host.RoomSafeForSave = true;

        host.SaveBeforeBoss();
        Pump(team, (sender, packet) => sender != guest || (QuickAction) packet.Part != QuickAction.Frozen);
        Time.realtimeSinceStartup += 3;
        Pump(team);
        Expect(team.All(player => !player.Frozen), "An automatic save waited for the manual save timeout.");

        host.QuickLoadNow();
        Pump(team);
        Expect(host.State == "host checkpoint" && guest.State == "guest checkpoint",
            "A cancelled pre-fight capture overwrote a valid checkpoint.");
        Console.WriteLine("Pre-fight co-op save passed: commit, fight start, changed room, bounded wait and retained checkpoint.");
    }

    private static void CheckSession() {
        var team = new[] { new CoopSave(0), new CoopSave(1), new CoopSave(2) };
        var host = team[0];
        var guest = team[1];
        var other = team[2];
        var noise = new byte[8000];
        new Random(1).NextBytes(noise);
        foreach (var player in team) {
            player.State = player.Self.SaveKey + Convert.ToBase64String(noise);
            foreach (var peer in team.Where(p => p != player)) {
                player.Connect(peer);
            }
        }

        string guestToast = "";
        guest.QuickNotice += s => guestToast = s;
        host.QuickSaveNow();
        Pump(team, (sender, packet) => sender != other || (QuickAction) packet.Part != QuickAction.Frozen);
        Expect(team.All(p => p.Frozen && p.Captures == 0), "No captures are valid until the full team is frozen.");
        Time.realtimeSinceStartup += 91;
        Pump(team);
        Expect(team.All(p => !p.Frozen), "A stalled freeze barrier must be reversible.");
        host.DelaySlotWrite = true;
        host.QuickSaveNow();
        Expect(host.Frozen, "Host must freeze before requesting captures.");
        Pump(team);
        Expect(team.All(p => p.Frozen && p.QuickSlotLabel().Length == 0) && host.CompleteSlotWrite != null,
            "A captured save must wait for the native slot write before announcing success.");
        host.CompleteSlotWrite!();
        host.DelaySlotWrite = false;
        Pump(team);
        Expect(guest.Generation > 0 && guest.Generation == other.Generation, "Guests did not receive the committed generation.");
        Expect(team.All(p => !p.Frozen && p.QuickSlotLabel() != ""), "Capture must publish to all players.");

        var english = host.QuickSlotLabel();
        Expect(english.StartsWith("Deep Docks · ") && guestToast.EndsWith(english),
            "Save toast and slot must show the same localized area and save time.");
        TeamCherry.Localization.Language.Selected = 1;
        Expect(guest.QuickSlotLabel() == english.Replace("Deep Docks", "深坞") &&
            QuickSaveLocation.Area("UnmappedRoom") == "UnmappedRoom",
            "Clients must format the host's scene locally and keep unknown room IDs usable.");
        TeamCherry.Localization.Language.Selected = 0;

        foreach (var player in team) {
            player.State = "second-" + player.Self.SaveKey;
        }
        var current = team.Select(p => p.State).ToArray();
        host.QuickSaveNow();
        Pump(team);
        host.RejectSlotWrite = true;
        foreach (var player in team) player.State = "failed-write";
        host.QuickSaveNow();
        Pump(team);
        host.RejectSlotWrite = false;
        Expect(team.All(p => !p.Frozen) && guestToast == "Could not write the save slot.",
            "A failed native write was reported as a committed save.");
        for (var i = 0; i < 3; i++) {
            foreach (var player in team) {
                player.State = "spent";
            }
            guest.QuickLoadNow();
            Pump(team);
            Expect(host.QuickRequester.Contains(guest.Self.Username) && team.All(p => p.State == "spent"),
                "A guest must wait for host approval.");
            host.QuickAnswerRequest(true);
            Pump(team);
            Expect(current.SequenceEqual(team.Select(p => p.State)), "Every player must recover their own latest saved state.");
            Expect(host.Epoch != 0 && team.All(p => p.Epoch == host.Epoch && !p.Frozen), "All epochs must agree.");
        }
        var epoch = host.Epoch;
        other.RejectPreparation = true;
        host.QuickLoadNow();
        Pump(team);
        Expect(current.SequenceEqual(team.Select(p => p.State)) && team.All(p => !p.Frozen && p.Epoch == epoch),
            "A failed preparation must release everyone without applying any snapshot.");
        other.RejectPreparation = false;

        host.QuickSaveNow();
        Pump(team, (sender, packet) => sender != other || (QuickAction) packet.Part != QuickAction.CapturedPart);
        Time.realtimeSinceStartup += 91;
        Pump(team);
        Expect(team.All(p => !p.Frozen), "Timeout must release the team.");
        host.QuickLoadNow();
        Pump(team);
        Expect(current.SequenceEqual(team.Select(p => p.State)), "An incomplete capture replaced the current checkpoint.");

        other.RejectCommit = true;
        host.QuickLoadNow();
        Pump(team);
        Expect(team.All(p => !p.Connected), "Divergent players continued after commit failure.");
    }

    internal static void Pump(CoopSave[] team, Func<CoopSave, CoopSaveUpdate, bool>? deliver = null) {
        for (var i = 0; i < 100; i++) {
            Time.realtimeSinceStartup += .06f;
            foreach (var sender in team) {
                sender.Tick();
                while (sender.Sent.TryDequeue(out var packet)) {
                    if (deliver?.Invoke(sender, packet) == false) continue;
                    foreach (var peer in team.Where(p => p.Connected && p != sender &&
                        (packet.TargetId == CoopTargets.Everyone || packet.TargetId == p.Self.Id))) {
                        if (QuickAuthority.MaySend((QuickAction) packet.Part, sender.QuickIsHost, peer.QuickIsHost)) {
                            peer.Receive(sender, packet);
                        }
                    }
                }
            }
        }
    }

    private static void CheckAuthority() {
        foreach (var action in Enum.GetValues<QuickAction>()) {
            Expect(!QuickAuthority.MaySend(action, false, false), "Guest packets must never control another guest.");
        }
        Expect(!QuickAuthority.MaySend(QuickAction.Commit, false, true), "A guest could initiate a commit.");
        Expect(!QuickAuthority.MaySend((QuickAction) 65535, true, false), "Unknown action was forwarded.");
    }

    private static void CheckTransfer() {
        var data = new byte[2100];
        new Random(7).NextBytes(data);
        var digest = QuickSaveTransfer.Digest(data);
        var transfer = new QuickSaveTransfer(data.Length, digest);
        Expect(transfer.Accept(data.Length, digest, 2, data[1800..]) == null &&
            transfer.Accept(data.Length, digest, 2, data[1800..]) == null &&
            transfer.Accept(data.Length, digest, 0, data[..900]) == null &&
            data.SequenceEqual(transfer.Accept(data.Length, digest, 1, data[900..1800])!), "Reordered or duplicate chunks broke a transfer.");
        var corrupt = new QuickSaveTransfer(10, digest);
        try {
            corrupt.Accept(10, digest, 0, data[..10]);
            throw new Exception("Corrupt snapshot passed the transfer checksum.");
        } catch (InvalidDataException) { }
    }

    private static void Expect(bool condition, string message) {
        if (!condition) throw new Exception(message);
    }
}
