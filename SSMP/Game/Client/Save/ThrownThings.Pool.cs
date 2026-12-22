using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal static partial class ThrownThings {
    /// <summary>
    /// The names that the next things coming out of the pool are given, or null.
    /// </summary>
    private static Pending? _pending;

    internal readonly struct PoolScope : IDisposable {
        private readonly Pending? _outer;

        internal PoolScope(GameObject prefab) {
            _outer = _pending;
            if (_outer != null && _outer.Prefab != prefab) _pending = null;
        }

        public void Dispose() => _pending = _outer;
    }

    internal readonly struct ThrowSource(uint name, int roller, uint counts, Dictionary<int, int> throws) {
        internal readonly uint Name = name;
        internal readonly int Roller = roller;
        internal readonly uint Counts = counts;

        internal int NextIndex() {
            throws.TryGetValue(Roller, out var times);
            throws[Roller] = times + 1;
            return times;
        }

        internal string NextKey() =>
            "o." + Name.ToString("x8", CultureInfo.InvariantCulture) + "." +
            Roller.ToString("x8", CultureInfo.InvariantCulture) + "." +
            Counts.ToString("x8", CultureInfo.InvariantCulture) + "." +
            NextIndex().ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Has what an action of a creature that every game runs by itself throws as it starts named alike in every game,
    /// each game naming its own throw, with no word between them (see SharedDice.NextOwnThrowKey): a player that one
    /// of them hurts or strikes is told to the others by the name.
    /// </summary>
    /// <param name="source">The source of the throw.</param>
    /// <param name="prefab">What it throws.</param>
    /// <param name="target">The player the creature goes after.</param>
    /// <returns>What stops the naming once the thing is out.</returns>
    public static IDisposable ExpectOwnThrow(ThrowSource source, GameObject prefab, GameObject? target) {
        var named = false;
        return Begin(new Pending(prefab, target, () => {
            if (named) {
                return null;
            }

            named = true;
            return $"{source.NextKey()}/{prefab.name}";
        }));
    }

    /// <summary>
    /// Has what a machine of the room throws in a round of the scene host's named after the round, which every game
    /// does alike: the fireballs of a room lantern. It goes after no one in particular until the scene host's game
    /// picks a player for it (CoopHits.Chasers).
    /// </summary>
    /// <param name="round">The round.</param>
    /// <param name="prefab">What it throws.</param>
    /// <returns>What stops the naming once the throw is over.</returns>
    public static IDisposable ExpectRoundThrow(RoundThrows round, GameObject prefab) {
        return Begin(new Pending(prefab, null, () => round.NextKey(prefab.name)));
    }

    /// <summary>
    /// Has the next thing of a prefab that comes out of the pool named with the next name of a run.
    /// </summary>
    /// <param name="series">The names of the run.</param>
    /// <param name="prefab">What the run throws.</param>
    /// <returns>What stops the naming once the thing is out.</returns>
    public static IDisposable ExpectSeries(Series series, GameObject prefab) {
        return Begin(new Pending(prefab, series.Target, series.NextKey));
    }

    private static string? TakeName(GameObject instance, out GameObject? target) {
        target = _pending?.Target;
        return _pending is { } pending && pending.Matches(instance) ? pending.NextKey() : null;
    }

    /// <summary>
    /// Has names wait for the next things that come out of the pool, until what is returned is disposed of.
    /// </summary>
    private static IDisposable Begin(Pending pending) {
        var last = _pending;
        _pending = pending;
        return new Ending(() => _pending = last);
    }

    /// <summary>
    /// The names of what an action of a creature throws on a clock in a run of its state: a spray of spit, a cloud of
    /// bubbles, bombs along a charge. Each game names the things in the order the action throws them, which the dice
    /// that the games share for the run keep the same (see <see cref="TimedThrows"/>).
    /// </summary>
    /// <param name="name">The name of the run, the same in every game.</param>
    /// <param name="target">The player here that the things go after, or null for no one.</param>
    public sealed class Series(string name, GameObject? target) {
        public readonly GameObject? Target = target;

        /// <summary>
        /// How many things the run named so far.
        /// </summary>
        private int _count;

        /// <summary>
        /// The name of the next thing the run throws.
        /// </summary>
        public string NextKey() {
            return name + "." + (_count++).ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// The names of what a machine of the room throws in one round of the scene host's (see
    /// <see cref="ExpectRoundThrow"/>): the number of the host's word for the round, then what it is and how many of
    /// those it threw before in the round. With no '|' in them, which starts the path of a part (see
    /// <see cref="Find"/>).
    /// </summary>
    /// <param name="sequence">The number of the scene host's word for the round.</param>
    public sealed class RoundThrows(ulong sequence) {
        private readonly string _keyStart = "m." + sequence.ToString("x", CultureInfo.InvariantCulture);

        /// <summary>
        /// How many of each kind of thing it threw in the round, by name.
        /// </summary>
        private readonly Dictionary<string, int> _thrown = new();

        /// <summary>
        /// The name of the next thing of a kind that the machine throws in the round.
        /// </summary>
        public string NextKey(string prefabName) {
            _thrown.TryGetValue(prefabName, out var times);
            _thrown[prefabName] = times + 1;
            return $"{_keyStart}/{prefabName}#{times}";
        }
    }

    /// <summary>
    /// Names that wait for the things of one prefab that come out of the pool next.
    /// </summary>
    private sealed class Pending(GameObject prefab, GameObject? target, Func<string?> nextKey) {
        internal readonly GameObject Prefab = prefab;
        private readonly string _prefabName = prefab.name;
        public readonly GameObject? Target = target;

        /// <summary>
        /// Whether a thing coming out of the pool is one of the prefab, rather than something else that comes out of it
        /// meanwhile. The pool makes its things as copies of the prefab, named after it.
        /// </summary>
        public bool Matches(GameObject gameObject) {
            var name = gameObject.name;
            return name == _prefabName || name.StartsWith(_prefabName + "(Clone)", StringComparison.Ordinal);
        }

        /// <summary>
        /// The next name, or null if there are no more.
        /// </summary>
        public string? NextKey() {
            return nextKey();
        }
    }

    /// <summary>
    /// Does something once it is disposed of.
    /// </summary>
    private sealed class Ending(Action end) : IDisposable {
        private Action? _end = end;

        public void Dispose() {
            _end?.Invoke();
            _end = null;
        }
    }
}
