using System;
using System.Collections;
using System.Collections.Generic;
using Google.Protobuf;
using MyVerseXRSDK.Protocol;
using Newtonsoft.Json;
using UnityEngine;
using static MyVerseXRSDK.Protocol.Login.Types;

namespace MyVerseXRSDK
{
    internal class RoomModule
    {
        // === HTTP 响应 POCO（Newtonsoft.Json 用，v2 PR-9 替代 LitJson）===
        private class IpConfigResponse
        {
            [JsonProperty("code")] public int Code;
            [JsonProperty("data")] public IpConfigData Data;
        }
        private class IpConfigData
        {
            [JsonProperty("baseUrl")] public string BaseUrl;
            [JsonProperty("serveIp")] public string ServeIp;
        }
        private class DeviceAllocResponse
        {
            [JsonProperty("Code")] public int Code;
            [JsonProperty("Data")] public DeviceAllocData Data;
        }
        private class DeviceAllocData
        {
            [JsonProperty("Ip")] public string Ip;
            [JsonProperty("CenterIp")] public string CenterIp;
        }



        private const float DirectoryRetryIntervalSec = 3f;

        private float intvalTime = 1f;
        private float currTime;
        private float m_DirectoryRetryTimer;
        private string curIP;
        private bool m_PollInFlight;
        private bool m_DiscoveryInFlight;
        private bool m_NeedDirectoryDiscovery;
        private string m_DirectoryConfigUrl;
        private Action<string> m_OnDirectoryDiscovered;
        private int m_SessionGen;
        private readonly Func<bool> m_CanSelfHeal;
        public string RoomId { get; private set; }
        private string deviceId;

        public RoomModule() : this(null) { }

        internal RoomModule(Func<bool> canSelfHeal)
        {
            m_CanSelfHeal = canSelfHeal ?? (() => SocketSystem.CanSelfHealReconnect);
        }


        private string baseUrl;
        private string serverIp;
        /// <summary>
        /// SDK初始化接口，获取设备IP地址
        /// </summary>
        private string deviceApiUrl;

        /// <summary>反初始化时彻底清理跨会话状态，递增代次以作废飞行中的旧 HTTP 回调。</summary>
        internal void Reset()
        {
            m_SessionGen++;
            currTime = 0f;
            m_DirectoryRetryTimer = 0f;
            curIP = null;
            m_PollInFlight = false;
            m_DiscoveryInFlight = false;
            m_NeedDirectoryDiscovery = false;
            m_DirectoryConfigUrl = null;
            m_OnDirectoryDiscovered = null;
            RoomId = null;
            deviceId = null;
            baseUrl = null;
            serverIp = null;
            deviceApiUrl = null;
        }

        public void SetDeviceId(string deviceId)
        {
            this.deviceId = deviceId;
        }

        internal static string BuildDeviceApiUrl(string controlServerAddress, string devId)
        {
            if (string.IsNullOrWhiteSpace(controlServerAddress)) return string.Empty;
            string cleanBase = controlServerAddress.Trim().TrimEnd('/');
            string relativePath = MVXRSDKConfig.API_DEVEICE_URL.TrimStart('/');
            string escapedDeviceId = Uri.EscapeDataString(devId ?? string.Empty);
            return $"{cleanBase}/{relativePath}{escapedDeviceId}";
        }

        /// <summary>
        /// WsDirect 模式入口：跳过 localhost:8868 HTTP 拉中控地址那一步，
        /// 直接用外部传入的中控服地址设置 deviceApiUrl，启动后续轮询。
        /// 要求：SetDeviceId 已先调（deviceId 用于拼 deviceApiUrl）。
        /// </summary>
        public void SetControlServerDirect(string controlServerAddress)
        {
            m_NeedDirectoryDiscovery = false;
            m_DiscoveryInFlight = false;
            serverIp = controlServerAddress?.Trim().TrimEnd('/');
            deviceApiUrl = BuildDeviceApiUrl(serverIp, deviceId);
            // 首帧立即发起首次轮询，无需空等 1s
            currTime = intvalTime;
            MVXRSDKLog.Debug($"WsDirect 模式：中控地址={serverIp}，轮询地址={deviceApiUrl}");
        }



