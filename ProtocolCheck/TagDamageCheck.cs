using SSMP.Game.Client.Save;
using UnityEngine;

internal enum AttackTypes { Generic }

internal interface ITagDamageTakerOwner { }

internal sealed partial class HealthManager : ITagDamageTakerOwner {
    internal TagDamageTaker? tagDamageTaker;
}

internal sealed record DamageTag(string name, float StartDelay, float DelayPerHit, int TotalHitLimit = 1) {
    internal int NailElement => 1;
}

internal sealed class DamageTagInfo {
    internal int HitsLeft;
    internal double NextHitTime;
    internal int Stacked;
    internal bool RemoveAfterNextHit;
}

internal sealed class TagDamageTaker(HealthManager creature) {
    internal ITagDamageTakerOwner owner => creature;
    internal readonly Dictionary<DamageTag, DamageTagInfo> taggedDamage = new();
    internal int Began;

    internal static void Add(TagDamageTaker self, DamageTag tag, int ticks) {
        if (!self.taggedDamage.TryGetValue(tag, out var info)) {
            self.Began++;
            self.taggedDamage[tag] = info = new DamageTagInfo { NextHitTime = Time.timeAsDouble + tag.StartDelay };
        }

        info.HitsLeft = ticks > 0 ? Math.Max(info.HitsLeft, ticks) : tag.TotalHitLimit;
        if (info.RemoveAfterNextHit) throw new InvalidOperationException("Unexpected extra hit on refresh.");
        info.Stacked++;
    }
}

namespace SSMP.Game.Client.Save {
    internal partial class CoopHits {
        private sealed record Loss(HealthManager Struck, CoopHitUpdate? Told);
        private static Loss? _loss;
        internal readonly List<double> SentTicks = [];
        internal readonly List<bool> SentTags = [];

        private bool IsAnyMemberInRoom() => HasMembers;
        private void TellTagPut(HealthManager creature, DamageTag tag, int ticks, bool isNew) => SentTags.Add(isNew);

        private IHitResponder.HitResponse StrikeAgain(HealthManager creature, HitInstance hit, bool extra,
            Func<IHitResponder.HitResponse> deal, string tag) {
            SentTicks.Add(Time.timeAsDouble);
            return deal();
        }

        internal void Put(HealthManager target, DamageTag tag, int ticks, bool? own, bool blow) {
            var taker = target.tagDamageTaker ??= new TagDamageTaker(target);
            _showingTag = !blow && own == false;
            _loss = blow ? new Loss(target, own == false ? new CoopHitUpdate() : null) : null;
            try {
                PutTags(own == true && !blow, () => OnTagPut(TagDamageTaker.Add, taker, tag, ticks));
            } finally {
                _loss = null;
                _showingTag = false;
            }
        }

        internal void ReplayTick(HealthManager target, DamageTag tag) {
            _playingTick = true;
            try {
                OnTagTick((_, _) => target.hp--, tag, target);
            } finally {
                _playingTick = false;
            }
        }

        internal void Tick(HealthManager target, DamageTag tag) {
            if (target.tagDamageTaker is not { } taker) return;
            if (!taker.taggedDamage.TryGetValue(tag, out var info) || Time.timeAsDouble < info.NextHitTime) return;
            OnTagTick((_, _) => target.hp--, tag, target);
            info.NextHitTime = Time.timeAsDouble + tag.DelayPerHit;
            if (info.HitsLeft > 0 && --info.HitsLeft == 0) taker.taggedDamage.Remove(tag);
        }
    }
}

namespace ProtocolCheck {
    internal static class TagDamageCheck {
        internal static void Run() {
            var before = Time.timeAsDouble;
            var failures = new List<string>();
            try {
                var poison = new DamageTag("Poison", 1f, 1f);
                var zap = new DamageTag("Zap", 0.4f, 0.3f);
                var salt = new DamageTag("Salt", 0.8f, 1f);
                foreach (var (tag, other, local, offset, peerBlow, localBlow) in new[] {
                             (poison, 2, 1, 750, true, true), (poison, 2, 2, 750, true, true),
                             (zap, 1, 1, 300, true, true), (salt, 1, 1, 100, false, false),
                             (poison, 2, 1, 1250, false, false), (poison, 2, 0, 500, false, false),
                             (poison, 3, 2, 750, false, true), (poison, 2, 3, 750, true, false)
                         }) {
                    foreach (var first in new[] { true, false }) {
                        var alone = Play(tag, 0, local, offset, peerBlow, localBlow, first);
                        var shared = Play(tag, other, local, offset, peerBlow, localBlow, first);
                        if (alone != shared || alone.Count != (local > 0 ? local : tag.TotalHitLimit)) {
                            failures.Add($"{tag.name} {other}/{local} remoteFirst={first} expected {alone}, got {shared}");
                        }
                    }
                }

                ThreePlayers(poison, pendingRemoval: false);
                ThreePlayers(poison, pendingRemoval: true);
                RefreshAndRoom(poison);
            } finally {
                Time.timeAsDouble = before;
            }

            if (failures.Count != 0) throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
            Console.WriteLine("Tag damage passed: independent timers, native refresh, room effects and tick ownership.");
        }

