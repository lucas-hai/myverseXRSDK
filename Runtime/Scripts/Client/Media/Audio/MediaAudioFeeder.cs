using System;
using UnityEngine;

namespace MyVerseXRSDK
{
    internal sealed class MediaAudioFeeder : MonoBehaviour
    {
        private volatile MediaAudioPump pump;
        private AudioSource source;
        private AudioClip clip;
        private bool subscribedAudioReset;

        internal void Initialize(MediaAudioPump audioPump, int sampleRate)
        {
            pump = audioPump;
            source = gameObject.AddComponent<AudioSource>();
            clip = AudioClip.Create("MVXRSDK静音时钟", sampleRate, 1, sampleRate, false);
            source.clip = clip;
            source.loop = true;
            source.playOnAwake = false;
            // OnAudioFilterRead 末尾恒清零输出缓冲，扬声器仍完全静音；
            // 保持满音量与最高优先级可防止 Unity/FMOD 在多音源并发时将此驱动源虚拟化挂起。
            source.volume = 1f;
            source.priority = 0;
            source.spatialBlend = 0f;
            source.ignoreListenerPause = true;
            if (!subscribedAudioReset)
            {
                AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
                subscribedAudioReset = true;
            }
            source.Play();
        }

        internal void StopFeeding()
        {
            UnsubscribeAudioReset();
            pump?.Close();
            if (source != null) source.Stop();
        }

        private void OnAudioConfigurationChanged(bool deviceWasChanged)
        {
            if (pump == null || source == null || clip == null) return;
            source.clip = clip;
            source.loop = true;
            if (!source.isPlaying) source.Play();
        }

        private void UnsubscribeAudioReset()
        {
            if (!subscribedAudioReset) return;
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            subscribedAudioReset = false;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            var current = pump;
            if (current == null) Array.Clear(data, 0, data.Length);
            else current.Process(data, channels);
        }

        private void OnDestroy()
        {
            UnsubscribeAudioReset();
            pump?.Close();
            pump = null;
            if (source != null) source.clip = null;
            if (clip == null) return;
            if (Application.isPlaying) Destroy(clip);
            else DestroyImmediate(clip);
            clip = null;
        }
    }
}
