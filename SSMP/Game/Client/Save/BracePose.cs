using System;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal sealed class BracePose : MonoBehaviour {
    private tk2dSprite _source = null!;
    private MeshRenderer _body = null!;
    private tk2dSprite _pose = null!;
    private MeshRenderer _drawing = null!;
    private tk2dSpriteAnimationClip _brace = null!;
    private tk2dSpriteAnimationClip _lift = null!;
    private float _raised;
    private float _hit = float.NegativeInfinity;
    private bool _hidden;

    internal static BracePose? Begin(GameObject actor) {
        if (!actor.TryGetComponent<tk2dSpriteAnimator>(out var animator) ||
            !actor.TryGetComponent<tk2dSprite>(out var sprite) ||
            !actor.TryGetComponent<MeshRenderer>(out var body) || body.forceRenderingOff) return null;

        var brace = animator.GetClipByName("Parry Stance Ground");
        var lift = animator.GetClipByName("UpSlash");
        if (!Usable(brace) || !Usable(lift)) return null;
        var view = new GameObject("SSMP Brace") { layer = actor.layer };
        try {
            view.transform.SetParent(actor.transform, false);
            var layer = view.AddComponent<BracePose>();
            layer._source = sprite;
            layer._body = body;
            layer._brace = brace;
            layer._lift = lift;
            layer._raised = Time.time;
            var first = brace.frames[0];
            layer._pose = tk2dBaseSprite.AddComponent<tk2dSprite>(view, first.spriteCollection, first.spriteId);
            layer._drawing = view.GetComponent<MeshRenderer>();
            layer._drawing.sortingLayerID = body.sortingLayerID;
            layer._drawing.sortingOrder = body.sortingOrder;
            return layer;
        } catch (Exception error) {
            view.SetActive(false);
            Destroy(view);
            Logger.Warn($"Could not show a brace: {error.Message}");
            return null;
        }
    }

    private static bool Usable(tk2dSpriteAnimationClip? clip) {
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

    internal void Draw(bool lift = false) {
        if (lift) _hit = Time.time;
        try {
            DrawFrame();
        } catch (Exception error) {
            End();
            Logger.Warn($"Could not display the brace frame: {error.Message}");
        }
    }

    private void DrawFrame() {
        if (_body == null || _source == null || !_body.enabled || !isActiveAndEnabled ||
            !_hidden && _body.forceRenderingOff) {
            Restore();
            return;
        }
        var elapsed = Time.time - _hit;
        var rising = BraceTiming.Rising(elapsed, _lift.frames.Length, _lift.fps);
        var clip = rising ? _lift : _brace;
        var index = BraceTiming.Frame(rising ? elapsed : Time.time - _raised, clip.frames.Length, clip.fps);
        var frame = clip.frames[index];
        if (_pose.Collection != frame.spriteCollection || _pose.spriteId != frame.spriteId)
            _pose.SetSprite(frame.spriteCollection, frame.spriteId);
        if (_pose.color != _source.color) _pose.color = _source.color;
        if (_pose.scale != _source.scale) _pose.scale = _source.scale;
        _drawing.enabled = true;
        _body.forceRenderingOff = true;
        _hidden = true;
    }

    internal void End() {
        Restore();
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private void OnDisable() => Restore();

    private void Restore() {
        if (_drawing != null) _drawing.enabled = false;
        if (_hidden && _body != null) _body.forceRenderingOff = false;
        _hidden = false;
    }
}
