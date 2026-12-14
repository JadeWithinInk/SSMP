extern alias production;

using production::SSMP.Game.Client.Save;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;

namespace ProtocolCheck;

internal static class CocoonCrawlCheck {
    public static void Run() {
        var crawl = new CocoonCrawl();
        Require(crawl.Next(0, 0f) == 0f, "No input moved the cocoon.");
        var blocked = crawl.Next(1, 0f);
        Require(blocked > 0f && crawl.Offset == 0f && crawl.Sequence == 0, "An unchecked step moved the cocoon.");
        Require(crawl.Next(1, .01f) == 0f, "A blocked step was retried every frame.");
        for (var i = 1; i <= 40; i++) {
            var destination = crawl.Next(1, i);
            Require(crawl.Accept((ulong) i, destination, CocoonCrawl.Step, i), "A valid crawl was refused.");
        }
        Require(crawl.Next(1, 41f) == 5f && crawl.Offset == 5f, "The cocoon escaped its room limit.");
        Require(crawl.Next(-1, 42f) < crawl.Offset, "Could not move back from the limit.");
        Require(!crawl.Accept(40, 0f, CocoonCrawl.Shake, 42f) &&
            !crawl.Accept(39, 0f, CocoonCrawl.Step, 42f), "Repeated or late packets moved a cocoon backwards.");
        foreach (var invalid in new[] { float.NaN, float.NegativeInfinity, float.PositiveInfinity, 5.1f, -5.1f }) {
            Require(!crawl.Accept(41, invalid, CocoonCrawl.Step, 42f), "Bad offset accepted.");
        }
        Require(!crawl.Accept(41, 0f, 4, 42f) && crawl.Sequence == 40 && crawl.Offset == 5f, "Bad pose accepted.");
        Require(crawl.Accept(42, 4.75f, CocoonCrawl.Hop, 43f), "A missed packet prevented position recovery.");
        var packet = new Packet();
        crawl.Snapshot(123, "Hall").Copy().WriteData(packet);
        var message = new CoopSaveUpdate(new Packet(packet.ToArray()));
        var peer = new CocoonCrawl();
        Require(!peer.Receive(message, 124, "Hall", 45f) && !peer.Receive(message, 123, "Gate", 45f) &&
            peer.Receive(message, 123, "Hall", 45f) && !peer.Receive(message, 123, "Hall", 45f) &&
            peer.Offset == crawl.Offset && peer.Sequence == crawl.Sequence &&
            peer.Pose(45.16f, true, out _, out var hop) && hop > .19f,
            "Motion was replayed, applied to the wrong rescue, or lost in transit.");
        message.Sequence++;
        message.Values.Add(1f);
        Require(!peer.Receive(message, 123, "Hall", 45f), "A malformed update was treated as motion.");
        Require(!crawl.CanGesture(43.1f) && crawl.Next(-1, 43.1f) == 4.75f, "Hop did not hold the current position.");
        Require(crawl.Pose(43.16f, true, out var angle, out var height) && height > .19f && angle == 0f,
            "Hop did not peak.");
        Require(crawl.Pose(43.4f, true, out angle, out height) && height == 0f && angle == 0f,
            "Hop did not settle.");
        Require(crawl.CanGesture(44f) && crawl.Accept(43, 4.75f, CocoonCrawl.Shake, 44f) &&
            crawl.Pose(44.03f, true, out angle, out height) && Math.Abs(angle) > 5f && height == 0f,
            "Attack did not rock the cocoon.");
        Require(crawl.Pose(44.04f, false, out angle, out height) && angle == 0f && height == 0f &&
            !crawl.Pose(44.05f, true, out _, out _), "A cancelled gesture was left active.");
        crawl.Anchor(192f, 6.70f, 7.5f);
        Require(crawl.At(0f, 0f) == (196.75f, 6.70f, 7.5f) && crawl.At(5f, .2f) == (196.75f, 6.70f + .2f, 12.5f),
            "Crawling or hopping discarded the native height or tilt.");
        crawl.Anchor(196.75f, 6.9f, 12.5f);
        Require(crawl.At(0f, 0f) == (196.75f, 6.70f, 7.5f), "Animated offsets drifted into the resting pose.");
        crawl.Spawn();
        crawl.Anchor(196.75f, 6.5f, 2f);
        Require(crawl.At(0f, 0f) == (196.75f, 6.5f, 2f), "Re-entering applied the crawl twice or reused an old pose.");
        Console.WriteLine("Rescue cocoon crawl passed.");
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