        public void RequestIpAddress(string ip, string port, Action<bool, string> cb, Action<string> onBackgroundDiscovered = null)
        {
            int gen = ++m_SessionGen;
            string cleanHost = (ip ?? string.Empty).Trim().TrimEnd('/');
            string cleanPath = (port ?? string.Empty).Trim().TrimStart('/');
            string ipConfig = string.IsNullOrEmpty(cleanHost) ? string.Empty : $"{cleanHost}/{cleanPath}";
            m_DirectoryConfigUrl = ipConfig;
            m_OnDirectoryDiscovered = onBackgroundDiscovered;
            m_NeedDirectoryDiscovery = false;
            m_DiscoveryInFlight = true;

            HttpSystem.SendData(ipConfig, OnResponseGetIpConfig, requestType: HttpRequestType.POST);

            MVXRSDKLog.Debug($"初始化SDK，请求IP地址：{ipConfig}");

            void OnResponseGetIpConfig(HttpCallBackArgs args)
            {
                if (gen != m_SessionGen) return;
                m_DiscoveryInFlight = false;

                if (!TryApplyDirectoryResponse(args, out string resolvedBaseUrl))
                {
                    // 头显冷启动时本地中控服务（localhost:8868）可能晚于游戏启动：
                    // 首次失败按既有契约回报 cb(false, "")，同时开启后台周期重试发现以自动自愈上线
                    m_NeedDirectoryDiscovery = true;
                    m_DirectoryRetryTimer = 0f;
                    cb?.Invoke(false, string.Empty);
                    return;
                }

                cb?.Invoke(true, resolvedBaseUrl);
                MVXRSDKLog.Debug($"设备ID：{deviceId},初始化SDK成功");
            }
        }

        private bool TryApplyDirectoryResponse(HttpCallBackArgs args, out string resolvedBaseUrl)
        {
            resolvedBaseUrl = string.Empty;
            if (args.HasError)
            {
                MVXRSDKLog.Warning("初始化SDK失败，网络错误");
                return false;
            }

            IpConfigResponse resp = null;
            try { resp = JsonConvert.DeserializeObject<IpConfigResponse>(args.Value); }
            catch (Exception ex) { MVXRSDKLog.Warning($"IpConfig 响应解析异常: {ex.Message}"); }

            if (resp == null || resp.Data == null)
            {
                MVXRSDKLog.Warning("初始化SDK失败，响应解析失败");
                return false;
            }

            if (resp.Code != 0)
            {
                MVXRSDKLog.Warning($"初始化SDK失败,错误码：{resp.Code}");
                return false;
            }

            if (string.IsNullOrWhiteSpace(resp.Data.ServeIp))
            {
                MVXRSDKLog.Warning("初始化SDK失败，中控地址 serveIp 为空");
                return false;
            }

            baseUrl = resp.Data.BaseUrl;
            serverIp = resp.Data.ServeIp.Trim().TrimEnd('/');
            MVXRSDKLog.Debug($"中控地址：{serverIp}，总控地址：{baseUrl}");
            deviceApiUrl = BuildDeviceApiUrl(serverIp, deviceId);
            m_NeedDirectoryDiscovery = false;
            currTime = intvalTime;
            resolvedBaseUrl = baseUrl;
            return true;
        }

