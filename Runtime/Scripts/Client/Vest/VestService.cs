using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace MyVerseXRSDK
{
    /// <summary>
    /// 人体空间触觉马甲域服务：全自动托管中控设备绑定、蓝牙权限、扫描重连、硬件节流与退出解绑；
    /// 对外仅暴露人体空间受击（PlayHit）、触觉资产播放（Play）与归一化冲量（SendImpulse）三类直觉接口。
    /// </summary>
    public sealed class VestService : IDisposable
    {
        private const string VestApiPath = "/v1/open/api/vest?id=";
        private const float DefaultHitDurationSeconds = 0.2f;

        private readonly SdkRuntimeContext context;
        private readonly Func<string> controlServerBaseUrl;
        private readonly IHttpRequestRunner http;
        private readonly IVestBackend backend;
        private readonly Func<double> nowSeconds;
        private readonly Action<string> sendUnbindRequest;
        private readonly VestOptions options;
        private readonly VestPulseScheduler scheduler;

        private IDisposable pendingHttp;
        private long generation;
        private double nextPollAt;
        private double lastConnectAttemptAt = -999d;
        private string lastKnownControlUrl = string.Empty;
        private string targetVestName = string.Empty;
        private string pairedVestName = string.Empty;
        private bool active;
        private bool requestPending;
        private bool scanningStarted;
        private bool unavailableReported;
        private bool everReportedBinding;
        private bool disposed;

        /// <summary>当前马甲功能是否已启用（创建时 EnableVest=true 自动开启，或运行期通过 SetEnabled 动态切换）。</summary>
        public bool IsEnabled => active && !disposed && !context.IsClosing && !context.IsDisposed;

        /// <summary>当前马甲连接状态只读快照。</summary>
        public VestSnapshot Current { get; private set; } = new VestSnapshot(VestConnectionState.Disabled, string.Empty, string.Empty, 0);

        /// <summary>最近一次配对或蓝牙可用性错误。</summary>
        public SdkResult LastError { get; private set; } = SdkResult.Ok;

        /// <summary>马甲连接状态变化事件。</summary>
        public event Action<VestSnapshot> Changed;

        /// <summary>中控配对或设备可用性告警事件。</summary>
        public event Action<SdkResult> Error;

        internal int PendingStepCount => scheduler.PendingCount;

#if UNITY_EDITOR
        internal static Func<string, bool> EditorPreviewSink { get; set; }
#endif

        internal VestService(
            SdkRuntimeContext context,
            Func<string> controlServerBaseUrl,
            IHttpRequestRunner http,
            IVestBackend backend = null,
            Func<double> nowSeconds = null,
            Action<string> sendUnbindRequest = null)
        {
            this.context = context;
            this.controlServerBaseUrl = controlServerBaseUrl;
            this.http = http;
            options = context.Options.Vest;
            this.nowSeconds = nowSeconds ?? (() => Time.realtimeSinceStartupAsDouble);
            this.backend = backend ?? CreateDefaultBackend(context.Log);
            this.sendUnbindRequest = sendUnbindRequest ?? SendBestEffortUnbindGet;
            scheduler = new VestPulseScheduler(this.nowSeconds, options.MinimumWriteIntervalSeconds, options.MaximumQueuedSteps);
        }

        /// <summary>
        /// 运行期动态开启或关闭触觉马甲（例如游戏设置菜单中的“触觉马甲”开关）。
        /// 关闭时立即停止排队震动、断开蓝牙连接并向中控上报解绑。
        /// </summary>
        public SdkResult SetEnabled(bool enabled)
        {
            context.EnsureAlive();
            if (!enabled)
            {
                StopInternal(notifyControlUnbind: true);
                return SdkResult.Ok;
            }
            if (!context.IsRunning)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidState, "请先调用 client.Start() 启动客户端后再开启马甲模块");
            }
            StartInternal();
            return SdkResult.Ok;
        }

        /// <summary>根据穿戴者朝向、穿戴者世界坐标与伤害来源世界坐标解算受击身体方位（重叠或垂直落点回退 WholeBody）。</summary>
        public static VestRegion ResolveHitRegion(Vector3 wearerForward, Vector3 wearerPosition, Vector3 hitSourceWorldPosition) =>
            VestTopology.ResolveHitRegion(wearerForward, wearerPosition, hitSourceWorldPosition);

        /// <summary>
        /// 空间定向受击：传入穿戴者 Transform 与伤害来源世界坐标，自动解算受击身体一侧并触发震动。
        /// 玩家未穿戴马甲时安全静默返回 NotConnected，不抛异常、不刷屏报错。
        /// </summary>
        public SdkResult PlayHit(
            Transform wearer,
            Vector3 hitSourceWorldPosition,
            VestStrength strength = VestStrength.Medium,
            float durationSeconds = DefaultHitDurationSeconds)
        {
            context.EnsureAlive();
            if (wearer == null)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, "穿戴者 Transform 不能为空");
            }
            VestRegion hitRegion = VestTopology.ResolveHitRegion(wearer.forward, wearer.position, hitSourceWorldPosition);
            return SendImpulse(hitRegion, VestHapticStep.ResolveAmplitude(strength), durationSeconds, VestEnvelope.Constant);
        }

        /// <summary>
        /// 使用自定义触觉资产（VestHapticClip）响应空间定向受击：复用资产配置的节奏与包络，自动把作用部位重定向到受击一侧。
        /// </summary>
        public SdkResult PlayHit(Transform wearer, Vector3 hitSourceWorldPosition, VestHapticClip clip)
        {
            context.EnsureAlive();
            if (wearer == null)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, "穿戴者 Transform 不能为空");
            }
            if (clip == null)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, "触觉资产 VestHapticClip 不能为空");
            }
            VestRegion hitRegion = VestTopology.ResolveHitRegion(wearer.forward, wearer.position, hitSourceWorldPosition);
            return Play(clip, hitRegion);
        }

        /// <summary>播放触觉资产（按资产配置的默认身体区域与分段节奏执行）。</summary>
        public SdkResult Play(VestHapticClip clip)
        {
            context.EnsureAlive();
            if (clip == null)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, "触觉资产 VestHapticClip 不能为空");
            }
            return PlaySequence(clip.CaptureSteps(), clip.region);
        }

        /// <summary>在指定身体区域上播放触觉资产（覆盖资产的默认部位）。</summary>
        public SdkResult Play(VestHapticClip clip, VestRegion regionOverride)
        {
            context.EnsureAlive();
            if (clip == null)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, "触觉资产 VestHapticClip 不能为空");
            }
            return PlaySequence(clip.CaptureSteps(), regionOverride);
        }

        /// <summary>在指定身体区域排队播放多段触觉时间轴序列（支持 Vibrate 与 Pause 步骤）。</summary>
        public SdkResult PlaySequence(IReadOnlyList<VestHapticStep> steps, VestRegion region = VestRegion.WholeBody)
        {
            context.EnsureAlive();
            if (!VestTopology.IsValidRegion(region))
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, "无效的人体躯干区域枚举值");
            }
            if (steps == null || steps.Count == 0)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, "触觉片段序列不能为空");
            }
            var ready = CheckPlaybackReady();
            if (!ready.Success) return ready;

            var result = scheduler.EnqueueSequence(VestTopology.GetRegionMotors(region), steps);
            if (result.Success) TickScheduler();
            return result;
        }

        /// <summary>
        /// 向指定身体区域发送一次归一化触觉冲量（对齐 Unity XR SendHapticImpulse：amplitude 范围 0~1，时长单位为秒）。
        /// </summary>
        public SdkResult SendImpulse(
            VestRegion region,
            float amplitude,
            float durationSeconds,
            VestEnvelope envelope = VestEnvelope.Constant)
        {
            context.EnsureAlive();
            if (!VestTopology.IsValidRegion(region))
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, "无效的人体躯干区域枚举值");
            }
            if (float.IsNaN(amplitude) || float.IsInfinity(amplitude) || amplitude <= 0f || amplitude > 1f)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, "触觉强度 amplitude 必须在 (0, 1] 范围内");
            }
            if (float.IsNaN(durationSeconds) || float.IsInfinity(durationSeconds) || durationSeconds <= 0f)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, "触觉时长 durationSeconds 必须为正数（秒）");
            }
            var ready = CheckPlaybackReady();
            if (!ready.Success) return ready;

            var step = VestHapticStep.Vibrate(durationSeconds, amplitude, envelope);
            var result = scheduler.EnqueueImpulse(VestTopology.GetRegionMotors(region), step);
            if (result.Success) TickScheduler();
            return result;
        }

        /// <summary>按语义强度档位向指定身体区域发送一次触觉冲量。</summary>
        public SdkResult SendImpulse(
            VestRegion region,
            VestStrength strength = VestStrength.Medium,
            float durationSeconds = DefaultHitDurationSeconds,
            VestEnvelope envelope = VestEnvelope.Constant) =>
            SendImpulse(region, VestHapticStep.ResolveAmplitude(strength), durationSeconds, envelope);

        /// <summary>立即清空尚未发送到硬件的排队触觉序列（如角色死亡、退出关卡时调用）。</summary>
        public void StopAllPulses()
        {
            context.EnsureAlive();
            scheduler.Clear();
        }

        internal SdkResult ConnectLocalPlayer(string webSocketUrl = null)
        {
            context.EnsureAlive();
            if (!IsEnabled)
            {
                return SdkResult.Fail(SdkErrorCode.Unavailable, "马甲模块尚未启用");
            }
            if (backend.IsHardwareBle)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidState, "Android 真机蓝牙模式下不支持桌面调试连接");
            }
            string endpoint = string.IsNullOrWhiteSpace(webSocketUrl) ? options.LocalPlayerWebSocketUrl : webSocketUrl.Trim();
            try
            {
                VestOptions.ValidateWebSocketUrl(endpoint, nameof(webSocketUrl));
            }
            catch (ArgumentException exception)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, exception.Message);
            }
            if (!backend.Connect(endpoint))
            {
                string reason = string.IsNullOrEmpty(backend.LastError) ? "无法连接本机 TrueGear Player" : backend.LastError;
                return SdkResult.Fail(SdkErrorCode.TransportFailed, reason);
            }
            RefreshNonBleSnapshot();
            return SdkResult.Ok;
        }

        internal void DisconnectLocalPlayer()
        {
            context.EnsureAlive();
            if (backend.IsHardwareBle) return;
            scheduler.Clear();
            backend.Disconnect();
            if (IsEnabled) RefreshNonBleSnapshot();
        }

        internal void StartInternal()
        {
            if (active || disposed || context.IsClosing || context.IsDisposed) return;
            active = true;
            ++generation;
            requestPending = false;
            scanningStarted = false;
            unavailableReported = false;
            everReportedBinding = false;
            targetVestName = string.Empty;
            pairedVestName = string.Empty;
            lastConnectAttemptAt = -999d;
            nextPollAt = nowSeconds();
            UpdateSnapshot(new VestSnapshot(VestConnectionState.WaitingForAssignment, string.Empty, string.Empty, 0));
        }

        internal void Tick()
        {
            if (!IsEnabled) return;
            backend.Tick();
            if (backend.IsHardwareBle) DriveBlePairing();
            else RefreshNonBleSnapshot();
            PollControlServerIfDue();
            TickScheduler();
        }

        public void Dispose()
        {
            if (disposed) return;
            StopInternal(notifyControlUnbind: true);
            disposed = true;
            http.Dispose();
            backend.Dispose();
        }

        private static IVestBackend CreateDefaultBackend(SdkLogger log)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return new AndroidBleVestBackend(log);
