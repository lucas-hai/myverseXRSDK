using System;
using Unity.WebRTC;
using UnityEngine;

namespace MyVerseXRSDK
{
    /// <summary>
    /// 在音频线程驱动 AudioStreamTrack.SetData。com.unity.webrtc 文档明确要求 SetData
    /// 必须在音频线程调用（OnAudioFilterRead），主线程协程调用会导致采样时序错乱甚至 native crash。
    ///
    /// 实现：挂一个 silent loop AudioSource 触发 OnAudioFilterRead；回调里从 AudioMixingSystem
    /// 取混音 PCM 喂 track，并把传入的 data buffer 清零（避免本地耳朵听见 silent clip 之外的串扰）。
    ///
    /// 线程安全：m_Started 是 volatile bool；Dispose 顺序保证：StopFeeding() 先置 false +
    /// 停 AudioSource → 让出至少一个音频回调周期 → Destroy GameObject。
    /// 这避免了 OnAudioFilterRead 与 Destroy 的竞速。
    /// </summary>
    internal class AudioStreamFeeder : MonoBehaviour
    {
        private AudioStreamTrack m_Track;
        private readonly object m_TrackGate = new object();
        private int m_SampleRate;
        private AudioSource m_Source;
        private AudioClip m_SilentClip;
        // volatile：StopFeeding 在主线程置 false，OnAudioFilterRead 在音频线程读，必须避免重排序
        private volatile bool m_Started;
        // 复用 buffer 避免每次回调 alloc；OnAudioFilterRead 频率 ~21ms 一次（48k/1024），不复用就是 GC 热点
        private float[] m_TempBuf;

        /// <summary>由 AudioMixingSystem.AttachToTrack 在 AddComponent 之后立即调用。</summary>
        public void Initialize(AudioStreamTrack track)
        {
            lock (m_TrackGate)
            {
                m_Track = track;
            }
            // SetData 声明率必须 = ring 数据的真实采样率（混音工作率），否则 WebRTC 按错误源率
            // 重采样导致音调/速度失真。工作率 = 设备输出率 = 本回调的消费节奏，
            // ring 写入/消费流速天然平衡；到 opus 协商采样率的转换由 WebRTC 内部完成
            m_SampleRate = AudioMixingSystem.MixSampleRate;
            if (m_SampleRate != 48000)
            {
                MVXRSDKLog.Info($"AudioStreamFeeder: 工作采样率 {m_SampleRate}Hz（≠48k，PICO 设备输出率），由 WebRTC 内部重采样到 opus");
            }

            // 1s 静音 clip + loop 播放，触发 OnAudioFilterRead；
            // volume=1f + priority=0 + ignoreListenerPause=true 防止多音效并发或暂停时被 Unity/FMOD 虚拟化挂起
            // （OnAudioFilterRead 末尾已将输出缓冲全部清零，本地扬声器绝对静音）
            m_Source = gameObject.AddComponent<AudioSource>();
            RebuildAndPlaySilentClip(m_SampleRate);
            m_Source.loop = true;
            m_Source.playOnAwake = false;
            m_Source.spatialBlend = 0f;
            m_Source.volume = 1f;
            m_Source.priority = 0;
            m_Source.ignoreListenerPause = true;
            m_Source.ignoreListenerVolume = true;
            m_Source.Play();

            AudioSettings.OnAudioConfigurationChanged -= HandleAudioConfigurationChanged;
            AudioSettings.OnAudioConfigurationChanged += HandleAudioConfigurationChanged;
            m_Started = true;
        }

        private void RebuildAndPlaySilentClip(int sampleRate)
        {
            if (m_Source == null) return;
            int safeRate = sampleRate > 0 ? sampleRate : 48000;
            var oldClip = m_SilentClip;
            m_SilentClip = AudioClip.Create("mvxrsdk_silent", safeRate, 1, safeRate, false);
            m_Source.clip = m_SilentClip;
            DestroyClip(oldClip);
        }

        private void HandleAudioConfigurationChanged(bool deviceWasChanged)
        {
            if (!m_Started || m_Source == null) return;
            int refreshedRate = AudioMixingSystem.RefreshOutputSampleRate();
            if (refreshedRate > 0 && refreshedRate != m_SampleRate)
            {
                m_SampleRate = refreshedRate;
                RebuildAndPlaySilentClip(m_SampleRate);
                MVXRSDKLog.Info($"AudioStreamFeeder: 检测到音频输出配置变更，已同步采样率={m_SampleRate}Hz");
            }
            if (!m_Source.isPlaying)
            {
                m_Source.Play();
            }
        }

        /// <summary>
        /// 主线程调用：安全停止馈送。置 volatile 标志 + 音频使用栅栏互斥解绑 Track + 停 AudioSource。
        /// 退出 m_TrackGate 锁后可确保没有任何在途 OnAudioFilterRead 仍在访问原生 AudioStreamTrack，
        /// 上层随后立即调用 AudioStreamTrack.Dispose() 不会触发 C++ 原生悬垂指针崩溃。
        /// </summary>
        public void StopFeeding()
        {
            m_Started = false;
            AudioSettings.OnAudioConfigurationChanged -= HandleAudioConfigurationChanged;
            lock (m_TrackGate)
            {
                m_Track = null;
            }
            try
            {
                if (m_Source != null)
                {
                    m_Source.Stop();
                    m_Source.clip = null;
                }
            }
            catch
            {
                // Stop 在某些状态下可能抛，忽略
            }
            ReleaseSilentClip();
        }

        // Unity 在音频线程调用——禁止在此处调 Unity 主线程 API（含 Debug.Log/MVXRSDKLog）
        private void OnAudioFilterRead(float[] data, int channels)
        {
            // 即使未启动也要清零 data，避免上一帧残留通过 silent clip 走漏
            if (!m_Started || channels <= 0)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }

            int frameSize = data.Length / channels;
            if (m_TempBuf == null || m_TempBuf.Length < frameSize)
            {
                // 首次回调或回调 frameSize 突变时一次性分配；之后稳态零分配
                m_TempBuf = new float[frameSize];
            }

            AudioMixingSystem.DequeueMixed(m_TempBuf, frameSize);

            lock (m_TrackGate)
            {
                if (m_Started && m_Track != null)
                {
                    try
                    {
                        m_Track.SetData(m_TempBuf, 1, m_SampleRate);
                    }
                    catch (ObjectDisposedException)
                    {
                        // 音频线程不能打日志，静默忽略
                    }
                    catch (NullReferenceException)
                    {
                        // 同上
                    }
                }
            }

            Array.Clear(data, 0, data.Length);
        }

        private void ReleaseSilentClip()
        {
            var clip = m_SilentClip;
            m_SilentClip = null;
            DestroyClip(clip);
        }

        private static void DestroyClip(AudioClip clip)
        {
            if (clip == null) return;
            if (MVXRSDK.IsInHostOnDestroy) return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(clip);
            else
                UnityEngine.Object.DestroyImmediate(clip);
        }

        private void OnDestroy()
        {
            m_Started = false;
            AudioSettings.OnAudioConfigurationChanged -= HandleAudioConfigurationChanged;
            lock (m_TrackGate)
            {
                m_Track = null;
            }
            ReleaseSilentClip();
        }
    }
}
