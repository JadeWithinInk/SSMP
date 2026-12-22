using SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class CreatureHitstopCheck {
    internal static void Run() {
        StitchSourceCheck.Run();
        var halfClash = CreatureHitstopTiming.LostMilliseconds(.005f, .125f, .05f, 0f);
        if (Math.Abs(halfClash - 152.5) > .5) {
            throw new InvalidOperationException("Half-length needle clash includes the time lost in both ramps.");
        }

        if (CreatureHitstopTiming.LostMilliseconds(0f, .25f, 0f, .5f) != 125 ||
            CreatureHitstopTiming.LostMilliseconds(0f, .25f, 0f, 1f) != 0 ||
            CreatureHitstopTiming.LostMilliseconds(0f, float.NaN, 0f, 0f) != 0 ||
            CreatureHitstopTiming.LostMilliseconds(0f, 10f, 0f, 0f) != 500 ||
            CreatureHitstopTiming.IsValid(501) || CreatureHitstopTiming.IsValid(0)) {
            throw new InvalidOperationException("Creature hitstop must use bounded time actually lost.");
        }

        if (Math.Abs(CreatureHitstopTiming.Remaining(150, .05f, .1f, .15f) - .1f) > .001f ||
            CreatureHitstopTiming.Remaining(150, .16f, .1f, .26f) != 0f ||
            CreatureHitstopTiming.Remaining(150, float.NaN, .1f, .1f) != 0f ||
            CreatureHitstopTiming.Remaining(150, .04f, .4f, .02f) != 0f) {
            throw new InvalidOperationException("Late, unsynchronized or different attacks must not hold a creature.");
        }

        Console.WriteLine("Creature hitstop timing checks passed.");
    }
}
