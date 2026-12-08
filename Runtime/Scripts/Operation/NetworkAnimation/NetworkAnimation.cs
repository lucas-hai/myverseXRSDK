using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace MyVerseXRSDK
{
    [RequireComponent(typeof(Animation))]
    public class NetworkAnimation : MonoBehaviour
    {
        private Animation anim;

        [SerializeField]
        private AnimationClip moveClip;
        [SerializeField]
        private AnimationClip idleClip;

        private AnimationClip m_ClonedMoveClip;
        private AnimationClip m_ClonedIdleClip;
        private string m_MoveClipName;
        private string m_IdleClipName;

        void Awake()
        {
            anim = GetComponent<Animation>();
            if (anim == null)
            {
                anim = gameObject.AddComponent<Animation>();
            }
            RegisterClipIfNeeded(idleClip, ref m_ClonedIdleClip, out m_IdleClipName);
            RegisterClipIfNeeded(moveClip, ref m_ClonedMoveClip, out m_MoveClipName);
        }

        void Start()
        {
            PlayIdleClip();
        }

        private void OnDestroy()
        {
            DestroyClone(ref m_ClonedIdleClip);
            DestroyClone(ref m_ClonedMoveClip);
        }

        // 若原始 AnimationClip 已满足 legacy + Loop 则直接只读复用；否则克隆运行时副本修改，避免脏写工程共享动画资产
        private void RegisterClipIfNeeded(AnimationClip source, ref AnimationClip clonedSlot, out string registeredName)
        {
            if (source == null || anim == null)
            {
                registeredName = null;
                return;
            }
            registeredName = source.name;
            AnimationClip effective = source;
            if (!source.legacy || source.wrapMode != WrapMode.Loop)
            {
                clonedSlot = Instantiate(source);
                clonedSlot.name = source.name;
                clonedSlot.legacy = true;
                clonedSlot.wrapMode = WrapMode.Loop;
                effective = clonedSlot;
            }
            anim.AddClip(effective, registeredName);
        }

        private static void DestroyClone(ref AnimationClip clip)
        {
            if (clip == null) return;
            var target = clip;
            clip = null;
            if (MVXRSDK.IsInHostOnDestroy) return;
            if (Application.isPlaying)
                Destroy(target);
            else
                DestroyImmediate(target);
        }

        public void PlayMoveClip()
        {
            if (anim == null || string.IsNullOrEmpty(m_MoveClipName)) return;
            if (!anim.IsPlaying(m_MoveClipName))
            {
                anim.Play(m_MoveClipName);
            }
        }

        public void PlayIdleClip()
        {
            if (anim == null || string.IsNullOrEmpty(m_IdleClipName)) return;
            if (!anim.IsPlaying(m_IdleClipName))
            {
                anim.Play(m_IdleClipName);
            }
        }
    }
}