        private static (int Count, string Times, int Hp, int Layers) Play(
            DamageTag tag, int other, int local, int offset, bool peerBlow, bool localBlow, bool remoteFirst
        ) {
            var hits = new CoopHits();
            var target = new HealthManager { hp = 100 };
            var layers = 0;
            var starts = 0;
            for (var ms = 0; ms <= 4000; ms += 10) {
                Time.timeAsDouble = ms / 1000d;
                if (other > 0 && ms == (remoteFirst ? 0 : offset)) {
                    if (target.tagDamageTaker?.taggedDamage.ContainsKey(tag) != true) starts++;
                    hits.Put(target, tag, other, false, peerBlow);
                }
                if (ms == (remoteFirst ? offset : 0)) {
                    if (target.tagDamageTaker?.taggedDamage.ContainsKey(tag) != true) starts++;
                    hits.Put(target, tag, local, true, localBlow);
                    layers = target.tagDamageTaker!.taggedDamage[tag].Stacked;
                }

                hits.Tick(target, tag);
            }

            if (target.tagDamageTaker!.Began != starts || !hits.SentTags.SequenceEqual(localBlow ? [] : new[] { true })) {
                throw new InvalidOperationException("Tag animation or announcement repeated.");
            }
            return (hits.SentTicks.Count, string.Join(",", hits.SentTicks), target.hp, layers);
        }

        private static void ThreePlayers(DamageTag poison, bool pendingRemoval) {
            var hits = new CoopHits();
            var target = new HealthManager { hp = 100 };
            Time.timeAsDouble = 0;
            hits.Put(target, poison, 3, false, false);
            Time.timeAsDouble = 0.5;
            hits.Put(target, poison, 2, false, true);
            target.tagDamageTaker!.taggedDamage[poison].RemoveAfterNextHit = pendingRemoval;
            Time.timeAsDouble = 1;
            hits.Put(target, poison, 1, true, true);
            hits.Tick(target, poison);
            hits.ReplayTick(target, poison);
            Time.timeAsDouble = 1.5;
            hits.Put(target, poison, 2, false, false);
            hits.ReplayTick(target, poison);
            Time.timeAsDouble = 2;
            hits.Tick(target, poison);
            if (!hits.SentTicks.SequenceEqual([2d]) || target.hp != 97 || hits.SentTags.Count != 0 ||
                target.tagDamageTaker!.taggedDamage.Count != 0 || target.tagDamageTaker.Began != 1) {
                throw new InvalidOperationException("Overlapping peer tags affected the local tick.");
            }
        }

        private static void RefreshAndRoom(DamageTag poison) {
            var hits = new CoopHits();
            var target = new HealthManager { hp = 100 };
            Time.timeAsDouble = 0;
            hits.Put(target, poison, 2, true, false);
            hits.ReplayTick(target, poison);
            if (hits.SentTicks.Count != 0 || target.hp != 99) throw new InvalidOperationException("Peer tick relayed.");
            Time.timeAsDouble = 0.75;
            hits.Put(target, poison, 1, true, false);
            var info = target.tagDamageTaker!.taggedDamage[poison];
            if (info.HitsLeft != 2 || info.NextHitTime != 1 || info.Stacked != 2 ||
                !hits.SentTags.SequenceEqual([true, false])) throw new InvalidOperationException("Local refresh reset.");

            hits.Put(target, poison, 1, null, false);
            Time.timeAsDouble = 1;
            hits.Tick(target, poison);
            if (hits.SentTicks.Count != 0 || target.hp != 98) throw new InvalidOperationException("Room tick relayed.");
        }
    }
}
