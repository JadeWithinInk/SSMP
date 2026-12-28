using Newtonsoft.Json.Linq;
using SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class RematchScoresCheck {
    public static void Run() {
        var root = Directory.CreateTempSubdirectory("ssmp-rematch-");
        try {
            var adventure = Path.Combine(root.FullName, "user1.dat");
            File.WriteAllText(adventure, "original adventure");
            var directory = Path.Combine(root.FullName, "scores");
            var plan = new RematchPlan(RematchMode.Single, ["lace"], 10, 10);
            string[] team = ["private-host", "private-guest"];
            long Record(long elapsed, bool won) => RematchScores.Record(directory, plan, team, elapsed, won);

            Expect(Record(500, false) == 0, "Defeat created a winning time.");
            Expect(Record(2500, true) == 2500, "First victory was lost.");
            Expect(RematchScores.Record(directory, plan, Enumerable.Reverse(team), 3100, true) == 2500,
                "Roster order or a slower victory replaced the best time.");
            Expect(Record(1893, true) == 1893 && Record(430, false) == 1893, "A defeat erased a faster victory.");
            var file = Directory.GetFiles(directory).Single();
            var contents = File.ReadAllText(file);
            var score = JObject.Parse(contents);
            Expect((bool?) score["won"] == false && (long?) score["elapsedMs"] == 430 && (long?) score["bestMs"] == 1893,
                "The latest result was not stored separately from the winning time.");
            Expect(!team.Any(key => file.Contains(key) || contents.Contains(key)), "Score exposed a player key.");

            void Independent(RematchPlan other, string[] members) {
                Expect(RematchScores.Record(directory, other, members, 5000, false) == 0,
                    "Different challenges shared a best time.");
                Expect(RematchScores.Record(directory, other, members, 4500, true) == 4500,
                    "Failed to record a separate challenge.");
            }
            Independent(plan with { Bosses = ["phantom"] }, team);
            Independent(plan with { Health = 15 }, team);
            Independent(plan with { Damage = 15 }, team);
            Independent(plan, ["private-host", "private-third"]);
            Independent(plan, ["a|b", "c"]);
            Independent(plan, ["a", "b|c"]);
            var series = new RematchPlan(RematchMode.Series, ["lace", "phantom"], 10, 10);
            Independent(series, team);
            Independent(series with { Bosses = ["phantom", "lace"] }, team);
            Independent(series with { Mode = RematchMode.Rush }, team);
            Expect(Directory.GetFiles(directory).Length == 10, "Score files collided or temporary files leaked.");
            Expect(Record(7000, true) == 1893, "Another challenge changed the original best.");

            Reject(() => RematchScores.Record(directory, plan, ["player", "player"], 10, true));
            Reject(() => RematchScores.Record(directory, plan, ["player", ""], 10, true));
            Reject(() => Record(0, true));
            Reject(() => RematchScores.Record(directory, plan with { Health = 0 }, team, 1, true));
            var valid = File.ReadAllText(file);
            foreach (var damaged in new[] { "{", "{}", valid.Replace("1893", "1892") }) {
                File.WriteAllText(file, damaged);
                Reject(() => Record(20, true));
                Expect(File.ReadAllText(file) == damaged, "A damaged score file was overwritten.");
            }
            Expect(File.ReadAllText(adventure) == "original adventure", "Recording a challenge changed the adventure save.");
            Console.WriteLine("Rematch scores passed: team, route, mode, difficulty, personal data and damaged records.");
        } finally {
            root.Delete(true);
        }
    }

    private static void Reject(Action record) {
        try {
            record();
            throw new Exception("An invalid challenge result was accepted.");
        } catch (InvalidDataException) { }
    }

    private static void Expect(bool condition, string message) {
        if (!condition) {
            throw new Exception(message);
        }
    }
}
