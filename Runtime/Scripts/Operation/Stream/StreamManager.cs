using System.Collections;
using Google.Protobuf;
using MyVerseXRSDK.Protocol;
using UnityEngine;

namespace MyVerseXRSDK
{
    /// <summary>
    /// 推流/录屏业务域门面：编排 PushStreamModule 与 RecordModule、订阅/转发 WS 消息、
    /// 转发事件到 MVXRSDK Facade 与 EventSystem。
    /// 协议：NotifyLive（SC 推送，合并 Start/Stop）+ logic.StartRecord（CS 请求-应答）。
    ///
    /// 重构后的职责严格收缩到 Manager 本职（编排 + 事件转发）；
    /// RT / Camera / Blit 由 <see cref="TextureProviderSystem"/> 接管，
    /// 音频混音 + Feeder 由 <see cref="AudioMixingSystem"/> 接管，
    /// WebRTC 会话由 <see cref="WebRTCSystem"/> 实现并被 PushStreamModule 注入。
    /// </summary>
    internal static class StreamManager
    {
        private static PushStreamModule m_PushModule;
        private static RecordModule m_RecordModule;
        private static bool m_Initialized;
        // 推流域级常驻 WebRTC.Update 协程：跨多轮会话保持纹理批次同步，避免单次会话启停残留悬垂缓冲
        private static Coroutine s_WebRTCUpdateCoroutine;
        // 最近一次 Stats 快照，供 MVXRSDK.GetStreamStats() 同步查询
        private static StreamStats s_LatestStats;
        // 推流自动重试状态：缓存最近一次 NotifyLive(start) 的 URL，OnFailed 时按 StreamConfig
        // 节奏自动调 PushModule.Start 重试；覆盖播控重启后中控未及时再推 NotifyLive 的窗口。
        private static string s_LastStreamUrl;
        private static int s_RetryAttempts;
        private static Coroutine s_StreamRetryCoroutine;
        // 代次 counter：ApplyNotifyLive(stop) / 新 NotifyLive / UnInitSDK 时 ++；coroutine 内
        // capture 启动时的 gen，yield 完成后比对，不一致直接 yield break。避免 CancelStreamRetry
        // 在 coroutine 已通过检查、即将调 Start 的窗口里失效（field 已 null 但 Start 仍会执行）
        private static int s_StreamRetryGen;
        // 硬编释放冷却调度：旧会话停止/失败后，新 URL 开流须等 ReconnectCooldownSec 避免 MediaCodec 抢占
        private static Coroutine s_CooldownStartCoroutine;
        private static int s_CooldownStartGen;
        private static string s_PendingCooldownUrl;
        private static float s_LastStopRealtime = -999f;
        // 自动接源 pending：camera 重载缓存的相机；会话启动或同 URL 续期时消费
        private static UnityEngine.Camera s_PendingAutoCamera;
        // pending 相机有效截止时间（realtimeSinceStartup）：防止未中选请求的相机无限期残留污染未来无关推流
        private static float s_PendingAutoCameraDeadline = -1f;
        private const float PendingCameraInitialTtlSec = 15f;
        private const float PendingCameraPostAckGraceSec = 5f;
        // SDK 自动接上的源实例（谁接的谁清）。记实例而非 bool：相机销毁自保护或业务换源后，
        // 清理时用同一性比对，避免把业务手动接的源误清掉
        private static IStreamSource s_AutoAttachedSource;

        // === 生命周期 ===

        internal static void InitSDK()
        {
            if (m_Initialized)
            {
                MVXRSDKLog.Warning("StreamManager: 已初始化，跳过重复 Init");
                return;
            }

            // System 层依赖：必须在 Module 构造前 Init
            AudioMixingSystem.Init();
            TextureProviderSystem.Init();

            m_PushModule = new PushStreamModule();
            m_PushModule.SetDependencies(
                getSource: () => TextureProviderSystem.EnsureInternalRT(),
                sessionFactory: () =>
                {
                    EnsureWebRtcUpdateLoop();
                    return new WebRTCSystem(ownsUpdateLoop: false);
                },
                whipFactory: () => new WhipClient(new UnityWebRequestHttpTransport())
            );
            // 一相机推流保护：推流会话活跃（Starting/Started）期间已有源则 SwitchSource 丢弃新源
            TextureProviderSystem.SetSessionActivePredicate(
                () => m_PushModule != null && m_PushModule.State != PushStreamState.Idle);
            m_PushModule.OnStarted += HandlePushStarted;
            m_PushModule.OnStopped += HandlePushStopped;
            m_PushModule.OnFailed  += HandlePushFailed;
            m_PushModule.OnStats   += HandlePushStats;

            m_RecordModule = new RecordModule(
                isConnected: () => SocketSystem.IsConnect,
                sendRequest: (msgType, buffer, cb) => SocketSystem.SendMessage(msgType, buffer, (code, buf) => cb(code, buf))
            );
            m_RecordModule.OnResult += HandleRecordResult;

            // Director 切镜：SDK 只透传 pb，不做编排。业务在上层（MVXRStreamRig）处理倒计时 / 切回 / 本机判定
            SocketSystem.RegisterMessage(MessageType.SC_NOTIFY_LIVE, OnNotifyLiveMessage);
            SocketSystem.RegisterMessage(MessageType.SC_DIRECTOR_SELECTED, OnDirectorSelectedPush);
            EventSystem.AddEventListener(MVXRSDKEventType.SOCKET_RECONNECT_FAILED, OnSocketReconnectFailed);

            m_Initialized = true;
            MVXRSDKLog.Info("StreamManager: 初始化完成");
        }

