extern alias production;

using production::SSMP.Game.Client.Save;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;

namespace ProtocolCheck;

internal static class CoopBounceChecks {
    internal static void Run() {
        var link = new DuetLink();
        link.Consider(4, 26f);
        if (link.Nearest != null) throw new InvalidOperationException("Distant players started a duet.");
        link.Consider(0, 25f);
        link.Consider(1, 4f);
        link.Consider(2, 9f);
        if (link.Nearest != 1) throw new InvalidOperationException("A performer should link only to the nearest earlier voice.");

        var window = new CoopBounceWindow();
        if (window.TryUse(true) || window.Used || !window.TryUse(false)) {
            throw new InvalidOperationException("A normal hit should neither trigger nor consume a borrowed bounce.");
        }

        if (window.TryUse(false)) {
            throw new InvalidOperationException("A second partner must not grant another bounce in mid-air.");
        }

        window.Land(false);
        if (window.TryUse(false)) {
            throw new InvalidOperationException("A false landing restored a mid-air bounce.");
        }

        window.Land(true);
        if (!window.TryUse(false) || window.TryUse(false)) {
            throw new InvalidOperationException("Landing must restore exactly one borrowed bounce.");
        }
        CheckBraceAnimation();
        CheckBraceMessages();
        Console.WriteLine("Co-op bounce and duet passed: hit priority, landing, partner range, brace frames and impact delivery.");
    }

    private static void CheckBraceAnimation() {
        Require(BraceTiming.Frame(0f, 5, 15f) == 0 && BraceTiming.Frame(2f, 5, 15f) == 4,
            "The support should raise the needle and hold the last pose.");
        Require(!BraceTiming.Rising(-1f, 7, 24f) && BraceTiming.Rising(0f, 7, 24f) &&
            BraceTiming.Frame(0f, 7, 24f) == 0 && BraceTiming.Frame(.15f, 7, 24f) == 3 &&
            BraceTiming.Frame(.84f, 7, 24f) == 6 && BraceTiming.Rising(.84f, 7, 24f) &&
            !BraceTiming.Rising(.85f, 7, 24f) && BraceTiming.Rising(.9f, 12, 10f),
            "The upswing should start on contact, finish once and let a held brace resume.");
    }

    private static void CheckBraceMessages() {
        var token = Guid.NewGuid().ToString("N");
        var hit = new BraceImpact(token, 31.25f);
        var outgoing = new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.TeammateVitals, Scene = "Room", Key = 42, Sequence = 13,
            PlayerId = 2, TargetId = 7, Amounts = [4, 5, 0, 8, 9], PartnerKey = "aid", PlayTime = 5.5f
        };
        Require(BraceImpact.Read(outgoing) == null, "Old vitals packets must not imply an upswing.");
        hit.WriteTo(outgoing);
        var packet = new Packet();
        outgoing.Copy().WriteData(packet);
        var incoming = new CoopSaveUpdate(new Packet(packet.ToArray()));
        Require(BraceImpact.Read(incoming) == hit && incoming.PartnerKey == "aid" && incoming.PlayTime == 5.5f &&
            incoming.Part == 0 && incoming.Amounts.Count == 5 && incoming.IsReliable && !incoming.DropReliableDataIfNewerExists,
            "The cosmetic hit did not survive transport or changed another action.");
        var sample = new VitalsSample();
        bool Accept(ulong serial) => sample.Receive(42, "Room", 1, incoming.Key, incoming.Scene,
            serial, incoming.Amounts, 21f);
        Require(Accept(incoming.Sequence) && !Accept(incoming.Sequence) && !Accept(12),
            "Only the first copy of the bounce should play.");
        Require(hit.Matches(token, 31.4f) && !hit.Matches(token, 32f) && !hit.Matches(token, 30f) &&
            !hit.Matches("", 31.4f) && !hit.Matches(Guid.NewGuid().ToString("N"), 31.4f),
            "A late notification reached a released, different or restarted stance.");
        var support = new VitalsSample();
        Require(support.Receive(42, "Room", 2, 42, "Room", 1, incoming.Amounts, 19f, true, issued: 31.25f),
            "Failed to register the brace.");
        support.BraceToken = token;
        Require(support.Bracing(2, 19.2f) && !support.Bracing(3, 19.2f) &&
            hit.Matches(support.BraceToken, support.EstimatedTime(19.2f)), "A spectator compared unrelated clocks.");
        support.Invalidate();
        Require(!support.Bracing(2, 19.2f) && support.BraceToken.Length == 0, "A downed player retained the brace.");
        incoming.Values[0] = float.NaN;
        Require(BraceImpact.Read(incoming) == null, "Invalid timestamps must be ignored.");
        incoming.Values[0] = 31.25f;
        incoming.Amounts[0] = 0;
        Require(BraceImpact.Read(incoming) == null, "A downed jumper produced an impact.");
    }

    private static void Require(bool ok, string message) {
        if (!ok) throw new InvalidOperationException(message);
    }
}
