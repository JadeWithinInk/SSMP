extern alias production;

using production::SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class TwinCocoonCheck {
    internal static void Run() {
        var cast = new TwinCocoon();
        var contact = new object();
        bool Block() => cast.Block(contact, 1f, true, out _);
        cast.Start(7);
        cast.Arm(6, true);
        Require(!Block(), "A different bind granted protection.");
        cast.Arm(7, true);
        Require(cast.Block(contact, 1f, true, out var spent) && spent &&
            cast.Block(contact, 1.01f, true, out spent) && !spent, "Repeated contact charged two blocks.");
        cast.Activate(contact);
        cast.Arm(7, true);
        Require(!cast.Block(contact, 1.02f, true, out _), "A reactivated attack reused the spent shield.");
        Require(cast.Finish(false, 2, 5, 8, 1f) == ComboAction.Heal && cast.Finish(false, 5, 8, 8, 1f) == null,
            "A second heal changed the outcome of a bind.");
        Require(cast.End(6, true, true, 5, 8, 2f) == (false, false) && cast.End(7, true, true, 5, 8, 2f) == (true, true) &&
            cast.End(7, true, true, 5, 8, 2f) == (false, false), "A delayed or repeated reward changed health.");

        cast.Start(8);
        cast.Arm(8, false);
        cast.Arm(8, true);
        Require(!Block() && cast.End(8, true, true, 2, 8, 2f) == (false, false),
            "The partner received a shield or a reward before healing.");
        cast.Start(9);
        Require(cast.Finish(false, 6, 8, 8, 1f) == ComboAction.HealFull, "Overflow was lost.");
        cast.Arm(9, true);
        Require(!Block() && cast.End(9, true, true, 7, 8, 2f) == (false, true),
            "Late pairing protected a completed bind or spent its overflow twice.");
        cast.Start(10);
        Require(cast.Finish(false, 8, 8, 8, 1f) == ComboAction.HealFull &&
            cast.End(10, true, true, 8, 8, 2f) == (false, false), "An unpaired full-health bind gave a reward.");

        foreach (var (skip, before, after) in new[] { (true, 8, 8), (false, 2, 2), (false, 2, 0) }) {
            cast.Start(11);
            cast.Arm(11, true);
            Require(cast.Finish(skip, before, after, 8, 1f) == ComboAction.Cancel && !Block() &&
                cast.End(11, true, true, 4, 8, 2f) == (false, false), "An unsuccessful bind paid out.");
        }
        foreach (var (success, health) in new[] { (false, 3), (true, 0) }) {
            cast.Start(12);
            cast.Arm(12, true);
            cast.Finish(false, 1, 3, 8, 1f);
            Require(cast.End(12, success, true, health, 8, 2f) == (false, false) && cast.Serial == 0,
                "A cancelled pair or downed player kept a reward.");
        }
        cast.Start(13);
        cast.Finish(false, 1, 3, 8, 3f);
        cast.Start(14);
        cast.Arm(14, true);
        cast.Arm(13, false);
        Require(cast.End(13, true, false, 3, 8, 3.5f) == (true, false) && cast.Serial == 14 &&
            cast.Block(contact, 3.6f, false, out _) && !cast.Block(contact, 3.61f, false, out _),
            "An earlier bind lost its reward, cancelled the next bind or cached an untracked contact.");
        cast.Finish(false, 3, 5, 8, 4f);
        Require(cast.End(14, true, true, 7, 8, 11f) == (false, false), "An expired bind paid out.");
        cast.Start(15);
        cast.Finish(false, 5, 7, 8, 12f);
        cast.Arm(15, true);
        cast.Start(16);
        cast.Arm(16, true);
        cast.Clear();
        Require(!Block() && cast.End(15, true, true, 7, 8, 12.5f) == (false, false),
            "A room reset kept a shield or pending award.");
        Console.WriteLine("Twin cocoon passed: one shield, real healing, late pairing, overflow and cancellation.");
    }

    private static void Require(bool ok, string reason) {
        if (!ok) throw new InvalidOperationException(reason);
    }
}