        internal static void UnInitSDK()
        {
            if (!m_Initialized) return;

            SocketSystem.CancelMessage(MessageType.SC_NOTIFY_LIVE);
            SocketSystem.CancelMessage(MessageType.SC_DIRECTOR_SELECTED);
            EventSystem.RemoveEventListener(MVXRSDKEventType.SOCKET_RECONNECT_FAILED, OnSocketReconnectFailed);

            // 运行时 transient state 一次性 reset（缓存 URL / retry counter / stats / retry 协程）
            ResetTransientState();

            if (m_PushModule != null)
            {
                // A3 修复：UnInit 前必须先 Stop 推流——否则 IWebRTCSession.Dispose 不会被触发，
                // PeerConnection / VideoStreamTrack 泄漏；紧接着 TextureProviderSystem.Dispose
                // 释放 RT 会让 VideoStreamTrack 引用悬挂。Stop 在 Idle 状态下自身短路无副作用，
                // 所以无需先判 State
                m_PushModule.Stop(StreamStopReason.SdkUnInit);

                m_PushModule.OnStarted -= HandlePushStarted;
                m_PushModule.OnStopped -= HandlePushStopped;
                m_PushModule.OnFailed  -= HandlePushFailed;
                m_PushModule.OnStats   -= HandlePushStats;
                m_PushModule = null;
            }
            if (m_RecordModule != null)
            {
                m_RecordModule.OnResult -= HandleRecordResult;
                m_RecordModule = null;
            }

            // 反向顺序释放 System 层（先中止所有在途 WHIP 请求与常驻 WebRTC.Update 协程，再销毁内部 RT）
            UnityWebRequestHttpTransport.AbortAllInFlight();
            StopWebRtcUpdateLoop();
            TextureProviderSystem.Dispose();
            AudioMixingSystem.Dispose();
            m_Initialized = false;
            MVXRSDKLog.Info("StreamManager: 已反初始化");
        }

        private static void EnsureWebRtcUpdateLoop()
        {
            if (s_WebRTCUpdateCoroutine == null && m_Initialized)
            {
                s_WebRTCUpdateCoroutine = MonoSystem.Start_Coroutine(Unity.WebRTC.WebRTC.Update());
            }
        }

        private static void StopWebRtcUpdateLoop()
        {
            if (s_WebRTCUpdateCoroutine != null)
            {
                MonoSystem.Stop_Coroutine(s_WebRTCUpdateCoroutine);
                s_WebRTCUpdateCoroutine = null;
            }
        }

        /// <summary>
        /// 集中清理"运行时 transient state"——推流自动重试缓存、stats 快照等。
        /// 不动 module 引用（PushModule/RecordModule）和 m_Initialized，这些由 UnInit 主流程处理。
        /// 抽出来便于：
        ///   - UnInit 调用（简化主流程）
        ///   - 单元测试做场景隔离（reset 到干净状态）
        /// 注：s_StreamRetryGen 不重置——保持 monotonic 增长，避免 reset 后旧协程 gen 匹配上
        /// </summary>
        private static void ResetTransientState()
        {
            CancelStreamRetry();
            CancelPendingCooldownStart();
            s_LastStreamUrl = null;
            s_RetryAttempts = 0;
            s_LatestStats = null;
            s_PendingAutoCamera = null;
            s_PendingAutoCameraDeadline = -1f;
            s_AutoAttachedSource = null;
            s_LastStopRealtime = -999f;
        }

        // === 对 MVXRSDK Facade 暴露的方法 ===

