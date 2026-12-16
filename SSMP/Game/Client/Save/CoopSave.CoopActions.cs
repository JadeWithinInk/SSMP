using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using GlobalEnums;
using SSMP.Game.Settings;
using SSMP.Ui;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    internal Func<ServerSettings> ActionSettings { private get; set; } = null!;
    private readonly CoopActionHud _actionHud = new();
    private readonly Dictionary<ushort, GameObject> _bouncePartners = [];
    private ulong _actionCheck;
    private uint _actionRoom;
    private string _aidToken = "";
    private BraceInput _braceInput;
    private BraceStance _stance;
    private bool Bracing => _stance != BraceStance.None;
    private bool _actionError;
    private float _safeSince;
    private float _nearHintUntil;

    private bool InActionSession => _netClient.IsConnected && _sessionSlot > 0 && _checkKey != 0 &&
        _checkedMembers.Count != 0 && !_netClient.UpdateManager.RestoringQuickWorld &&
        global::GameManager.SilentInstance is { IsInSceneTransition: false } game &&
        game.profileID == _sessionSlot && IsInGame();

    private bool PlayingActions(HeroController hero) => _rescue == null && !_held && hero.isActiveAndEnabled &&
        !hero.cState.dead && !hero.cState.hazardDeath && !hero.cState.hazardRespawning && !hero.cState.transitioning &&
        global::GameManager.instance is {
            GameState: GameState.PLAYING, isPaused: false,
            playerData: { health: > 0, isInventoryOpen: false, atBench: false }
        } &&
        GameCameras.SilentInstance is { IsInCinematic: false } && UIManager.instance?.uiState == UIState.PLAYING &&
        EncounterDps.Paused?.Invoke() != true;

    private static bool CoopInput(HeroController hero) => hero.acceptingInput && !hero.controlReqlinquished &&
        Application.isFocused && !CoopMessageBox.IsOpen && !UiManager.EnteringCommand && InputHandler.Instance != null;

    private bool ActionPeer(ushort id, out GameObject body) {
        body = null!;
        if (!SharesVitals(id) || !_playerData.TryGetValue(id, out var player) || !player.IsInLocalScene ||
            player.Room != SceneUtil.GetCurrentSceneName() || player.PlayerObject == null ||
            !player.PlayerObject.activeInHierarchy || TryRescueProgress(id, out _, out _)) return false;
        body = player.PlayerObject;
        return true;
    }

    private bool AidCandidate(ushort id, HeroController hero, out Vector2 offset) {
        offset = default;
        if (!ActionPeer(id, out var body) || !_vitals.TryGetValue(id, out var sample) ||
            sample.AidToken.Length == 0 ||
            sample.Read(_playerData[id].LastRoomOrder, Time.unscaledTime) is not { } stats ||
            AidReceipt.Recovery(stats.Health, stats.MaxHealth) == 0) return false;
        offset = body.transform.position - hero.transform.position;
        return offset.sqrMagnitude <= CoopTarget.Reach * CoopTarget.Reach;
    }

    private ushort? FindAidTarget(HeroController hero) {
        var choice = new CoopTarget();
        foreach (var id in _checkedMembers) {
            if (AidCandidate(id, hero, out var delta)) choice.Consider(id, delta.x, delta.y, hero.cState.facingRight);
        }
        return choice.Id;
    }

    private void SetBracing(BraceStance stance) {
        if (_stance == stance) return;
        if (stance == BraceStance.None) _braceToken = "";
        else if (!Bracing) _braceToken = Guid.NewGuid().ToString("N");
        _stance = stance;
        _vitalsRefresh = _vitalsNext = 0f;
    }

    private void ResetCoopActions(bool endSession = false) {
        StopTether();
        _tetherView.Clear();
        ClearObservedTethers();
        ClearObservedCarries();
        ClearNeedleClash();
        StopCrossSilk("session reset");
        ClearSeenSilk();
        ResetSilkTraps();
        ReleaseCarry();
        _declinedDart = null;
        ClearGuards(true);
        ClearPerfectParries();
        ClearSilkCombos();
        _carryReady = false;
        _grabbableAfter = 0f;
        _blockedUntil = 0f;
        InvalidateAid(endSession);
        _actionCheck = 0;
        _safeSince = 0f;
        if (_nearHintUntil > 0f) _nearHintUntil = -1f;
        _aidToken = "";
        _braceInput = default;
        SetBracing(BraceStance.None);
        _bouncePartners.Clear();
        ClearCoopBounce();
        NeedolinDuet.Clear();
        _actionHud.Hide();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool CoopHeld() => _modSettings.Keybinds.CoopAction.IsPressed;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool CoopPressed() => _modSettings.Keybinds.CoopAction.WasPressed;

    private void TickCoopActions() {
        try {
            if (!InActionSession) {
                if (_actionCheck != 0) ResetCoopActions();
                return;
            }
            if (_actionCheck != _checkKey || _actionRoom != ClientManager.RoomsEntered) {
                if (_actionCheck != 0) ResetCoopActions();
                _actionCheck = _checkKey;
                _actionRoom = ClientManager.RoomsEntered;
            }
            var hero = HeroController.instance;
            var rules = ActionSettings();
            var active = rules.CoopActions;
            var playing = PlayingActions(hero);
            var bounce = active && rules.CoopBounce && playing;
            var heal = active && rules.CoopHeal && _aidHook != null;
            var tether = active && rules.CoopTether && playing;
            var carry = active && rules.CoopHandhold && playing;
            var ready = playing && CoopInput(hero);
            var keyHeld = CoopHeld();
            var held = ready && keyHeld;
            var now = Time.unscaledTime;

            if (heal && _rescue == null && PlayerData.instance is { health: > 0, IsAnyCursed: false }) {
                if (_aidToken.Length == 0) {
                    _aidToken = Guid.NewGuid().ToString("N");
                    _vitalsRefresh = _vitalsNext = 0f;
                }
            } else if (_aidToken.Length != 0) {
                _aidToken = "";
                _vitalsRefresh = _vitalsNext = 0f;
                InvalidateAid();
            }
            var paired = _carry.Peer != null || _tether.Mode != TetherMode.Idle || _aidCast != null;
            TickAid(hero, now);
            var silk = active && rules.CoopCrossSilk;
            TickSilkCombos(active && rules.CoopSilkCombos, playing, silk, now);
            TickSilkTraps(silk);
            var crossing = TickCrossSilk(hero, silk, playing, now);
            if (!active || !rules.CoopGuard || !playing) ClearGuards();
            else TickGuards(hero, now);
            if (active && rules.CoopGuard && (playing || _rescue != null && IsSceneHost?.Invoke() == true &&
                    EncounterDps.Paused?.Invoke() != true)) TickPerfectParries(hero, playing, now);
            else ClearPerfectParries();
            TickTether(hero, tether && _carry.Peer == null && !crossing && _aidCast == null, now);
            var reserved = paired || _releaseTetherKey || _tether.Mode != TetherMode.Idle || crossing || _aidCast != null;
            var canBrace = bounce && held && !reserved && CanBrace(hero);
            SetBracing(_braceInput.Read(now, keyHeld, reserved, canBrace, hero.cState.onGround,
                canBrace && InputHandler.Instance.inputActions.Down.IsPressed));
            TickCarry(hero, carry && !crossing, now);
            var free = _tether.Mode == TetherMode.Idle && _carry.Peer == null && !crossing;

            _bouncePartners.Clear();
            if (free && bounce) {
                foreach (var id in _checkedMembers) {
                    if (_vitals.TryGetValue(id, out var sample) && ActionPeer(id, out var body) &&
                        sample.Bracing(_playerData[id].LastRoomOrder, now)) _bouncePartners.Add(id, body);
                }
            }
            UpdateCoopBounce(hero, _bouncePartners);
            DrawTether(hero, tether && _carry.Peer == null && !Bracing);
            DrawObservedTethers(hero, tether);
            DrawObservedCarries(carry, now);
            DrawSeenSilk(silk && playing, now);
            TickNeedleClash(hero, active && rules.CoopClash && playing, now);
            NeedolinDuet.Update(active && rules.CoopDuet && _rescue == null);

            if (!_modSettings.CoopActionsHintShown) {
                var available = rules.CoopDuet || bounce || heal || tether || carry || silk ||
                    rules.CoopGuard || rules.CoopClash || rules.CoopCrawl || rules.CoopSilkCombos;
                if (!ready || !active || !available || !hero.cState.onGround ||
                    EncounterDps.Active || Time.time < _vitalsCombatUntil || IsHeroLockedInArena?.Invoke() == true ||
                    HudGlobalHide.IsHidden || GameCameras.SilentInstance?.IsHudVisible != true) {
                    _safeSince = 0f;
                } else if (_safeSince == 0f) {
                    _safeSince = Time.time;
                } else if (Time.time - _safeSince >= 2f) {
                    var key = ActionKey(_modSettings.Keybinds.CoopAction);
                    Notify(QuickIsHost
                        ? Lang.Pick($"Co-op actions on ({key}). Disable any or all in Room settings → Co-op actions.",
                            $"合作动作已开启（合作键 {key}）。可在「房间设置 → 合作动作」中全部或逐项关闭。")
                        : Lang.Pick($"Co-op actions on ({key}). The host can disable them in Room settings → Co-op actions.",
                            $"合作动作已开启（合作键 {key}）。可在「房间设置 → 合作动作」中查看，房主可随时关闭。"));
                    _modSettings.CoopActionsHintShown = true;
                    _modSettings.Save();
                }
            }

            if (!playing || HudGlobalHide.IsHidden || (!bounce && !heal && !tether && !carry && !silk)) {
                _actionHud.Hide();
                return;
            }
            if (!Bracing && silk && ShowCrossSilkPrompt(hero, now)) return;
            if (!Bracing && tether && ShowTetherPrompt(hero)) return;
            if (!Bracing && carry && ShowCarryPrompt(hero, held)) return;
            ShowActionPrompt(hero, held, bounce, heal, _canOfferTether, silk);
        } catch (Exception error) {
            ResetCoopActions();
            if (_actionError) return;
            _actionError = true;
            Logger.Warn($"Co-op actions: {error}");
        }
    }

    private static string ActionKey(InControl.PlayerAction action) {
        var pad = action.GetControllerButtonBinding();
        return InputHandler._controllerPressed && pad != InControl.InputControlType.None
            ? ButtonName(pad) : action.GetKeyOrMouseBinding().ToString();
    }

    private void ShowActionPrompt(HeroController hero, bool held, bool bounce, bool heal, bool tether, bool silk) {
        if (Bracing) {
            _actionHud.Show(hero.gameObject, Lang.Pick("Ready to boost", "可借力"));
            return;
        }
        if (heal && _sentAid == null && _aidCast is not { Payment.Cancelled: true } && (held || _aidCast != null) &&
            (_aidCast?.Target ?? FindAidTarget(hero)) is { } id && ActionPeer(id, out var target) && InputHandler.Instance != null) {
            var data = PlayerData.instance;
            var hint = _aidCast != null ? Lang.Pick("Binding…", "援助中…") :
                data.disableSilkAbilities || data.IsAnyCursed || hero.cState.isMaggoted ? Lang.Pick("Cannot bind", "暂时无法援助") :
                data.silk < SilkSpool.BindCost ? Lang.Pick("Not enough silk", "灵丝不足") :
                ActionKey(InputHandler.Instance.inputActions.Cast) + Lang.Pick("  Heal", "  援助回血");
            _actionHud.Show(target, hint);
            return;
        }
        if (bounce && _bouncePartners.Count != 0 && _coopBounce.Ready(Time.time)) {
            if (FindBraceHint(hero) is { } partner) {
                _actionHud.Show(_bouncePartners[partner], Lang.Pick("Downstrike to bounce", "下劈借力"));
                return;
            }
        }
        if (!held && _nearHintUntil == 0f && _modSettings.CoopActionsHintShown &&
            !EncounterDps.Active && Time.time >= _vitalsCombatUntil && CoopInput(hero)) {
            foreach (var member in _checkedMembers) {
                if (ActionPeer(member, out var nearby) &&
                    ((Vector2) (nearby.transform.position - hero.transform.position)).sqrMagnitude <= 16f) {
                    _nearHintUntil = Time.time + 3f;
                    break;
                }
            }
        }
        if (!held && Time.time < _nearHintUntil && !EncounterDps.Active &&
            Time.time >= _vitalsCombatUntil && CoopInput(hero)) {
            var key = ActionKey(_modSettings.Keybinds.CoopAction);
            _actionHud.Show(hero.gameObject, Lang.Pick($"Hold {key} to cooperate", $"按住 {key} 配合队友"));
            return;
        }
        if (held && (bounce || tether || silk) && hero.cState.onGround) {
            var hint = bounce ? Lang.Pick("↓  Brace", "↓  提供借力") : "";
            if (tether) hint += Lang.Pick("    ↑  Pull teammate", "    ↑  飞针拉人");
            if (silk && InputHandler.Instance is { } input) hint += "    " + ActionKey(input.inputActions.Attack) +
                Lang.Pick("  Link silk", "  交叉丝线");
            _actionHud.Show(hero.gameObject, hint.TrimStart());
            return;
        }
        _actionHud.Hide();
    }
}
