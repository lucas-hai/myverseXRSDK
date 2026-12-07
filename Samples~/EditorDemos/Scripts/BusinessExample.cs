using System;
using UnityEngine;

namespace MyVerseXRSDK.EditorDemos
{
    /// <summary>业务接入：准入通知和独立远端录制命令；不把请求受理当业务完成。</summary>
    public sealed class BusinessExample : MonoBehaviour
    {
        public string deviceId = "editor-business";
        [Header("中控接入（进入Play自动连接）")]
        public ControlConnectionMode connectionMode = ControlConnectionMode.ControlServer;
        public string controlServerUrl = "";
        [Header("独立远端录制命令")]
        [Tooltip("录制目标类型：Device 为头显设备，Camera 为房间真实摄像头。")]
        public RecordingTargetKind recordingTargetKind = RecordingTargetKind.Device;
        [Tooltip("录制目标标识：Device 留空时默认使用本机 deviceId；Camera 填房间摄像头编号（如 1）。")]
        public string recordingTargetId = "";
        [Min(1), Tooltip("录制时长（秒），服务端到时自动停止。")]
        public int recordingDurationSeconds = 10;
        [Tooltip("可选录制文件名（如 boss_closeup.mp4），留空不指定。")]
        public string recordingFileName = "";
        [Header("真实摄像头云台可选参数（不勾选则不传，保持原地直接录）")]
        [Tooltip("勾选后随请求附带下方云台机位编号 Preset。")]
        public bool useRecordingPreset;
        [Range(0, 254), Tooltip("录前要转去的机位编号（0–254，0 为初始 #0 正中心）。")]
        public int recordingPreset = 1;
        [Tooltip("勾选后随请求附带下方延迟开录参数 Delay Seconds。")]
        public bool useRecordingDelay;
        [Tooltip("发出转位指令后多久开始录制：0 同时开录，>0 延迟秒数，-1 播控自动检测电机停稳瞬间开录。")]
        public double recordingDelaySeconds = -1d;
        [Tooltip("勾选后随请求附带下方录完归位开关 Reset After。")]
        public bool useRecordingResetAfter;
        [Tooltip("本段采集完后是否自动归位回 #0 场地正中心（勾选上方开关时显式 false 也会透传）。")]
        public bool recordingResetAfter = true;
        public SdkClient Client { get; private set; }
        public OperationHandle LastOperation { get; private set; }

        private void Start()
        {
            if (Client == null) ConnectFromInspector();
        }
        [ContextMenu("SDK/连接中控")]
        private void ConnectFromInspector()
        {
            if (!DemoConsole.RequirePlay(this)) return;
            DemoConsole.Result(this, "启动", StartClient());
        }

        /// <summary>创建真实中控客户端并订阅准入；不启用推流，不自动录制或扣费。</summary>
        public SdkResult StartClient()
        {
            if (Client != null) return SdkResult.Fail(SdkErrorCode.Busy, "等待旧客户端释放");
            var options = new SdkOptions
            {
                DeviceId = deviceId,
                Session = new SessionOptions { Mode = connectionMode == ControlConnectionMode.Directory ? SessionConnectionMode.Directory : SessionConnectionMode.ControlServer, ControlServerUrl = controlServerUrl },
                Spatial = new SpatialOptions { Mode = SpatialMode.Disabled, ShowObstacles = false, ShowFloor = false },
                Devices = new DeviceOptions { ReportingEnabled = false, AvatarsEnabled = false },
                ShowNetworkFailureHud = false
            };
            try { Client = MVXRSDK.Create(options); }
            catch (ArgumentException) { return SdkResult.Fail(SdkErrorCode.InvalidArgument, "检查输入配置"); }
            catch (InvalidOperationException) { return SdkResult.Fail(SdkErrorCode.Busy, "已有其他活动客户端"); }
            Client.Admission.StartRequested += OnAdmission;
            var result = Client.Start();
            if (!result.Success) Shutdown();
            return result;
        }
        private void OnAdmission(GameStartRequest request) => Debug.Log("收到准入通知：" + request.Source + "。业务自行决定开局，不自动扣费。", this);
        private bool CanSend()
        {
            // 示例只有一个取消入口，保留唯一在途句柄，拒绝后续点击覆盖它。
            if (LastOperation != null && !LastOperation.IsCompleted)
            { Debug.Log("已有命令等待结果，请先等待或取消本地等待。", this); return false; }
            if (Client != null && Client.State == SdkClientState.Running) return true;
            Debug.Log("请先启动客户端；业务命令只在显式调用时发送。", this); return false;
        }
        /// <summary>显式请求目标远端限时录制；成功不代表文件完成，在途时返回null。</summary>
        public OperationHandle StartRecording()
        {
            if (!CanSend()) return null;
            var owner = Client;
            LastOperation = Client.Recording.Start(BuildRecordingRequest(), result => OnResult(owner, result));
            return LastOperation;
        }
        private RecordingRequest BuildRecordingRequest()
        {
            string targetId = string.IsNullOrWhiteSpace(recordingTargetId) && recordingTargetKind == RecordingTargetKind.Device
                ? deviceId
                : recordingTargetId;
            return new RecordingRequest
            {
                TargetKind = recordingTargetKind,
                TargetId = targetId,
                DurationSeconds = recordingDurationSeconds,
                FileName = string.IsNullOrWhiteSpace(recordingFileName) ? null : recordingFileName,
                Preset = useRecordingPreset ? recordingPreset : (int?)null,
                DelaySeconds = useRecordingDelay ? recordingDelaySeconds : (double?)null,
                ResetAfter = useRecordingResetAfter ? recordingResetAfter : (bool?)null
            };
        }
        private void OnResult(SdkClient owner, OperationResult result)
        {
            if (this == null || !ReferenceEquals(Client, owner)) return;
            string message = $"请求#{result.RequestId}：{result.Result.Code}；缓存={result.WasCached}；远端结果未知={result.RemoteOutcomeUnknown}。受理不代表录制文件已生成，未知结果不自动重试。";
            if (result.Success) Debug.Log(message, this);
            else Debug.LogWarning(message, this);
        }
        /// <summary>异步释放客户端和在途本地等待；完成前保留旧客户端引用。</summary>
        [ContextMenu("SDK/关闭连接")]
        public void Shutdown()
        {
            var closing = Client;
            if (closing == null || closing.State == SdkClientState.Stopping) return;
            closing.Admission.StartRequested -= OnAdmission;
            closing.Shutdown(result => { if (ReferenceEquals(Client, closing)) Client = null; LastOperation = null; DemoConsole.Result(this, "关闭", result); });
        }
        [ContextMenu("业务/按配置发起远端录制")]
        private void RecordFromMenu() => StartRecording();
        /// <summary>仅取消本地等待，不撤回远端已执行的命令。</summary>
        [ContextMenu("业务/取消本地等待")]
        public void CancelWait() => LastOperation?.Cancel();

        private void OnDestroy()
        {
            if (Client != null) { Client.Admission.StartRequested -= OnAdmission; Client.Dispose(); }
        }
    }
}