        /// <summary>
        /// 游戏侧自己渲染到一张 RenderTexture（任意格式），SDK 每帧 Blit 转换到内部合法格式。
        /// 性能：每帧多一次 GPU Blit（约 0.2-0.5ms）。
        /// 推流期间切到不同尺寸的 RT 需先 ClearStreamSource。
        /// </summary>
        internal static void SetStreamSource(RenderTexture source)
        {
            if (source == null)
            {
                if (m_PushModule != null && m_PushModule.State != PushStreamState.Idle)
                {
                    MVXRSDKLog.Warning("StreamManager: 推流期间清空 source，将推黑帧直到重新接源");
                }
                TextureProviderSystem.ClearSource();
                return;
            }
            TextureProviderSystem.SwitchSource(new RenderTextureStreamSource(source));
        }

        /// <summary>
        /// 高级用法：业务侧自己实现 <see cref="IStreamSource"/> 直接交给 SDK。
        /// 相比 RT 重载，业务可订阅 source 的 OnAttached/OnDetached 生命周期事件做精细控制
        /// （例如切走时暂停自家采集 Blit，避免空跑 GPU）。
        /// MVXRStreamRig 内部就是用这条路径包装 RenderTextureStreamSource / CameraStreamSource。
        /// </summary>
        internal static void SetStreamSource(IStreamSource source)
        {
            if (source == null)
            {
                if (m_PushModule != null && m_PushModule.State != PushStreamState.Idle)
                {
                    MVXRSDKLog.Warning("StreamManager: 推流期间清空 source，将推黑帧直到重新接源");
                }
                TextureProviderSystem.ClearSource();
                return;
            }
            TextureProviderSystem.SwitchSource(source);
        }

        internal static void ClearStreamSource()
        {
            TextureProviderSystem.ClearSource();
        }

        internal static void SetStreamConfig(StreamConfig config)
        {
            StreamConfig.Apply(config);
        }

        // === 查询接口（供 MVXRSDK Facade 转发）===

        internal static bool IsStreaming =>
            m_Initialized && m_PushModule != null && m_PushModule.State == PushStreamState.Started;

        internal static string CurrentStreamUrl =>
            m_Initialized && m_PushModule != null ? m_PushModule.CurrentWhipUrl : null;

        internal static StreamStats GetStreamStats() => s_LatestStats;

        internal static void StartRecord(StartRecordOptions opts)
        {
            if (!m_Initialized)
            {
                MVXRSDKLog.Warning("StreamManager: SDK 未初始化，拒绝 StartRecord");
                MVXRSDK.RaiseRecordResult(MVXRSDKErrorCode.NotInitialized, "SDK not initialized");
                return;
            }
            m_RecordModule.StartRecord(opts);
        }

        /// <summary>
        /// 业务侧请求中控仲裁切镜：发 DirectorInsert.Request。被选中的信号是后续的
        /// NotifyLive(start)（对外表现为 OnPushStreamStarting），本应答仅表示"请求被受理"。
        /// autoAttachCamera 非 null 时：opts.Source 留空自动填 "unity"；被选中后 SDK 自动接源。
        /// </summary>
        internal static void SendDirectorRequest(DirectorRequestOptions opts, UnityEngine.Camera autoAttachCamera)
        {
            string source = opts.Source ?? string.Empty;
            if (autoAttachCamera != null)
            {
                // 传了相机即明确"unity 机位"；显式填了别的值是矛盾请求
                if (string.IsNullOrEmpty(source))
                {
                    source = DirectorSource.Unity;
                }
                else if (source != DirectorSource.Unity)
                {
                    MVXRSDKLog.Error($"StreamManager.SendDirectorRequest: 自动接源重载下 Source=\"{source}\" 与传入相机矛盾（仅允许空或 unity），拒绝");
                    MVXRSDK.RaiseDirectorRequestResult(false);
                    return;
                }
            }
            if (opts.DurationSec <= 0)
            {
                MVXRSDKLog.Error($"StreamManager.SendDirectorRequest: durationSec={opts.DurationSec} 必须 > 0");
                MVXRSDK.RaiseDirectorRequestResult(false);
                return;
            }
            int lenses = opts.Lenses;
            if (lenses < 1)
            {
                MVXRSDKLog.Warning($"StreamManager.SendDirectorRequest: lenses={lenses} 非法，按 1 处理");
                lenses = 1;
            }
            if (!m_Initialized)
            {
                MVXRSDKLog.Warning("StreamManager: SDK 未初始化，拒绝 SendDirectorRequest");
                MVXRSDK.RaiseDirectorRequestResult(false);
                return;
            }
            if (!SocketSystem.IsConnect)
            {
                MVXRSDKLog.Warning("StreamManager.SendDirectorRequest: WebSocket 未连接，请求被丢弃");
                MVXRSDK.RaiseDirectorRequestResult(false);
                return;
            }

            // 新请求覆盖旧 pending（含 null：纯请求重载会清掉上一次的自动接源意图）
            s_PendingAutoCamera = autoAttachCamera;
            s_PendingAutoCameraDeadline = autoAttachCamera != null
                ? Time.realtimeSinceStartup + PendingCameraInitialTtlSec
                : -1f;

            var req = BuildDirectorInsertRequest(source, lenses, opts.DurationSec, opts.Record, opts.FileName);
            SocketSystem.SendMessage(MessageType.CS_DIRECTOR_INSERT, req.ToByteString(),
                (code, buf) => HandleDirectorInsertResponse(code, buf));
            MVXRSDKLog.Info($"StreamManager: 发 DirectorInsert source={source} lenses={lenses} duration={opts.DurationSec} record={opts.Record} fileName={opts.FileName} autoAttach={(autoAttachCamera != null ? autoAttachCamera.name : "无")}");
        }

