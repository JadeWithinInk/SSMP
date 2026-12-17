using System;
using SSMP.Game.Client.Skin;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal sealed class CoopPose : MonoBehaviour {
    private tk2dSpriteAnimator _animator = null!;
    private tk2dSprite _source = null!;
    private MeshRenderer _body = null!;
    private tk2dSprite _pose = null!;
    private MeshRenderer _drawing = null!;
    private string? _name;
    private tk2dSpriteAnimationClip? _clip;
    private bool _hidden;

    internal static CoopPose? Begin(GameObject actor, string name) {
        if (!actor.TryGetComponent<tk2dSpriteAnimator>(out var animator) ||
            !actor.TryGetComponent<tk2dSprite>(out var sprite) ||
            !actor.TryGetComponent<MeshRenderer>(out var body) || body.forceRenderingOff) return null;

        var view = new GameObject(name) { layer = actor.layer };
        view.transform.SetParent(actor.transform, false);
        var layer = view.AddComponent<CoopPose>();
        layer._source = sprite;
        layer._body = body;
        layer._animator = animator;
        return layer;
    }

    internal static bool Usable(tk2dSpriteAnimationClip? clip) {
        if (clip?.frames is not { Length: > 0 } frames || !(clip.fps > 0f)) return false;
        foreach (var frame in frames) {
            if (frame?.spriteCollection == null || frame.spriteCollection.inst == null ||
                frame.spriteCollection.inst.spriteDefinitions is not { } definitions ||
                (uint) frame.spriteId >= (uint) definitions.Length || definitions[frame.spriteId] is not { } picture ||
                picture.colliderType is not (tk2dSpriteDefinition.ColliderType.None or tk2dSpriteDefinition.ColliderType.Unset))
                return false;
        }
        return true;
    }

    internal void Draw(string name, float seconds, int facing) {
        if (_name != name) {
            _name = name;
            var clip = _animator.GetClipByName(name);
            _clip = Usable(clip) ? clip : null;
        }
        if (_clip == null) {
            Restore();
            return;
        }
        var index = (int) (Mathf.Max(0f, seconds) * _clip.fps);
        var count = _clip.frames.Length;
        if (index >= count) {
            var start = _clip.wrapMode switch {
                tk2dSpriteAnimationClip.WrapMode.Loop => 0,
                tk2dSpriteAnimationClip.WrapMode.LoopSection => Mathf.Clamp(_clip.loopStart, 0, count - 1),
                _ => count - 1
            };
            index = start + (index - start) % (count - start);
        }
        transform.localScale = new Vector3(-facing * Mathf.Sign(_body.transform.lossyScale.x), 1f, 1f);
        Draw(_clip.frames[index]);
    }

    internal void Draw(tk2dSpriteAnimationFrame frame) {
        if (_body == null || _source == null || !_body.enabled || !isActiveAndEnabled ||
            !_hidden && _body.forceRenderingOff) {
            Restore();
            return;
        }
        try {
            if (_pose == null) {
                _pose = tk2dBaseSprite.AddComponent<tk2dSprite>(gameObject, frame.spriteCollection, frame.spriteId);
                _drawing = gameObject.GetComponent<MeshRenderer>();
                CloakRenderer.Follow(gameObject, _source.gameObject);
                _drawing.sortingLayerID = _body.sortingLayerID;
                _drawing.sortingOrder = _body.sortingOrder;
            } else if (_pose.Collection != frame.spriteCollection || _pose.spriteId != frame.spriteId) {
                _pose.SetSprite(frame.spriteCollection, frame.spriteId);
            }
            if (_pose.color != _source.color) _pose.color = _source.color;
            if (_pose.scale != _source.scale) _pose.scale = _source.scale;
            _drawing.enabled = true;
            _body.forceRenderingOff = true;
            _hidden = true;
        } catch (Exception error) {
            End();
            Logger.Warn($"Could not display the co-op frame: {error.Message}");
        }
    }

    internal void Lean(float angle, float scale, Vector2 shift = default) {
        if (!_hidden) return;
        var waist = Vector3.down * .6f;
        transform.localScale *= scale;
        transform.localRotation = Quaternion.Euler(0f, 0f, angle * Mathf.Sign(_body.transform.lossyScale.x));
        transform.position = _body.transform.position + waist + (Vector3) shift -
            Quaternion.Euler(0f, 0f, angle) * (waist * scale);
    }

    internal void End() {
        Restore();
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private void OnDisable() => Restore();

    internal void Restore() {
        if (_drawing != null) _drawing.enabled = false;
        if (_hidden && _body != null) _body.forceRenderingOff = false;
        _hidden = false;
    }
}
