using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using InControl;
using MonoMod.RuntimeDetour;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Ui.Chat;

internal static class ChatHeldKeys {

    private const float HeldFrom = 0.25f;

    private const float LetGoBelow = 0.2f;

    private const float PressedAgainAt = 0.5f;

    private sealed class Held {

        public float Value;

        public bool LetGo;
    }

    private sealed class SameBinding : IEqualityComparer<BindingSource> {
        public bool Equals(BindingSource? x, BindingSource? y) => ReferenceEquals(x, y);

        public int GetHashCode(BindingSource obj) => RuntimeHelpers.GetHashCode(obj);
    }

    private static readonly Dictionary<BindingSource, Held> HeldKeys = new(new SameBinding());

    private static readonly Dictionary<PlayerAction, PlayerAction> Opposites = new();

    private static readonly List<BindingSource> HandedBack = [];

    private static readonly List<Hook> Hooks = [];

    private static bool _registered;

    private static bool _open;
    private static int _closedFrame = -1;
    private static readonly HashSet<PlayerAction> Gameplay = new();

    internal static void Register(Func<bool> connected) {
        if (_registered) {
            return;
        }

        _registered = true;
        foreach (var name in new[] { "CutsceneInput", "StagCutsceneInput" }) {
            var method = typeof(InputHandler).GetMethod(name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (method?.ReturnType != typeof(void)) continue;
            Hooks.Add(new Hook(method, (Action<Action<InputHandler>, InputHandler>) ((orig, self) => {
                if (!_open && Time.frameCount != _closedFrame && !(connected() &&
                    (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) ||
                     Input.GetKeyDown(KeyCode.Slash)))) {
                    orig(self);
                }
            })));
        }

        Add<KeyBindingSource, bool>(
            "GetState",
            (orig, self, device) => Read(self, orig(self, device) ? 1f : 0f, true) > 0f
        );
        Add<MouseBindingSource, float>("GetValue", (orig, self, device) => Read(self, orig(self, device), true));
        Add<DeviceBindingSource, float>("GetValue", (orig, self, device) => Read(self, orig(self, device), false));
        Add<DeviceBindingSource, bool>(
            "GetState",
            (orig, self, device) => Read(self, orig(self, device) ? 1f : 0f, false) > 0f
        );
        Add<UnknownDeviceBindingSource, float>(
            "GetValue",
            (orig, self, device) => Read(self, orig(self, device), false)
        );
    }

    private static void Add<TBinding, TResult>(
        string methodName,
        Func<Func<TBinding, InputDevice, TResult>, TBinding, InputDevice, TResult> hook
    ) where TBinding : BindingSource {
        try {
            var method = typeof(TBinding).GetMethod(methodName, [typeof(InputDevice)]);
            if (method == null) {
                Logger.Warn($"Could not find {typeof(TBinding).Name}.{methodName} for the chat's held keys");
                return;
            }

            Hooks.Add(new Hook(method, hook));
        } catch (Exception e) {
            Logger.Error(
                $"Could not hook {typeof(TBinding).Name}.{methodName}, so its keys may not do what they should " +
                $"while the chat is open:\n{e}"
            );
        }
    }

    internal static void Open(HeroActions actions) {
        HeldKeys.Clear();
        Opposites.Clear();

        AddOpposites(actions.Left, actions.Right);
        AddOpposites(actions.Up, actions.Down);
        AddOpposites(actions.RsLeft, actions.RsRight);
        AddOpposites(actions.RsUp, actions.RsDown);

        PlayerAction[] gameActions = [
            actions.Left, actions.Right, actions.Up, actions.Down,
            actions.RsLeft, actions.RsRight, actions.RsUp, actions.RsDown,
            actions.Jump, actions.Evade, actions.Dash, actions.SuperDash, actions.DreamNail, actions.Attack,
            actions.Cast, actions.QuickMap, actions.QuickCast, actions.Taunt
        ];

        foreach (var action in gameActions) {
            if (action == null) {
                continue;
            }

            Gameplay.Add(action);
            foreach (var binding in action.UnfilteredBindings) {
                var value = binding.GetValue(action.Device);
                if (value < HeldFrom) {
                    continue;
                }

                HeldKeys[binding] = new Held { Value = value };

            }
        }

        _open = true;
    }

    internal static void Close() {
        _open = false;
        _closedFrame = Time.frameCount;
        Gameplay.Clear();
        HeldKeys.Clear();
        Opposites.Clear();
    }

    private static void AddOpposites(PlayerAction? one, PlayerAction? other) {
        if (one == null || other == null) {
            return;
        }

        Opposites[one] = other;
        Opposites[other] = one;
    }

    private static float Read(BindingSource binding, float hand, bool typedWith) {
        if (!_open) {
            return hand;
        }

        if (binding.BoundTo == null || !Gameplay.Contains(binding.BoundTo)) return 0f;
        if (HeldKeys.TryGetValue(binding, out var held)) {

            if (typedWith) {
                return held.Value;
            }

            if (hand < LetGoBelow) {
                held.LetGo = true;
            } else if (held.LetGo && hand >= PressedAgainAt) {

                HeldKeys.Remove(binding);
                return ReadLoose(binding, hand, false);
            }

            return Mathf.Max(hand, held.Value);
        }

        return ReadLoose(binding, hand, typedWith);
    }

    private static float ReadLoose(BindingSource binding, float hand, bool typedWith) {
        if (typedWith) {
            return 0f;
        }

        if (hand >= PressedAgainAt && HeldKeys.Count > 0 && binding.BoundTo is { } action &&
            Opposites.TryGetValue(action, out var opposite)) {
            HandBack(opposite);
        }

        return hand;
    }

    private static void HandBack(PlayerAction action) {
        foreach (var binding in HeldKeys.Keys) {
            if (binding.BoundTo == action) {
                HandedBack.Add(binding);
            }
        }

        foreach (var binding in HandedBack) {
            HeldKeys.Remove(binding);
        }

        HandedBack.Clear();
    }
}
