using UnityEngine;

namespace SSMP.Game.Client {
    internal partial class GamePatcher {
        internal static GameObject? Target { get; set; }
        private static GameObject? _woundedNow => null;
        private static GameObject GetEnemyTargetOwner(GameObject creature) => creature;

        private static void AnswerAtStriker(GameObject owner, GameObject striker, Action play) {
            Target = striker;
            play();
        }

        private static void LogRejectedWoundTarget(GameObject owner, GameObject striker) { }
    }
}

internal sealed class HeroController(GameObject hero) {
    public PlayMakerFSM? silkSpecialFSM { get; set; }
    public static HeroController? instance { get; set; }
    public static HeroController? SilentInstance => instance;
    public GameObject gameObject => hero;
    public Transform transform => hero.transform;
    public GlobalEnums.HeroTransitionState transitionState => default;
}

namespace GlobalEnums {
    internal enum HeroTransitionState { IDLE, EXITING_SCENE }
}

namespace UnityEngine {
    internal sealed partial class GameObject {
        internal string? TestName { get; init; }
        public string name => TestName ?? throw new NotSupportedException();
        private Transform? _transform;
        public Transform transform => _transform ??= new Transform(this);
        public bool activeInHierarchy => true;
        public T[] GetComponents<T>() => [];
        public T? GetComponent<T>() where T : class => typeof(T) == typeof(PlayMakerFSM) ? Machines.FirstOrDefault() as T
            : typeof(T) == typeof(HealthManager) ? Health as T : throw new NotSupportedException();
        public bool CompareTag(string tag) => throw new NotSupportedException();
    }

    internal sealed class Transform(GameObject owner) {
        public Vector3 localScale { get; set; } = new(1f, 1f, 1f);
        public Vector3 position => throw new NotSupportedException();
        public Transform? parent { get; set; }
        public bool IsChildOf(Transform ancestor) {
            for (Transform? at = this; at != null; at = at.parent) {
                if (at == ancestor) {
                    return true;
                }
            }
            return false;
        }
        public GameObject gameObject => owner;
        internal bool TryGetComponent<T>(out T result) where T : class => owner.TryGetComponent(out result);
    }

    internal struct Vector3 {
        public float x, y, z;
        public Vector3(float x, float y, float z) => (this.x, this.y, this.z) = (x, y, z);
        public static Vector3 zero => default;
        public float sqrMagnitude => throw new NotSupportedException();
        public static Vector3 operator -(Vector3 left, Vector3 right) => throw new NotSupportedException();
    }

    internal sealed partial class Collider2D;
}