        /// <summary>构造 pb 请求（纯函数，单测入口）。fileName 仅 record=true 时有意义，SDK 原样透传。</summary>
        internal static DirectorInsert.Types.Request BuildDirectorInsertRequest(
            string source, int lenses, int durationSec, bool record, string fileName = "")
        {
            return new DirectorInsert.Types.Request
            {
                Source = source ?? string.Empty,
                Lenses = lenses,
                DurationSec = durationSec,
                Record = record,
                FileName = fileName ?? string.Empty
            };
        }

        /// <summary>DirectorInsert 应答处理（internal 供单测直接喂字节）。被拒时清 pending 相机。</summary>
        internal static void HandleDirectorInsertResponse(int code, byte[] buffer)
        {
            if (code != 0)
            {
                MVXRSDKLog.Warning($"StreamManager: DirectorInsert 应答失败 code={code}");
                ClearPendingAutoCamera();
                MVXRSDK.RaiseDirectorRequestResult(false);
                return;
            }
            if (!SocketSystem.TryParse<DirectorInsert.Types.Response>(buffer, out var resp, "Stream.DirectorInsertResp"))
            {
                ClearPendingAutoCamera();
                MVXRSDK.RaiseDirectorRequestResult(false);
                return;
            }
            if (!resp.Success)
            {
                MVXRSDKLog.Warning("StreamManager: DirectorInsert 被中控拒绝 Success=false");
                ClearPendingAutoCamera();
                MVXRSDK.RaiseDirectorRequestResult(false);
                return;
            }
            // 请求受理后收紧 pending 相机等待窗口：若 5s 内未收到本机 NotifyLive，说明仲裁落选，自动过期不污染后续会话
            if (!ReferenceEquals(s_PendingAutoCamera, null))
            {
                s_PendingAutoCameraDeadline = Time.realtimeSinceStartup + PendingCameraPostAckGraceSec;
            }
            MVXRSDKLog.Info("StreamManager: DirectorInsert 已受理（被选中与否以 NotifyLive 为准）");
            MVXRSDK.RaiseDirectorRequestResult(true);
        }

        private static void ClearPendingAutoCamera()
        {
            s_PendingAutoCamera = null;
            s_PendingAutoCameraDeadline = -1f;
        }

        private static bool HasValidPendingAutoCamera()
        {
            if (ReferenceEquals(s_PendingAutoCamera, null)) return false;
            if (s_PendingAutoCameraDeadline > 0f && Time.realtimeSinceStartup > s_PendingAutoCameraDeadline)
            {
                ClearPendingAutoCamera();
                return false;
            }
            return true;
        }

        internal static void PushGameAudioPcm(float[] pcm, int sampleRate, int channels)
        {
            if (!m_Initialized) return;
            AudioMixingSystem.PushGameAudio(pcm, sampleRate, channels);
        }

        // === WS 消息处理（解析 pb 真实数据）===

