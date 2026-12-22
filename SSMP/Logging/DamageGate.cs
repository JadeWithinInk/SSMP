using System;
using System.Reflection;

namespace SSMP.Logging;

internal sealed class DamageGate(string source) {
    private static Func<DamageHero, bool>? _allowed = Bind<DamageHero>();
    internal readonly string Source = source;
    private bool _open;

    internal static Func<T, bool>? Bind<T>() {
        try {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var getter = typeof(T).GetMethod("get_CanCauseDamage", flags, null, Type.EmptyTypes, null);
            if (getter?.ReturnType == typeof(bool)) {
                return (Func<T, bool>) getter.CreateDelegate(typeof(Func<T, bool>));
            }
            Logger.Warn("[Combat survey] CanCauseDamage unavailable. Skipping damage gate samples.");
        } catch (Exception e) {
            Logger.Warn($"[Combat survey] Cannot bind damage gate: {e.Message}");
        }
        return null;
    }

    internal bool Opened(DamageHero attack, bool on) {
        var previous = _open;
        _open = false;
        if (!on || _allowed == null || attack.damageDealt <= 0 || attack.collider == null) return false;
        try {
            _open = _allowed(attack);
            return _open && !previous;
        } catch (Exception e) {
            _allowed = null;
            Logger.Warn($"[Combat survey] Stopped reading damage gates: {e.Message}");
            return false;
        }
    }
}
