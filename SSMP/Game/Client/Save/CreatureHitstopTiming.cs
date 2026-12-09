namespace SSMP.Game.Client.Save;

internal static class CreatureHitstopTiming {
    private const int MaxMilliseconds = 500;

    internal static int LostMilliseconds(float rampDown, float hold, float rampUp, float speed) {
        var lost = ((rampDown + rampUp) * 0.5f + hold) * (1f - speed);
        if (float.IsNaN(lost) || float.IsInfinity(lost) || lost <= 0f) {
            return 0;
        }

        return (int) System.Math.Round(System.Math.Min(lost * 1000f, MaxMilliseconds));
    }

    internal static float Remaining(int milliseconds, float age, float phaseAge, float localPhaseAge) {
        if (!IsValid(milliseconds) || !(age >= -0.025f && age < milliseconds / 1000f) ||
            !(phaseAge >= 0f && localPhaseAge >= 0f && System.Math.Abs(phaseAge + age - localPhaseAge) <= 0.065f)) {
            return 0f;
        }

        return milliseconds / 1000f - System.Math.Max(age, 0f);
    }

    internal static bool IsValid(int ms) => ms > 0 && ms <= MaxMilliseconds;
}