        private static void OnNotifyLiveMessage(int errorCode, byte[] buffer)
        {
            if (errorCode != 0)
            {
                MVXRSDKLog.Warning($"StreamManager: 收到 NotifyLive errorCode={errorCode}");
                return;
            }

            if (!SocketSystem.TryParse<NotifyLive>(buffer, out var notify, "Stream.NotifyLive")) return;

            // 仅响应发往本机（或未指定 deviceId）的 NotifyLive，防止广播串台触发误建连/误停流
            if (!string.IsNullOrEmpty(notify.DeviceId) &&
                !string.IsNullOrEmpty(MVXRSDK.DeviceId) &&
                !string.Equals(notify.DeviceId, MVXRSDK.DeviceId, System.StringComparison.Ordinal))
            {
                MVXRSDKLog.Info($"StreamManager: 忽略非本机 NotifyLive target={notify.DeviceId} self={MVXRSDK.DeviceId}");
                return;
            }

            MVXRSDKLog.Info($"StreamManager: 收到 NotifyLive start={notify.Start} url={notify.StreamServerIp} deviceId={notify.DeviceId}");
            ApplyNotifyLive(notify.StreamServerIp, notify.Start);
        }

        /// <summary>
        /// 应用一条 NotifyLive 业务语义到 PushStreamModule。
        /// 抽出来是为了让 Debug_SimulateNotifyLive 走完全相同的代码路径，
        /// 避免假 raise 事件的"假链路"问题。
        /// </summary>
        private static void ApplyNotifyLive(string url, bool start)
        {
            if (!m_Initialized || m_PushModule == null)
            {
                MVXRSDKLog.Warning("StreamManager: 未初始化，忽略 NotifyLive");
                return;
            }

            if (start)
            {
                if (string.IsNullOrEmpty(url))
                {
                    MVXRSDKLog.Error("StreamManager: NotifyLive whipUrl 为空");
                    MVXRSDK.RaisePushStreamFailed(MVXRSDKErrorCode.WhipPostFailed, "NotifyLive whipUrl empty");
                    return;
                }
                // 格式校验：畸形 URL 在 Manager 层直接拒绝，不浪费 PushModule 状态机和 WHIP POST 一轮失败
                if (!System.Uri.TryCreate(url, System.UriKind.Absolute, out var parsed) ||
                    (parsed.Scheme != System.Uri.UriSchemeHttp && parsed.Scheme != System.Uri.UriSchemeHttps))
                {
                    MVXRSDKLog.Error($"StreamManager: NotifyLive whipUrl 非法 url={url}");
                    MVXRSDK.RaisePushStreamFailed(MVXRSDKErrorCode.WhipPostFailed, $"NotifyLive whipUrl invalid: {url}");
                    return;
                }

                // 冷却等待中收到同一 URL：视为续期/重复指令，保留冷却队列（若有新 pending 相机则待开流时自动消费）
                if (s_CooldownStartCoroutine != null && s_PendingCooldownUrl == url)
                {
                    MVXRSDKLog.Info($"StreamManager: NotifyLive(start) 冷却等待中且 URL 未变，幂等保留冷却队列 url={url}");
                    return;
                }

                // 播控文档 §4.2.1 幂等语义：当前已在握手/推流且 URL 未变时不断流；
                // 若业务刚发起 SendDirectorRequest(opts, newCamera) 且被中控同 URL 续期选中，直接无缝热切导演相机
                if (m_PushModule.State != PushStreamState.Idle && m_PushModule.CurrentWhipUrl == url)
                {
                    if (HasValidPendingAutoCamera())
                    {
                        TryAutoAttachPendingCamera(allowHotReplace: true);
                        return;
                    }
                    MVXRSDKLog.Info($"StreamManager: NotifyLive(start) URL 未变，幂等忽略 url={url}");
                    return;
                }

                // 确认进入新地址或重新建连：取消旧重试与旧冷却、更新缓存 URL
                CancelStreamRetry();
                CancelPendingCooldownStart();
                s_RetryAttempts = 0;
                s_LastStreamUrl = url;

                if (m_PushModule.State != PushStreamState.Idle)
                {
                    MVXRSDKLog.Info($"StreamManager: NotifyLive(start) URL 变更，断旧重连 old={m_PushModule.CurrentWhipUrl} new={url}");
                    m_PushModule.Stop(StreamStopReason.ConfigChanged);
                }

                float cooldown = StreamConfig.Active.ReconnectCooldownSec;
                float elapsed = Time.realtimeSinceStartup - s_LastStopRealtime;
                float wait = cooldown > 0f ? cooldown - elapsed : 0f;
                if (wait > 0.01f)
                {
                    int gen = ++s_CooldownStartGen;
                    s_PendingCooldownUrl = url;
                    MVXRSDKLog.Info($"StreamManager: 等待硬编释放冷却 {wait:F2}s 后开流 url={url}");
                    s_CooldownStartCoroutine = MonoSystem.Start_Coroutine(CooldownStartCoroutine(url, wait, gen));
                    if (s_CooldownStartCoroutine != null) return;
                    // 无 MonoSystem 宿主（如纯 EditMode 单测）时清空冷却状态并同步继续
                    s_PendingCooldownUrl = null;
                }

                StartSessionWithSourceFirst(url);
            }
            else
            {
                // server 主动 stop：清缓存 URL + 取消自动重试与冷却，不再尝试恢复
                s_LastStreamUrl = null;
                s_RetryAttempts = 0;
                CancelStreamRetry();
                CancelPendingCooldownStart();
                m_PushModule.Stop(StreamStopReason.ServerStop);
            }
        }

