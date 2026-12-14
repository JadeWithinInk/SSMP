extern alias production;

using production::SSMP.Game.Client.Save;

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
        Console.WriteLine("Co-op bounce and duet passed: hit priority, landing and partner range.");
    }
}
