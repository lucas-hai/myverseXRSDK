using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace MyVerseXRSDK
{
    [RequireComponent(typeof(Animation))]
    internal sealed class NetworkAnimation : MonoBehaviour
    {
        private Animation anim;
        private AnimationClip runtimeMoveClip;
        private AnimationClip runtimeIdleClip;

        [SerializeField]
        private AnimationClip moveClip;
        [SerializeField]
        private AnimationClip idleClip;

        internal void Initialize()
        {
            if (anim != null) return;
            if (moveClip == null || idleClip == null)
                throw new System.InvalidOperationException("角色表现资源缺少移动或静止动画");
            anim = GetComponent<Animation>();
            if (anim == null)
            {
                anim = gameObject.AddComponent<Animation>();
            }
            var resolvedIdle = PrepareLoopLegacyClip(idleClip, ref runtimeIdleClip);
            var resolvedMove = PrepareLoopLegacyClip(moveClip, ref runtimeMoveClip);
            anim.AddClip(resolvedIdle, idleClip.name);
            anim.AddClip(resolvedMove, moveClip.name);
        }

        private static AnimationClip PrepareLoopLegacyClip(AnimationClip source, ref AnimationClip runtimeCopy)
        {
            if (source.legacy && source.wrapMode == WrapMode.Loop) return source;
            // 自定义 Avatar 动画未开启 Legacy/Loop 时克隆运行期副本，禁止直接篡改工程磁盘上的共享动画资产
            runtimeCopy = Instantiate(source);
            runtimeCopy.name = source.name;
            runtimeCopy.hideFlags = HideFlags.DontSave;
            runtimeCopy.legacy = true;
            runtimeCopy.wrapMode = WrapMode.Loop;
            return runtimeCopy;
        }

        private void OnDestroy()
        {
            DestroyRuntimeClip(ref runtimeMoveClip);
            DestroyRuntimeClip(ref runtimeIdleClip);
        }

        private static void DestroyRuntimeClip(ref AnimationClip clip)
        {
            if (clip == null) return;
            if (Application.isPlaying) Destroy(clip);
            else DestroyImmediate(clip);
            clip = null;
        }

        internal void PlayMoveClip()
        {
            anim.Play(moveClip.name);
        }

        internal void PlayIdleClip()
        {
            anim.Play(idleClip.name);
        }
    }
}