        private static void StartSessionWithSourceFirst(string url)
        {
            // 先通知业务接源 / 自动挂接导演相机，再启动 WebRTC 协商，避免未挂载画面源即发 Offer
            MVXRSDK.RaisePushStreamStarting(url);
            TryAutoAttachPendingCamera();

            m_PushModule.Start(url);
            if (m_PushModule.State == PushStreamState.Idle)
            {
                ClearAutoAttachedSource("推流启动同步失败");
            }
        }

        private static IEnumerator CooldownStartCoroutine(string url, float waitSeconds, int gen)
        {
            yield return new WaitForSecondsRealtime(waitSeconds);
            if (gen != s_CooldownStartGen || !m_Initialized || m_PushModule == null) yield break;
            s_CooldownStartCoroutine = null;
            s_PendingCooldownUrl = null;
            if (m_PushModule.State != PushStreamState.Idle)
            {
                MVXRSDKLog.Info($"StreamManager: 冷却结束但状态已变为 {m_PushModule.State}，跳过开流");
                yield break;
            }
            StartSessionWithSourceFirst(url);
        }

        private static void CancelPendingCooldownStart()
        {
            s_CooldownStartGen++;
            s_PendingCooldownUrl = null;
            if (s_CooldownStartCoroutine != null)
            {
                MonoSystem.Stop_Coroutine(s_CooldownStartCoroutine);
                s_CooldownStartCoroutine = null;
            }
        }

        /// <summary>
        /// 消费自动接源 pending 相机（SendDirectorRequest camera 重载缓存）。
        /// 时机：会话启动、OnPushStreamStarting 已抛出之后——业务在事件回调里手动接源优先，
        /// 此处发现已有源即放弃（Info，预期行为非告警）。
        /// </summary>
        private static void TryAutoAttachPendingCamera(bool allowHotReplace = false)
        {
            if (!HasValidPendingAutoCamera()) return;
            var cam = s_PendingAutoCamera;
            ClearPendingAutoCamera();   // 一次性消费
            if (ReferenceEquals(cam, null)) return;
            if (cam == null)            // Unity 假 null：pending 期间相机被销毁
            {
                MVXRSDKLog.Warning("StreamManager: pending 自动接源相机已被销毁，放弃自动接源（推黑帧）");
                return;
            }
            if (!cam.gameObject.activeInHierarchy)
            {
                MVXRSDKLog.Warning($"StreamManager: pending 自动接源相机 Camera({cam.name}) 所在节点未激活，放弃自动接源（推黑帧）");
                return;
            }

            if (allowHotReplace && TextureProviderSystem.HasSource)
            {
                // 同 URL 续期切镜：若旧源是 SDK 自动接管的源则一并 Dispose，若旧源是业务手动源则仅 Detach 不 Dispose
                bool disposeOldAuto = s_AutoAttachedSource != null &&
                                      ReferenceEquals(TextureProviderSystem.CurrentSource, s_AutoAttachedSource);
                var hotSource = new CameraStreamSource(cam);
                if (TextureProviderSystem.ReplaceActiveSource(hotSource, disposePrevious: disposeOldAuto))
                {
                    s_AutoAttachedSource = hotSource;
                    MVXRSDKLog.Info($"StreamManager: 同 URL 续期已无缝热切画面源 → Camera({cam.name})");
                }
                return;
            }

            if (TextureProviderSystem.HasSource)
            {
                MVXRSDKLog.Info("StreamManager: 业务已手动接源，自动接源跳过（手动优先）");
                return;
            }
            var autoSource = new CameraStreamSource(cam);
            if (TextureProviderSystem.SwitchSource(autoSource))
            {
                s_AutoAttachedSource = autoSource;
                MVXRSDKLog.Info($"StreamManager: 已自动接源 Camera({cam.name})，停流时自动清除");
            }
        }

