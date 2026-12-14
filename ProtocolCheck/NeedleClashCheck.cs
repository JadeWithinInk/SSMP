extern alias production;

using production::SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class NeedleClashCheck {
    internal static void Run() {
        var clash = new NeedleClash();
        clash.BeginFrame(0);
        var a = clash.Track(1, 11, true, 0);
        clash.BeginFrame(.03f);
        a = clash.Track(1, 11, true, .03f);
        var b = clash.Track(2, 22, false, .03f);
        Require(a.Started == 0 && NeedleClash.Facing(a, b, 2) && NeedleClash.Facing(b, a, -2) &&
            !NeedleClash.Facing(a, b, -2) && !NeedleClash.Facing(a, b, 0) &&
            !NeedleClash.Facing(a, b with { Right = true }, 2) && !NeedleClash.Facing(a, b with { Owner = 1 }, 2),
            "Only two different players striking towards each other can clash.");
        Require(clash.Touch(a, b, .03f) is { Precise: true, Streak: 1 } && clash.Touch(b, a, .04f) == null &&
            clash.Touch(a, b with { Blade = 23 }, .08f) == null, "One swing repeated the same contact.");
        var c = clash.Track(3, 33, false, .12f);
        Require(clash.Touch(a, c, .12f) is { Precise: false, Streak: 1 }, "Another pair inherited a streak or perfect timing.");
        for (var i = 2; i <= 7; i++) {
            var now = .3f * i;
            clash.BeginFrame(now - .1f);
            clash.BeginFrame(now);
            a = clash.Track(1, 11, true, now);
            b = clash.Track(2, 22, false, now);
            Require(clash.Touch(b, a, now)?.Streak == Math.Min(5, i), "Reused local collider or reversed pair lost its rhythm.");
        }
        clash.BeginFrame(4);
        a = clash.Track(1, 11, true, 4);
        b = clash.Track(2, 22, false, 4);
        Require(clash.Touch(a, b, 4) == null, "A held overlap replayed after expiry.");
        clash.BeginFrame(5);
        clash.BeginFrame(6);
        a = clash.Track(1, 11, true, 6);
        b = clash.Track(2, 22, false, 6);
        Require(clash.Touch(a, b, 6)?.Streak == 1, "Expired streak survived a gap.");
        clash.Clear();
        Require(clash.Touch(a, b, 6)?.Streak == 1, "Reset retained a previous clash.");
        Console.WriteLine("Needle clashes passed: facing, precision, single impact, pairs, reuse, streak and reset.");
    }

    private static void Require(bool valid, string message) {
        if (!valid) throw new InvalidOperationException(message);
    }
}
