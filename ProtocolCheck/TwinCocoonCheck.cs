extern alias production;

using production::SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class TwinCocoonCheck {
    internal static void Run() {
        NativeEvasion();
        SharedShield();
        BindCues();
        var cast = new TwinCocoon();
        var contact = new EnemyHit(new object());
        bool Block() => cast.Block(contact, 1f, true, out _);
        cast.Start(7);
        cast.Arm(6, true);
        Require(!Block(), "A different bind granted protection.");
        cast.Arm(7, true);
        Require(cast.Block(contact, 1f, true, out var spent) && spent &&
            cast.Block(contact, 1.01f, true, out spent) && !spent, "Repeated contact charged two blocks.");
        cast.Activate(contact.Source);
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
        Require(!Block(), "Residual silk protected the first binder before pairing.");
        cast.Arm(9, true);
        Require(cast.Block(contact, 1.5f, false, out var used) && used, "The first binder could not share the shield.");
        cast.Arm(9, true);
        Require(!Block() && cast.End(9, true, true, 7, 8, 2f) == (false, true),
            "Late pairing rearmed a spent shield or spent its overflow twice.");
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
        Console.WriteLine("Twin cocoon passed: evasion, one shield, healing, late pairing, overflow and cancellation.");
    }

    private static void NativeEvasion() {
        var projectile = new EnemyHit(new object());
        var body = new EnemyHit(new object(), Body: true);
        var cast = new TwinCocoon();
        foreach (var (avoided, damaging) in new[] {
            (projectile with { Evading = true }, projectile),
            (projectile with { ShadowDashing = true }, projectile with { WhipLashing = true }),
            (body with { ShadowDashing = true }, body),
            (body with { WhipLashing = true }, body with { Evading = true }),
            (projectile with { DownspikeSteps = 1 }, projectile with { DownspikeSteps = 1, NoBounceCooldown = true })
        }) {
            cast.Clear();
            cast.Start(17);
            cast.Arm(17, true);
            Require(cast.Finish(false, 2, 5, 8, 1f) == ComboAction.Heal, "The faster binder did not heal.");
            Require(!cast.Block(avoided, 1.01f, true, out var spent) && !spent &&
                cast.ShieldSerial == 17 && !cast.SameContact(avoided.Source),
                $"Native evasion consumed the shared shield or cached the hit: {avoided}.");
            Require(cast.Block(damaging, 1.02f, true, out spent) && spent &&
                !cast.Block(avoided, 1.03f, true, out spent) && !spent &&
                cast.Block(damaging, 1.035f, true, out spent) && !spent &&
                !cast.Block(damaging with { Source = new object() }, 1.04f, true, out spent) && !spent,
                $"The next damaging contact did not consume exactly one shield: {damaging}.");
        }
    }

    private static void BindCues() {
        var start = new BindCue(ComboWire.Self, 1UL << 40, ComboAction.Bind);
        var heal = start with { Action = ComboAction.Heal };
        var stop = start with { Action = ComboAction.Cancel };
        Require(heal.Follows(start) && !start.Follows(heal) && !heal.Follows(heal) && stop.Follows(heal) &&
            !heal.Follows(stop) && (start with { Serial = start.Serial + 1 }).Follows(stop),
            "A late cue revived or extended a consumed bind.");
        Require(heal.Remaining(.75f) == .5f && heal.Remaining(1.5f) == 0 && stop.Remaining(0) == 0,
            "Residual silk did not fade from the actual heal.");
        var data = heal.Packet(42, "Hall", 3, 12, 1, 10);
        data.PlayerId = 4;
        data.TargetId = 5;
        Require(BindCue.Read(data, 42, "Hall", 3, out var cue) && cue == (heal with { Owner = 4 }) &&
            !BindCue.Read(data, 42, "Hall", 4, out _), "A host cue lost its owner or crossed a room visit.");
        data.Amounts[2] = 5;
        Require(BindCue.Read(data, 42, "Hall", 3, out cue) && cue == heal, "A local cue was not remapped.");
        data.Part = ComboWire.Input;
        Require(!BindCue.Read(data, 42, "Hall", 3, out _), "A guest forged a visual result.");
    }

    private static void SharedShield() {
        var a = new TwinCocoon();
        var b = new TwinCocoon();
        var hit = new EnemyHit(new object());
        var key = Guid.NewGuid();
        var live = new ComboShow(key, ComboForm.Cocoon, ComboPhase.Live, 0, 3, ComboWire.Self,
            11, 12, default, default, default, default, 1.45f, 3f);
        var first = new ComboInput(ComboAction.Bind, 1, 11, .1f, default, true);
        var second = new ComboInput(ComboAction.Bind, 2, 12, .6f, default, false);
        var pair = new ComboPair(new(live.First, first, first.Time), new(live.Second, second, second.Time), live.Form);
        a.Start(11);
        b.Start(12);
        a.Arm(11, true);
        b.Arm(12, true);
        Require(a.Finish(false, 2, 5, 8, .9f) == ComboAction.Heal &&
            pair.A.Apply(first with { Action = ComboAction.Heal, Time = .9f }) && b.Binding &&
            !a.Block(hit with { Evading = true }, .95f, false, out var spent) && !spent && a.ShieldSerial == 11,
            "The faster binder claimed a shield while evading.");
        Require(b.Block(hit, 1, false, out spent) && spent, "Second player could not block.");
        var request = second with { Action = ComboAction.Block, Time = 1, CocoonToken = key };
        Require(pair.TryBlock(live, live.Second, request) is { Mask: 2 } blocked &&
            pair.TryBlock(blocked, live.Second, request) == null &&
            pair.TryBlock(blocked, live.First, request with { Run = first.Run, Serial = first.Serial }) == null,
            "The host lost the partner's block or approved a second one.");
        a.Arm(11, false);
        a.Arm(11, true);
        Require(!a.Block(hit, 1, false, out _), "A stale update rearmed the partner.");
        a.Start(13);
        a.Arm(13, true);
        a.Finish(false, 2, 5, 8, 1.1f);
        Require(a.Block(hit, 1.2f, false, out var used) && used,
            "The faster binder lost protection before the shared cocoon opened.");
        a.Start(14);
        a.Arm(14, true);
        a.Finish(false, 2, 5, 8, 1.3f);
        Require(a.End(14, true, false, 5, 8, 1.4f).Heal && !a.HasProtection,
            "A shield outlived the joint reward.");
        var claim = new CocoonClaim(key, 12, 2, 5f);
        Require(claim.Result(live) == null && claim.Result(live with { Mask = 2 }) == true &&
            claim.Result(live with { Mask = 1 }) == false && claim.Result(live with { Phase = ComboPhase.Stop }) == false &&
            claim.Result(live with { Token = Guid.NewGuid(), Mask = 2 }) == null &&
            claim.Result(live with { SecondCast = 13, Mask = 2 }) == null && !claim.Expired(5.9f) && claim.Expired(6f),
            "Pending hit matched the wrong cocoon, result or deadline.");
        var burst = live with { Phase = ComboPhase.Burst, Mask = 1, C = new(2, 0) };
        Require(claim.Result(burst) == true && claim.Result(burst with { Mask = 2, C = new(1, 0) }) == false,
            "Blue health and shield ownership were confused during a reordered burst.");
        var shield = live with { Mask = 2 };
        var crack = new CocoonCrack(5f, shield.Radius);
        Require(crack.Carries(shield, burst, 5f) &&
            crack.Carries(shield, burst with { Mask = 3 }, 5.30f) &&
            !crack.Carries(shield, burst, 4.99f) &&
            !crack.Carries(shield, burst, 5.32f) &&
            !crack.Carries(live, burst, 5f) &&
            !crack.Carries(shield, burst with { C = new(1, 0) }, 5f) &&
            !crack.Carries(shield, burst with { Token = Guid.NewGuid() }, 5f) &&
            !crack.Carries(shield, burst with { First = 4 }, 5f) &&
            !crack.Carries(shield, burst with { Second = 4 }, 5f) &&
            !crack.Carries(shield, burst with { FirstCast = 13 }, 5f) &&
            !crack.Carries(shield, burst with { SecondCast = 13 }, 5f) &&
            !crack.Carries(shield, burst with { Phase = ComboPhase.Stop }, 5f) &&
            !crack.Carries(burst, burst, 5f),
            "Opening a cocoon lost a fresh crack or replayed an unrelated block.");
    }

    private static void Require(bool ok, string reason) {
        if (!ok) throw new InvalidOperationException(reason);
    }
}