        /// <summary>
        /// 清理 SDK 自动接的画面源。同一性比对：只有当前源仍是自动接的那个实例才真正清源——
        /// 相机销毁自保护或业务换源后当前源已不是它，此时只复位记录，不动业务的源。
        /// </summary>
        private static void ClearAutoAttachedSource(string reason)
        {
            if (s_AutoAttachedSource == null) return;
            if (ReferenceEquals(TextureProviderSystem.CurrentSource, s_AutoAttachedSource))
            {
                TextureProviderSystem.ClearSource();
                MVXRSDKLog.Info($"StreamManager: {reason}，自动接的画面源已清除");
            }
            s_AutoAttachedSource = null;
        }

        /// <summary>判断错误码是否值得自动重试——仅运行时可恢复错误（ICE / DTLS / 连接断开），
        /// 不对 4xx 鉴权 / 404 / codec / 无源 等配置类错误重试。</summary>
        private static bool IsRetriableStreamError(MVXRSDKErrorCode code)
        {
            switch (code)
            {
                case MVXRSDKErrorCode.IceConnectionFailed:
                case MVXRSDKErrorCode.DtlsHandshakeFailed:
                case MVXRSDKErrorCode.ConnectionLost:
                case MVXRSDKErrorCode.IceGatheringTimeout:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>OnPushStreamFailed 后调度一次自动重试。重试节奏由 StreamConfig 控制；
        /// 达到上限后停止，等 server 再推 NotifyLive 或业务侧主动触发。
        /// 返回是否真的调度了重试。</summary>
        private static bool ScheduleStreamRetry()
        {
            var delays = StreamConfig.Active.PushStreamRetryDelaysMs;
            if (delays == null || delays.Length == 0)
            {
                MVXRSDKLog.Info("StreamManager: PushStreamRetryDelaysMs 为空，不自动重试");
                return false;
            }
            if (s_RetryAttempts >= delays.Length)
            {
                MVXRSDKLog.Warning($"StreamManager: 推流连续失败 {s_RetryAttempts} 次，自动重试已耗尽，等 server 再推 NotifyLive 或业务侧重启");
                return false;
            }
            int delayMs = delays[s_RetryAttempts];
            int attemptIdx = s_RetryAttempts + 1;
            s_RetryAttempts++;

            CancelStreamRetry();
            int genSnapshot = s_StreamRetryGen;  // capture：协程内对比这个值判断是否已被作废
            MVXRSDKLog.Info($"StreamManager: 调度推流自动重试 attempt={attemptIdx}/{delays.Length} delay={delayMs}ms url={s_LastStreamUrl}");
            s_StreamRetryCoroutine = MonoSystem.Start_Coroutine(StreamRetryCoroutine(delayMs, attemptIdx, delays.Length, genSnapshot));
            return true;
        }

        private static IEnumerator StreamRetryCoroutine(int delayMs, int attemptIdx, int totalAttempts, int gen)
        {
            yield return new WaitForSecondsRealtime(delayMs / 1000f);

            // gen 检查：协程等待期间发生了 NotifyLive(stop) / 新 NotifyLive / UnInitSDK 会 ++gen
            // 任何这些场景下，本协程的 Start 都不应该执行，直接 break。这比靠 s_LastStreamUrl
            // 检查更稳——后者在 yield 之后到 Start 调用之间还有 race 窗口
            if (gen != s_StreamRetryGen)
            {
                MVXRSDKLog.Info($"StreamManager: 推流自动重试取消（gen 已变 {gen}→{s_StreamRetryGen}，已被新 NotifyLive 或 stop 作废）");
                yield break;
            }

            string urlToTry = s_LastStreamUrl;
            if (string.IsNullOrEmpty(urlToTry))
            {
                MVXRSDKLog.Info("StreamManager: 推流自动重试取消（缓存 url 已清空）");
                yield break;
            }
            if (m_PushModule == null || m_PushModule.State != PushStreamState.Idle)
            {
                MVXRSDKLog.Info($"StreamManager: 推流自动重试取消（PushModule.State={m_PushModule?.State}，已有其它路径接管）");
                yield break;
            }

            MVXRSDKLog.Info($"StreamManager: 执行推流自动重试 attempt={attemptIdx}/{totalAttempts} url={urlToTry}");
            // 注：先调 Start 再清 field 顺序很重要，避免 Start 失败时 field 还指向已完成的协程
            m_PushModule.Start(urlToTry);
            s_StreamRetryCoroutine = null;
            // 后续：
            //   - Connected → HandlePushStarted，不会再触发 ScheduleStreamRetry，attempts 在下次 NotifyLive 重置
            //   - Failed → HandlePushFailed → 再次 ScheduleStreamRetry（attempts++，下一档延迟）
        }

        private static void CancelStreamRetry()
        {
            // ++gen 让已 yield 完成、还没到 Start 的协程也会被 gen 检查作废
            s_StreamRetryGen++;
            if (s_StreamRetryCoroutine != null)
            {
                MonoSystem.Stop_Coroutine(s_StreamRetryCoroutine);
                s_StreamRetryCoroutine = null;
            }
        }

        private static void OnSocketReconnectFailed()
        {
            m_PushModule?.HandleSocketReconnectFailed();
        }

        /// <summary>
        /// SC_DIRECTOR_SELECTED 路由：解析 pb 后直接 raise <see cref="MVXRSDK.OnDirectorSelected"/>
        /// 把基本类型透传给业务，不做任何编排。
        /// </summary>
        private static void OnDirectorSelectedPush(int errorCode, byte[] buffer)
        {
            if (errorCode != 0)
            {
                MVXRSDKLog.Warning($"StreamManager: 收到 DirectorSelectedPush errorCode={errorCode}");
                return;
            }
            if (!SocketSystem.TryParse<DirectorSelected>(buffer, out var msg, "Stream.DirectorSelected")) return;
            MVXRSDKLog.Info($"StreamManager: 收到 DirectorSelected deviceId={msg.DeviceId} isPrimary={msg.IsPrimary} slot={msg.Slot} duration={msg.DurationSec}");
            MVXRSDK.RaiseDirectorSelected(msg.DeviceId, msg.IsPrimary, msg.Slot, msg.DurationSec);
        }

        // === Module 事件 → Facade event + EventSystem 转发 ===

        private static void HandlePushStarted(string streamServerIp)
        {
            EventSystem.EventTrigger(MVXRSDKEventType.PUSH_STREAM_STARTED, streamServerIp);
            MVXRSDK.RaisePushStreamStarted(streamServerIp);
        }

        private static void HandlePushStopped(StreamStopReason reason)
        {
            s_LastStopRealtime = Time.realtimeSinceStartup;
            // 停流后清空 stats 快照，避免业务侧拿到陈旧数据
            s_LatestStats = null;
            // 谁接的谁清：SDK 自动接的源停流时自动清除；业务手动接的由业务自清
            ClearAutoAttachedSource("停流");
            EventSystem.EventTrigger(MVXRSDKEventType.PUSH_STREAM_STOPPED, reason);
            MVXRSDK.RaisePushStreamStopped(reason);
        }

        private static void HandlePushStats(StreamStats stats)
        {
            s_LatestStats = stats;
            MVXRSDK.RaisePushStreamStats(stats);
        }

        private static void HandlePushFailed(MVXRSDKErrorCode code, string msg)
        {
            s_LastStopRealtime = Time.realtimeSinceStartup;
            EventSystem.EventTrigger(MVXRSDKEventType.PUSH_STREAM_FAILED, code, msg);
            MVXRSDK.RaisePushStreamFailed(code, msg);

            // 仅对可恢复运行时错误自动重试，且需有缓存 URL（说明上一次是真有 NotifyLive 触发过）
            bool willRetry = false;
            if (IsRetriableStreamError(code) && !string.IsNullOrEmpty(s_LastStreamUrl))
            {
                willRetry = ScheduleStreamRetry();
            }
            // 失败终态（不再重试）：自动接的源没有后续会话可服务，清掉避免相机白渲染
            if (!willRetry)
            {
                ClearAutoAttachedSource("推流失败且不再重试");
            }
        }

        private static void HandleRecordResult(MVXRSDKErrorCode code, string errorMsg)
        {
            EventSystem.EventTrigger(MVXRSDKEventType.RECORD_RESULT, code, errorMsg);
            MVXRSDK.RaiseRecordResult(code, errorMsg);
        }

        // === Debug 入口：模拟一条 NotifyLive，供脱离中控的离线/直连测试使用 ===

        /// <summary>
        /// 模拟一条 NotifyLive 走真业务链路（绕开 SocketSystem），供 Offline / 手测场景使用。
        /// 前置条件：SDK 已 InitMVXRSDK（PushModule 已构造、画面源已 SetStreamCamera/SetStreamSource）。
        /// 走真 WHIP POST + WebRTC 协商；事件链路与正式 NotifyLive 完全一致。
        /// </summary>
        internal static void Debug_SimulateNotifyLive(string streamServerIp, bool start)
        {
            MVXRSDKLog.Info($"[Debug] 模拟 NotifyLive start={start} url={streamServerIp} → 走真链路");
            ApplyNotifyLive(streamServerIp, start);
        }
    }
}