#elif UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            return new LocalPlayerVestBackend();
#else
            return new NoopVestBackend();
#endif
        }

        private SdkResult CheckPlaybackReady()
        {
            if (!IsEnabled)
            {
                return SdkResult.Fail(SdkErrorCode.Unavailable, "马甲模块未启用，请设置 SdkOptions.EnableVest = true 或调用 client.Vest.SetEnabled(true)");
            }
            if (!HasActiveOutputChannel())
            {
                return SdkResult.Fail(SdkErrorCode.NotConnected, "当前未连接触觉马甲");
            }
            return SdkResult.Ok;
        }

        private bool HasActiveOutputChannel()
        {
            if (backend.IsConnected) return true;
#if UNITY_EDITOR
            return EditorPreviewSink != null;
#else
            return false;
#endif
        }

        private void TickScheduler()
        {
            scheduler.Tick((effect, json) =>
            {
                if (backend.IsConnected)
                {
                    return backend.TrySendEffect(effect, json, out _);
                }
#if UNITY_EDITOR
                var sink = EditorPreviewSink;
                if (sink != null) return sink(json);
#endif
                return false;
            });
        }

        private void PollControlServerIfDue()
        {
            if (requestPending) return;
            string baseUrl = controlServerBaseUrl?.Invoke();
            if (string.IsNullOrWhiteSpace(baseUrl)) return;
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return;
            }
            lastKnownControlUrl = baseUrl.TrimEnd('/');
            double now = nowSeconds();
            if (now < nextPollAt) return;

            int reportedStatus = ComputeReportedControlStatus();
            if (reportedStatus != 0) everReportedBinding = true;
            string url = lastKnownControlUrl + VestApiPath + Uri.EscapeDataString(context.Options.DeviceId) + "&status=" + reportedStatus;
            long capturedGeneration = generation;
            requestPending = true;
            pendingHttp = http.Begin("GET", url, null, reply => OnPollCompleted(capturedGeneration, reply));
        }

        private void OnPollCompleted(long capturedGeneration, HttpReply reply)
        {
            if (!IsEnabled || capturedGeneration != generation) return;
            requestPending = false;
            pendingHttp = null;
            if (!reply.Result.Success)
            {
                nextPollAt = nowSeconds() + options.ErrorRetryIntervalSeconds;
                ReportError(reply.Result);
                return;
            }
            try
            {
                var response = JObject.Parse(reply.Body);
                var codeToken = response["Code"] ?? response["code"];
                if (codeToken == null || codeToken.Type != JTokenType.Integer)
                {
                    nextPollAt = nowSeconds() + options.ErrorRetryIntervalSeconds;
                    ReportError(SdkResult.Fail(SdkErrorCode.InvalidResponse, "马甲配对响应缺少整数 Code 字段"));
                    return;
                }
                if (codeToken.Value<int>() != 0)
                {
                    nextPollAt = nowSeconds() + options.ErrorRetryIntervalSeconds;
                    ReportError(SdkResult.Fail(SdkErrorCode.RemoteRejected, "中控拒绝马甲配对查询"));
                    return;
                }
                string assignedVestName = ExtractVestId(response["Data"] ?? response["data"]);
                nextPollAt = nowSeconds() + options.PollIntervalSeconds;
                ApplyAssignedVest(assignedVestName);
            }
            catch (Exception exception)
            {
                nextPollAt = nowSeconds() + options.ErrorRetryIntervalSeconds;
                ReportError(SdkResult.Fail(SdkErrorCode.InvalidResponse, "马甲配对响应解析失败：" + exception.Message));
            }
        }

        private static string ExtractVestId(JToken dataToken)
        {
            if (!(dataToken is JObject dataObj)) return string.Empty;
            var idToken = dataObj["Id"] ?? dataObj["id"];
            if (idToken == null || idToken.Type == JTokenType.Null) return string.Empty;
            if (idToken.Type != JTokenType.String && idToken.Type != JTokenType.Integer) return string.Empty;
            string value = idToken.ToString().Trim();
            return string.IsNullOrWhiteSpace(value) ? string.Empty : value;
        }

        private void ApplyAssignedVest(string assignedVestName)
        {
            if (string.IsNullOrEmpty(assignedVestName))
            {
                if (!string.IsNullOrEmpty(targetVestName))
                {
                    targetVestName = string.Empty;
                    pairedVestName = string.Empty;
                    scanningStarted = false;
                    unavailableReported = false;
                    scheduler.Clear();
                    if (backend.IsHardwareBle) backend.Disconnect();
                }
                if (backend.IsHardwareBle)
                {
                    UpdateSnapshot(new VestSnapshot(VestConnectionState.WaitingForAssignment, string.Empty, string.Empty, 0));
                }
                else
                {
                    RefreshNonBleSnapshot();
                }
                return;
            }

            bool targetChanged = !string.Equals(targetVestName, assignedVestName, StringComparison.Ordinal);
            if (targetChanged)
            {
                if (backend.IsHardwareBle && (backend.IsConnected || backend.IsConnecting || scanningStarted || !string.IsNullOrEmpty(pairedVestName)))
                {
                    scheduler.Clear();
                    backend.Disconnect();
                }
                targetVestName = assignedVestName;
                pairedVestName = string.Empty;
                scanningStarted = false;
                unavailableReported = false;
                lastConnectAttemptAt = -999d;
                nextPollAt = nowSeconds();
            }

            if (backend.IsHardwareBle) DriveBlePairing();
            else RefreshNonBleSnapshot();
        }

        private void DriveBlePairing()
        {
            if (string.IsNullOrEmpty(targetVestName))
            {
                UpdateSnapshot(new VestSnapshot(VestConnectionState.WaitingForAssignment, string.Empty, string.Empty, 0));
                return;
            }

            int previousReported = Current.ReportedControlStatus;
            if (backend.IsConnected && string.Equals(pairedVestName, targetVestName, StringComparison.Ordinal))
            {
                unavailableReported = false;
                UpdateSnapshot(new VestSnapshot(VestConnectionState.Connected, targetVestName, backend.ConnectedAddress, 1));
                if (previousReported != 1) nextPollAt = nowSeconds();
                return;
            }

            if (previousReported == 1)
            {
                scanningStarted = false;
                nextPollAt = nowSeconds();
            }

            var availability = backend.CheckAvailability(out string reason);
            if (availability == VestBackendAvailability.PermissionRequired)
            {
                backend.RequestPermissions();
                UpdateSnapshot(new VestSnapshot(VestConnectionState.RequestingPermission, targetVestName, string.Empty, 2));
                return;
            }
            if (availability != VestBackendAvailability.Ready)
            {
                UpdateSnapshot(new VestSnapshot(VestConnectionState.Unavailable, targetVestName, string.Empty, 2));
                if (!unavailableReported)
                {
                    unavailableReported = true;
                    ReportError(SdkResult.Fail(SdkErrorCode.Unavailable, string.IsNullOrEmpty(reason) ? "马甲蓝牙不可用" : reason));
                }
                return;
            }
            unavailableReported = false;

            double now = nowSeconds();
            if (backend.IsConnecting && (now - lastConnectAttemptAt) < options.ConnectRetryIntervalSeconds)
            {
                UpdateSnapshot(new VestSnapshot(VestConnectionState.Connecting, targetVestName, backend.ConnectedAddress, 2));
                return;
            }

            if (!scanningStarted) scanningStarted = backend.StartScanning();
            var devices = backend.GetDiscoveredDevices();
            for (int i = 0; i < devices.Count; i++)
            {
                var device = devices[i];
                if (!string.Equals(device.Name, targetVestName, StringComparison.Ordinal)) continue;
                scanningStarted = false;
                lastConnectAttemptAt = now;
                pairedVestName = targetVestName;
                if (backend.Connect(device.Address))
                {
                    UpdateSnapshot(new VestSnapshot(VestConnectionState.Connecting, targetVestName, device.Address, 2));
                    return;
                }
            }
            UpdateSnapshot(new VestSnapshot(VestConnectionState.Scanning, targetVestName, string.Empty, 2));
        }

        private void RefreshNonBleSnapshot()
        {
            int previousReported = Current.ReportedControlStatus;
            int status = ComputeReportedControlStatus();
            if (previousReported != status && !string.IsNullOrEmpty(targetVestName))
            {
                nextPollAt = nowSeconds();
            }
            if (backend.IsConnected)
            {
                UpdateSnapshot(new VestSnapshot(VestConnectionState.Connected, targetVestName, backend.ConnectedAddress, status));
                return;
            }
#if UNITY_EDITOR
            if (EditorPreviewSink != null)
            {
                UpdateSnapshot(new VestSnapshot(VestConnectionState.Connected, targetVestName, "editor-preview", status));
                return;
            }
#endif
            if (backend.IsConnecting)
            {
                UpdateSnapshot(new VestSnapshot(VestConnectionState.Connecting, targetVestName, backend.ConnectedAddress, status));
                return;
            }
            // 非 BLE 平台且未建立本机 TrueGear Player 预览连接时，已获中控分配不伪报 Connecting，如实标为 Unavailable。
            var state = string.IsNullOrEmpty(targetVestName)
                ? VestConnectionState.WaitingForAssignment
                : VestConnectionState.Unavailable;
            UpdateSnapshot(new VestSnapshot(state, targetVestName, string.Empty, status));
        }

        private int ComputeReportedControlStatus()
        {
            if (string.IsNullOrEmpty(targetVestName)) return 0;
            if (backend.IsHardwareBle)
            {
                return backend.IsConnected && string.Equals(pairedVestName, targetVestName, StringComparison.Ordinal) ? 1 : 2;
            }
            return HasActiveOutputChannel() ? 1 : 2;
        }

        private void StopInternal(bool notifyControlUnbind)
        {
            if (!active) return;
            bool shouldUnbind = notifyControlUnbind && !string.IsNullOrEmpty(lastKnownControlUrl) &&
                                (everReportedBinding || !string.IsNullOrEmpty(targetVestName));
            string unbindBaseUrl = lastKnownControlUrl;

            active = false;
            ++generation;
            requestPending = false;
            pendingHttp?.Dispose();
            pendingHttp = null;
            scanningStarted = false;
            unavailableReported = false;
            everReportedBinding = false;
            targetVestName = string.Empty;
            pairedVestName = string.Empty;
            scheduler.Clear();
            backend.Disconnect();
            UpdateSnapshot(new VestSnapshot(VestConnectionState.Disabled, string.Empty, string.Empty, 0));

            if (shouldUnbind)
            {
                string url = unbindBaseUrl + VestApiPath + Uri.EscapeDataString(context.Options.DeviceId) + "&status=0";
                try { sendUnbindRequest?.Invoke(url); }
                catch (Exception exception) { context.Log.Exception("Vest", exception); }
            }
        }

        private static void SendBestEffortUnbindGet(string url)
        {
            var request = UnityWebRequest.Get(url);
            request.timeout = 3;
            var operation = request.SendWebRequest();
            operation.completed += _ => request.Dispose();
        }

        private void UpdateSnapshot(VestSnapshot next)
        {
            if (Current.Equals(next)) return;
            Current = next;
            var handlers = Changed;
            if (handlers == null) return;
            foreach (Action<VestSnapshot> handler in handlers.GetInvocationList())
            {
                try { handler(next); }
                catch (Exception exception) { context.Log.Exception("Vest", exception); }
            }
        }

        private void ReportError(SdkResult failure)
        {
            LastError = failure;
            context.Diagnostics.Report("Vest", failure);
            var handlers = Error;
            if (handlers == null) return;
            foreach (Action<SdkResult> handler in handlers.GetInvocationList())
            {
                try { handler(failure); }
                catch (Exception exception) { context.Log.Exception("Vest", exception); }
            }
        }
    }
}
