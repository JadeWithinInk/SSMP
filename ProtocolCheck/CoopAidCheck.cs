extern alias production;

using production::SSMP.Game.Client.Save;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using Sample = production::SSMP.Game.Client.Save.VitalsSample;

namespace ProtocolCheck;

internal static class CoopAidCheck {
    internal static void Run() {
        var target = new CoopTarget();
        target.Consider(3, 6, 0, true);
        target.Consider(4, float.NaN, 1, true);
        Require(target.Id == null, "Out of reach or malformed positions must not select a partner.");
        target.Consider(7, -1, 0, true);
        target.Consider(8, 3, 4, true);
        Require(target.Id == 8, "A reachable partner in front should take priority.");
        target.Consider(9, 3, 4, true);
        Require(target.Id == null, "Overlapping partners are ambiguous.");

        var token = Guid.NewGuid().ToString("N");
        var vitals = RoundTrip(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.TeammateVitals, PlayerId = 9, TargetId = 7, Key = 123,
            Scene = "Room", Sequence = 12, Amounts = [2, 6, 0, 4, 9], Part = 1, PartnerKey = token, PlayTime = 10,
            ObjectPath = Guid.NewGuid().ToString("N")
        });
        var sample = new Sample();
        bool Read(ulong seq, bool brace, float time) {
            if (!sample.Receive(123, "Room", 1, vitals.Key, vitals.Scene,
                    seq, vitals.Amounts, time, brace, vitals.PartnerKey, vitals.PlayTime)) return false;
            if (brace) BraceTiming.ReadStance(vitals, sample);
            return true;
        }
        Require(Read(vitals.Sequence, vitals.Part == 1, 5f) && sample.Bracing(1, 5.2f) &&
            !sample.Bracing(2, 5.2f) && !sample.Bracing(1, 6f), "A brace persisted across a room or timeout.");
        Require(Read(14, false, 6f) && !Read(13, true, 6.1f) && !sample.Bracing(1, 6.2f),
            "A late stance undid the release.");
        var request = RoundTrip(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.CoopAid, PlayerId = 7, TargetId = 9, Key = vitals.Key, Scene = vitals.Scene,
            Sequence = 8, Part = (ushort) AidMessage.Request, PartnerKey = sample.AidToken, PlayTime = sample.Issued
        });
        Require(request.Kind == CoopSaveUpdateKind.CoopAid && request.PlayerId == 7 && request.TargetId == 9 &&
            request.IsReliable && !request.DropReliableDataIfNewerExists &&
            AidReceipt.Fresh(token, request.PartnerKey, request.PlayTime, 11f) &&
            !AidReceipt.Fresh("next visit", request.PartnerKey, request.PlayTime, 11f) &&
            !AidReceipt.Fresh(token, request.PartnerKey, request.PlayTime, 14f) &&
            !AidReceipt.Fresh(token, request.PartnerKey, request.PlayTime, 9f) &&
            !AidReceipt.Fresh(token, request.PartnerKey, float.NaN, 10f), "Invalid request lifetime.");

        var payment = new AidPayment();
        Require(!AidPayment.EndsCast("Cancel All", true) && AidPayment.EndsCast("Cancel All", false) &&
            AidPayment.EndsCast("Cancel Frame", false) && AidPayment.EndsCast("Idle", false),
            "The initial FSM CANCEL that starts a bind is distinct from a later interruption.");
        payment.Record(12, 3);
        Require(payment.Paid == 9 && payment.Cancel() == 9 && payment.Cancelled && payment.Cancel() == 0,
            "A target leaving, then disconnecting, must refund precisely the observed cost once.");
        var interrupted = new AidPayment();
        interrupted.Record(9, 0);
        Require(AidPayment.EndsCast("End Bind", false) && !interrupted.Cancelled && interrupted.Paid == 9,
            "Being hit should keep the original cost.");
        var first = new AidReceipt();
        var second = new AidReceipt();
        var health = 4;
        var attempts = 0;
        bool Apply() {
            attempts++;
            var amount = AidReceipt.Recovery(health, 6);
            health += amount;
            return amount > 0;
        }
        Require(first.Answer(request.Sequence, Apply) == AidMessage.Applied &&
            first.Answer(request.Sequence, Apply) == AidMessage.Applied && health == 6 && attempts == 1,
            "Repeating the request must replay the receipt without a second heal.");
        Require(second.Answer(8, Apply) == AidMessage.Declined && health == 6, "Another caster paid for a full target.");
        health = 5;
        Require(second.Answer(8, Apply) == AidMessage.Declined && first.Answer(7, Apply) == AidMessage.Declined &&
            attempts == 2 && health == 5, "A late request became valid after damage.");
        Require(first.Answer(9, Apply) == AidMessage.Applied && health == 6 && AidReceipt.Recovery(0, 6) == 0,
            "Aid must clamp to the maximum and never revive a downed partner.");
        Console.WriteLine("Co-op aid passed: target, stance, freshness, wire, duplicate and competing heals.");
    }

    private static CoopSaveUpdate RoundTrip(CoopSaveUpdate update) {
        var packet = new Packet();
        update.Copy().WriteData(packet);
        return new CoopSaveUpdate(new Packet(packet.ToArray()));
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
