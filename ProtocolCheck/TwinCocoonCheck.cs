extern alias production;

using production::SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class TwinCocoonCheck {
    internal static void Run() {
        SharedShield();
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

    private static void SharedShield() {
        var a = new TwinCocoon();
        var b = new TwinCocoon();
        a.Start(11);
        b.Start(12);
        a.Arm(11, true);
        b.Arm(12, true);
        Require(b.Block(new object(), 1, false, out var spent) && spent, "Second player could not block.");
        a.Arm(11, false);
        a.Arm(11, true);
        Require(!a.Block(new object(), 1, false, out _), "A stale update rearmed the partner.");
        a.Start(13);
        a.Arm(13, true);
        a.Finish(false, 2, 5, 8, 1.1f);
        Require(a.Block(new object(), 1.2f, false, out var used) && used,
            "The faster binder lost protection before the shared cocoon opened.");
        a.Start(14);
        a.Arm(14, true);
        a.Finish(false, 2, 5, 8, 1.3f);
        Require(a.End(14, true, false, 5, 8, 1.4f).Heal && !a.HasProtection,
            "A shield outlived the joint reward.");
        var key = Guid.NewGuid();
        var claim = new CocoonClaim(key, 12, 2, 5f);
        var live = new ComboShow(key, ComboForm.Cocoon, ComboPhase.Live, 0, 3, ComboWire.Self,
            11, 12, default, default, default, default, 1.45f, 3f);
        Require(claim.Result(live) == null && claim.Result(live with { Mask = 2 }) == true &&
            claim.Result(live with { Mask = 1 }) == false && claim.Result(live with { Phase = ComboPhase.Stop }) == false &&
            claim.Result(live with { Token = Guid.NewGuid(), Mask = 2 }) == null &&
            claim.Result(live with { SecondCast = 13, Mask = 2 }) == null && !claim.Expired(5.9f) && claim.Expired(6f),
            "Pending hit matched the wrong cocoon, result or deadline.");
        var burst = live with { Phase = ComboPhase.Burst, Mask = 1, C = new(2, 0) };
        Require(claim.Result(burst) == true && claim.Result(burst with { Mask = 2, C = new(1, 0) }) == false,
            "Blue health and shield ownership were confused during a reordered burst.");
    }

    private static void Require(bool ok, string reason) {
        if (!ok) throw new InvalidOperationException(reason);
    }
}
