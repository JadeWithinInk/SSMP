using System;

namespace SSMP.Fsm;

internal static class PositionCorrection {
    internal static float Remaining(float dt, float correctionTime) =>
        dt <= 0f ? 1f : MathF.Exp(-2f * dt / correctionTime);
}
