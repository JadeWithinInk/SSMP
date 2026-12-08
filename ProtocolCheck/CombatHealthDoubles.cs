internal sealed class HealthManager {
    internal int hp;
    internal bool hasStarted;
    internal string name => "test creature";
    internal UnityEngine.GameObject gameObject { get; } = new();
}

namespace UnityEngine {
    internal static class Mathf {
        internal static int Max(int a, int b) => Math.Max(a, b);
    }
}

namespace SSMP.Game.Client.Entity {
    internal static class OwnThreads {
        internal static void TookHealth(UnityEngine.GameObject creature) { }
    }
}
