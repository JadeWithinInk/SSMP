extern alias production;

using System.Numerics;
using production::SSMP.Game.Client.Save;
using production::SSMP.Ui;

namespace ProtocolCheck;

internal static class RescueViewCheck {
    public static void Run() {
        var watch = new RescueWatch();
        List<ushort> team = [2, 6, 8];
        watch.Update(team, true, true, 0);
        Require(watch.Target == null, "Jump held when downed started watching.");
        watch.Update(team, true, false, 0);
        watch.Update(team, true, true, 0);
        watch.Update(team, true, true, 0);
        Require(watch.Target == 2, "Holding jump toggled more than once.");
        var home = new Vector3(0, -.58f, -1);
        var far = watch.FollowVignette(home, new Vector2(80, 30));
        Require(far == home + new Vector3(80, 30, 0),
            "The vignette stayed at the cocoon while the camera watched a distant teammate.");
        Require(watch.FollowVignette(far, new Vector2(80, 30)) == far, "The vignette drifted while watching.");
        watch.Update(team, true, false, -1);
        Require(watch.Target == 8, "Switching left did not wrap.");
        Require(watch.FollowVignette(far, new Vector2(-60, -20)) == home + new Vector3(-60, -20, 0),
            "The vignette kept the previous teammate's offset.");
        watch.Update(team, true, false, 1);
        Require(watch.Target == 2, "Switching right did not wrap.");
        watch.Update([6, 8], true, false, 0);
        Require(watch.Target == 6, "A downed teammate stayed selected.");
        watch.Update([6, 8], false, true, 1);
        watch.Update([6, 8], true, true, 0);
        Require(watch.Target == 6, "Paused or command input switched view.");
        watch.Update([8], true, false, 0);
        Require(watch.Target == 8, "A disconnect did not select the only survivor.");
        watch.Update([8], true, true, 0);
        Require(watch.Target == null, "Jump did not return to the cocoon.");
        Require(watch.ReleaseVignette() == home, "Returning left the vignette away from the cocoon.");
        Require(watch.ReleaseVignette() == null, "Releasing twice restored a stale vignette position.");
        watch.Update([8], true, false, 0);
        watch.Update([8], true, true, 0);
        watch.Update([], true, false, 0);
        watch.Update([8], true, false, 0);
        Require(watch.Target == null, "Watching resumed after all targets left.");
        watch.Update([8], true, true, 0);
        watch.FollowVignette(Vector3.One, new Vector2(40, 10));
        watch.Reset();
        Require(watch.ReleaseVignette() == Vector3.One, "Reset lost the new vignette's original position.");
        watch.Update([8], true, true, 0);
        Require(watch.Target == null, "Reading another save carried the watch target over.");

        var layout = new RescueGuideLayout();
        foreach (var frame in new Vector2[] { new(1280f, 720f), new(1920f, 1080f), new(2560f, 1080f) }) {
            foreach (var point in new Vector2[] { new(3000, 0), new(-3000, 0), new(0, -3000), new(0, 3000),
                         new(-3000, 1800), new(3000, -1800), new(0, 0), new(605, 350) }) {
                layout.Clear();
                var outside = point.Length() > 1000;
                List<Vector2> labels = [];
                for (var i = 0; i < 3; i++) {
                    Require(layout.TryPlace(frame, point, outside, out var label, out var needle),
                        $"Guide {i} lost near {point} on {frame}.");
                    Require(Math.Abs(label.X) + RescueGuideLayout.LabelWidth / 2 <= frame.X / 2 &&
                            Math.Abs(label.Y) + 19 <= frame.Y / 2, "Guide went beyond the edge.");
                    Require(!outside || Vector2.Dot(needle, point) > 0, "Needle points away from the cocoon.");
                    foreach (var other in labels) {
                        Require(Math.Abs(label.Y - other.Y) >= 38 ||
                                Math.Abs(label.X - other.X) >= RescueGuideLayout.LabelWidth,
                            "Simultaneous rescues hid each other's progress.");
                    }
                    labels.Add(label);
                }
            }
        }
        Require(!layout.TryPlace(Vector2.Zero, Vector2.One, true, out _, out _) &&
                !layout.TryPlace(new Vector2(1920, 1080), new Vector2(float.NaN, 0), false, out _, out _),
            "An invalid target or canvas produced a guide.");
        Console.WriteLine("Rescue view passed: opt-in, switch, loss, reset, vignette tracking and return, simultaneous cocoon guides.");
    }

    private static void Require(bool ok, string reason) {
        if (!ok) throw new InvalidOperationException(reason);
    }
}