        public void Update()
        {
            float dt = Time.unscaledDeltaTime;

            if (string.IsNullOrEmpty(deviceApiUrl))
            {
                if (!m_NeedDirectoryDiscovery || m_DiscoveryInFlight || string.IsNullOrEmpty(m_DirectoryConfigUrl)) return;
                m_DirectoryRetryTimer += dt;
                if (m_DirectoryRetryTimer < DirectoryRetryIntervalSec) return;
                m_DirectoryRetryTimer = 0f;
                m_DiscoveryInFlight = true;
                int gen = m_SessionGen;
                HttpSystem.SendData(
                    m_DirectoryConfigUrl,
                    args =>
                    {
                        if (gen != m_SessionGen) return;
                        m_DiscoveryInFlight = false;
                        if (TryApplyDirectoryResponse(args, out string discoveredBaseUrl))
                        {
                            MVXRSDKLog.Info($"本地中控配置延迟发现成功：{serverIp}");
                            m_OnDirectoryDiscovered?.Invoke(discoveredBaseUrl);
                        }
                    },
                    requestType: HttpRequestType.POST,
                    isLog: false);
                return;
            }

            if (m_PollInFlight) return;
            currTime += dt;
            if (currTime >= intvalTime)
            {
                currTime = 0f;
                m_PollInFlight = true;
                int gen = m_SessionGen;
                HttpSystem.SendData(
                    deviceApiUrl,
                    args =>
                    {
                        if (gen != m_SessionGen) return;
                        OnResponse(args);
                    },
                    isLog: false);
            }
        }

        private void OnResponse(HttpCallBackArgs args) => HandleAllocationResult(args.HasError, args.Value);

        internal void HandleAllocationResult(bool hasError, string jsonBody)
        {
            m_PollInFlight = false;
            if (hasError)
            {
                // 已分房运行期间偶发单次 HTTP 轮询超时不应把分配状态误刷回 Undistributed
                if (string.IsNullOrEmpty(curIP) && MVXRSDK.RoomAllocationStatus != RoomAllocationStatus.Undistributed)
                {
                    MVXRSDK.SetRoomAllocationStatus(RoomAllocationStatus.Undistributed);
                }
                return;
            }

            DeviceAllocResponse resp = null;
            try { resp = JsonConvert.DeserializeObject<DeviceAllocResponse>(jsonBody); }
            catch (Exception ex) { MVXRSDKLog.Warning($"DeviceAlloc 响应解析异常: {ex.Message}"); }

            if (resp == null)
            {
                MVXRSDKLog.Error("房间分配响应解析失败");
                return;
            }

            if (resp.Code != 0)
            {
                MVXRSDKLog.Error($"房间分配失败,错误码：{resp.Code}");
                return;
            }

            string ip = resp.Data?.CenterIp;

            // 与服务器约定 IP 值为空时，清空数据，设备进入待分配状态
            if (string.IsNullOrEmpty(ip))
            {
                if (!string.IsNullOrEmpty(curIP))
                {
                    curIP = string.Empty;
                    EventSystem.EventTrigger(MVXRSDKEventType.ROOM_DISBAND);
                    MVXRSDKLog.Debug("房间解散");
                }
                return;
            }

            if (!string.Equals(curIP, ip, StringComparison.Ordinal))
            {
                // 若中控未经过空字符串直接将设备切到新房间 IP，先清理旧房间连接再连新房间
                if (!string.IsNullOrEmpty(curIP))
                {
                    EventSystem.EventTrigger(MVXRSDKEventType.ROOM_DISBAND);
                }
                curIP = ip;
                MVXRSDKLog.Debug("房间分配成功");
                EventSystem.EventTrigger(MVXRSDKEventType.ROOM_ALLOCATE_SUCCESS, ip);
                return;
            }

            // 仍处于同一房间，但此前因断网耗尽重试进入 Failed（非踢线）时，网络恢复后允许自愈重连
            if (m_CanSelfHeal())
            {
                MVXRSDKLog.Info($"房间分配轮询已恢复连通，触发同房间自愈重连 → {ip}");
                EventSystem.EventTrigger(MVXRSDKEventType.ROOM_ALLOCATE_SUCCESS, ip);
            }
        }







    }
}