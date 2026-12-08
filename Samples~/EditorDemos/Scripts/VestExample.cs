using System;
using UnityEngine;

namespace MyVerseXRSDK.EditorDemos
{
    /// <summary>
    /// 触觉马甲接入示例：展示一键开启马甲自动配对，以及空间定向受击（PlayHit）、
    /// 触觉资产播放（Play VestHapticClip）和归一化冲量（SendImpulse）三类零魔数业务接口。
    /// </summary>
    public sealed class VestExample : MonoBehaviour
    {
        public string deviceId = "editor-vest";
        [Header("中控接入（进入Play自动连接并托管马甲配对）")]
        public ControlConnectionMode connectionMode = ControlConnectionMode.ControlServer;
        public string controlServerUrl = "";

        [Header("1. 空间定向受击（传穿戴者 Transform 与伤害来源世界坐标）")]
        public VestStrength hitStrength = VestStrength.Medium;
        [Tooltip("模拟伤害来源的世界坐标；SDK 自动相对于本节点位置与朝向解算受击身体一侧。")]
        public Vector3 simulatedHitSourcePosition = new Vector3(1f, 0f, 1f);

        [Header("2. 触觉资产播放（策划在 Inspector 可视化调优并支持本机一键试听）")]
        [Tooltip("示例预设左胸双跳心跳资产；也可新建 MyVerse XR SDK -> Vest Haptic Clip 替换。")]
        public VestHapticClip hapticClip;

        [Header("3. 动态归一化冲量（0~1 强度 + 秒）")]
        public VestRegion impulseRegion = VestRegion.LeftChest;
        [Range(0.05f, 1f), Tooltip("归一化震动强度（0~1）。")]
        public float impulseAmplitude = 0.6f;
        [Range(0.05f, 3f), Tooltip("震动持续时间（秒）。")]
        public float impulseDurationSeconds = 0.2f;

        public SdkClient Client { get; private set; }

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

        /// <summary>创建启用触觉马甲托管的客户端；连接、权限与重连在后台自动进行，不自动触发震动。</summary>
        public SdkResult StartClient()
        {
            if (Client != null) return SdkResult.Fail(SdkErrorCode.Busy, "等待旧客户端释放");
            var options = new SdkOptions
            {
                DeviceId = deviceId,
                EnableVest = true,
                Session = new SessionOptions
                {
                    Mode = connectionMode == ControlConnectionMode.Directory
                        ? SessionConnectionMode.Directory
                        : SessionConnectionMode.ControlServer,
                    ControlServerUrl = controlServerUrl
                },
                Spatial = new SpatialOptions { Mode = SpatialMode.Disabled, ShowObstacles = false, ShowFloor = false },
                Devices = new DeviceOptions { ReportingEnabled = false, AvatarsEnabled = false },
                ShowNetworkFailureHud = false
            };
            try
            {
                Client = MVXRSDK.Create(options);
            }
            catch (ArgumentException)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, "检查设备标识、接入模式与中控地址");
            }
            catch (InvalidOperationException)
            {
                return SdkResult.Fail(SdkErrorCode.Busy, "已有其他活动客户端");
            }

            Client.Vest.Changed += OnVestChanged;
            Client.Vest.Error += OnVestError;
            var result = Client.Start();
            if (!result.Success) Shutdown();
            return result;
        }

        /// <summary>按当前节点位姿与模拟攻击源世界坐标触发一次空间定向受击。</summary>
        public SdkResult TriggerSpatialHit()
        {
            if (!EnsureRunningClient()) return SdkResult.Fail(SdkErrorCode.InvalidState, "客户端尚未运行");
            VestRegion resolved = VestService.ResolveHitRegion(transform.forward, transform.position, simulatedHitSourcePosition);
            Debug.Log($"模拟攻击源 {simulatedHitSourcePosition} 解算受击身体方位：{resolved}", this);
            return Client.Vest.PlayHit(transform, simulatedHitSourcePosition, hitStrength);
        }

        /// <summary>播放 Inspector 绑定的 VestHapticClip 触觉资产。</summary>
        public SdkResult TriggerClip()
        {
            if (!EnsureRunningClient()) return SdkResult.Fail(SdkErrorCode.InvalidState, "客户端尚未运行");
            if (hapticClip == null) return SdkResult.Fail(SdkErrorCode.InvalidArgument, "请先在 Inspector 指定 VestHapticClip 触觉资产");
            return Client.Vest.Play(hapticClip);
        }

        /// <summary>按配置的身体部位发送一次归一化触觉冲量。</summary>
        public SdkResult TriggerImpulse()
        {
            if (!EnsureRunningClient()) return SdkResult.Fail(SdkErrorCode.InvalidState, "客户端尚未运行");
            return Client.Vest.SendImpulse(impulseRegion, impulseAmplitude, impulseDurationSeconds);
        }

        [ContextMenu("马甲/查询当前连接状态")]
        public void LogVestStatus()
        {
            if (!EnsureRunningClient()) return;
            var snapshot = Client.Vest.Current;
            Debug.Log($"马甲状态：{snapshot.State}；目标马甲={snapshot.TargetVestName}；已就绪={snapshot.IsConnected}", this);
        }

        [ContextMenu("马甲/触发空间定向受击")]
        private void TriggerHitFromMenu()
        {
            if (!DemoConsole.RequirePlay(this)) return;
            DemoConsole.Result(this, "触发空间定向受击", TriggerSpatialHit());
        }

        [ContextMenu("马甲/播放触觉资产")]
        private void TriggerClipFromMenu()
        {
            if (!DemoConsole.RequirePlay(this)) return;
            DemoConsole.Result(this, "播放触觉资产", TriggerClip());
        }

        [ContextMenu("马甲/发送部位归一化冲量")]
        private void TriggerImpulseFromMenu()
        {
            if (!DemoConsole.RequirePlay(this)) return;
            DemoConsole.Result(this, "发送部位冲量", TriggerImpulse());
        }

        [ContextMenu("马甲/停止排队中的震动")]
        private void StopPulsesFromMenu()
        {
            if (!EnsureRunningClient()) return;
            Client.Vest.StopAllPulses();
            Debug.Log("已停止排队中的触觉震动", this);
        }

        [ContextMenu("SDK/关闭连接")]
        public void Shutdown()
        {
            var closing = Client;
            if (closing == null || closing.State == SdkClientState.Stopping) return;
            closing.Vest.Changed -= OnVestChanged;
            closing.Vest.Error -= OnVestError;
            closing.Shutdown(result =>
            {
                if (ReferenceEquals(Client, closing)) Client = null;
                DemoConsole.Result(this, "关闭", result);
            });
        }

        private bool EnsureRunningClient()
        {
            if (!DemoConsole.RequirePlay(this)) return false;
            if (Client != null && Client.State == SdkClientState.Running) return true;
            Debug.LogWarning("请先启动客户端后再执行马甲操作。", this);
            return false;
        }

        private void OnVestChanged(VestSnapshot snapshot)
        {
            Debug.Log($"马甲状态变更：{snapshot.State}；目标马甲={snapshot.TargetVestName}；已就绪={snapshot.IsConnected}", this);
        }

        private void OnVestError(SdkResult error)
        {
            Debug.LogWarning($"马甲配对/设备提示：{error.Code}；{error.Message}", this);
        }

        private void OnDestroy()
        {
            if (Client == null) return;
            Client.Vest.Changed -= OnVestChanged;
            Client.Vest.Error -= OnVestError;
            Client.Dispose();
        }
    }
}
