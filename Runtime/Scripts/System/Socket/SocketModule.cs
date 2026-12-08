using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Google.Protobuf;
using MyVerseXRSDK.Protocol;
using UnityEngine;

namespace MyVerseXRSDK
{
    public delegate void MessageCallBack(int errorCode, byte[] buffer);

    internal class MessageSendData
    {
        public int Index;
        public string MessageType;
        public MessageCallBack CallBack;
        public bool IsLog;
        public float SendTime;
    }

    internal class MessageReciveData
    {
        public string MessageType;
        public MessageCallBack CallBack;
        public bool IsLog;
    }

    internal class SocketModule
    {
        /// <summary>请求-应答超时时 MessageCallBack 返回的 errorCode。订阅方据此区分超时与协议错误。</summary>
        public const int RequestTimeoutCode = -999;

        #region 状态机

        private enum SocketState
        {
            Disconnected,   // 空闲，无 WebSocket 实例
            Connecting,     // ConnectAsync 已发起，等待回调或超时
            Connected,      // 已连接，正常通信
            WaitingRetry,   // 退避等待中，到期后进入 Connecting
            Failed          // 重连次数耗尽
        }

        private SocketState m_State = SocketState.Disconnected;
        private float m_StateEnterTime;

        private void EnterState(SocketState newState)
        {
            MVXRSDKLog.Debug($"SocketModule:状态 {m_State} → {newState}");
            m_State = newState;
            m_StateEnterTime = m_Clock();
        }

        #endregion

        #region 配置 / 协议常量

        private const float CONNECT_TIMEOUT = 10f;
        private const float RETRY_DELAY_INIT = 2f;
        private const float RETRY_DELAY_MAX = 30f;
        private const int MAX_ATTEMPTS = 5;
        private const float REQUEST_TIMEOUT_SEC = 30f;
        private const int MAX_DECOMPRESSED_BYTES = 16 * 1024 * 1024;

        // 服务端踢线指令：单字节 payload [3]。来源：中控登录会话冲突时主动关闭旧连接。
        internal const byte ServerControlByte_Kick = 3;
        // 客户端发包前缀字节：[2] = 普通业务消息（WSMessage）。
        internal const byte ClientFrame_Message = 2;

        #endregion

        #region 字段

        public IWebSocket WebSocket { get; private set; }
        public bool IsConnect => m_State == SocketState.Connected;
        internal bool IsFailed => m_State == SocketState.Failed;
        internal bool IsKicked { get; private set; }

        private readonly Func<string, IWebSocket> m_SocketFactory;
        private readonly Func<float> m_Clock;
        private readonly bool m_EnableJitter;

        private string m_Address = "";
        private Action<bool> m_ConnectSuccess;
        private int m_SendMessageIndex;
        private readonly Dictionary<long, MessageSendData> m_ClientRequests = new();
        private readonly Dictionary<string, List<MessageReciveData>> m_ClientSubscribes = new();
        private readonly List<long> m_TimeoutKeys = new();

        private long m_Generation;
        private int m_Attempt;
        private float m_RetryDelay;
        private bool m_HasOpenedOnce;

        public SocketModule() : this(null, null, true) { }

        internal SocketModule(Func<string, IWebSocket> socketFactory, Func<float> clock, bool enableJitter = false)
        {
            m_SocketFactory = socketFactory ?? (address => new WebSocket(address));
            m_Clock = clock ?? (() => Time.realtimeSinceStartup);
            m_EnableJitter = enableJitter;
        }

        #endregion

        #region 连接 / 断开

        public void Connect(string url, Action<bool> connectSuccess = null)
        {
            m_ConnectSuccess = connectSuccess;
            m_Address = !string.IsNullOrEmpty(url) && url.Contains("://") ? url : $"ws://{url}";
            m_Attempt = 0;
            m_HasOpenedOnce = false;
            IsKicked = false;
            MVXRSDKLog.Info($"SocketModule:开始连接 → {m_Address}");
            DoConnect();
        }

        public void DisConnect()
        {
            MVXRSDKLog.Info($"SocketModule:主动断开连接 → {m_Address}");
            EnterState(SocketState.Disconnected);
            CloseWebSocket();
            FailAllPendingRequests(-1);
        }

        /// <summary>上层业务完成登录校验后调用，重置退避重连计数（不在 OnOpen 提前重置，防握手即断风暴）。</summary>
        internal void ConfirmSession()
        {
            m_Attempt = 0;
            IsKicked = false;
        }

        /// <summary>上层登录应答失败或超时时调用，关闭当前连接并进入退避重试流程。</summary>
        internal void NotifyLoginFailed()
        {
            if (m_State == SocketState.Connected || m_State == SocketState.Connecting)
            {
                HandleConnectionFailed();
            }
        }

        private void DoConnect()
        {
            if (m_Attempt > 0)
                MVXRSDKLog.Info($"SocketModule:第 {m_Attempt}/{MAX_ATTEMPTS} 次重连 → {m_Address}");

            CloseWebSocket();
            long generation = ++m_Generation;
            try
            {
                var socket = m_SocketFactory(m_Address);
                WebSocket = socket;
                BindSocketHandlers(socket, generation);
                EnterState(SocketState.Connecting);
                socket.ConnectAsync();
            }
            catch (Exception ex)
            {
                MVXRSDKLog.Error($"SocketModule:启动连接异常 → {ex.Message}");
                HandleConnectionFailed();
            }
        }

        private void CloseWebSocket()
        {
            ++m_Generation;
            if (WebSocket != null)
            {
                var old = WebSocket;
                WebSocket = null;
                old.CloseAsync();
            }
        }

        #endregion

        #region OnUpdate 状态驱动

        public void OnUpdate()
        {
            WebSocket?.Update();
            float now = m_Clock();

            switch (m_State)
            {
                case SocketState.Connecting:
                    if (now - m_StateEnterTime >= CONNECT_TIMEOUT)
                    {
                        MVXRSDKLog.Warning($"SocketModule:连接超时（{CONNECT_TIMEOUT}s）");
                        HandleConnectionFailed();
                    }
                    break;

                case SocketState.Connected:
                    CheckRequestTimeouts(now);
                    break;

                case SocketState.WaitingRetry:
                    if (now - m_StateEnterTime >= m_RetryDelay)
                    {
                        DoConnect();
                    }
                    break;
            }
        }

        #endregion

        #region 统一失败处理

        private void HandleConnectionFailed()
        {
            // 先切换状态并断开底层连接，确保后续失败回调重入时 IsConnect 已为 false
            CloseWebSocket();
            if (MVXRSDK.State == MVXRSDKState.Connected)
            {
                MVXRSDK.SetState(MVXRSDKState.Disconnected);
            }
            m_Attempt++;
            bool exhausted = m_Attempt > MAX_ATTEMPTS;
            if (exhausted)
            {
                EnterState(SocketState.Failed);
            }
            else
            {
                m_RetryDelay = Mathf.Min(RETRY_DELAY_INIT * Mathf.Pow(2, m_Attempt - 1), RETRY_DELAY_MAX);
                if (m_EnableJitter)
                {
                    float jitter = UnityEngine.Random.Range(-0.1f, 0.1f) * m_RetryDelay;
                    m_RetryDelay = Mathf.Max(1f, m_RetryDelay + jitter);
                }
                EnterState(SocketState.WaitingRetry);
            }

            FailAllPendingRequests(-1);

            if (exhausted)
            {
                MVXRSDKLog.Error($"SocketModule:重连次数已耗尽（{MAX_ATTEMPTS}），停止重连");
                if (!m_HasOpenedOnce)
                {
                    m_ConnectSuccess?.Invoke(false);
                }
                EventSystem.EventTrigger(MVXRSDKEventType.SOCKET_RECONNECT_FAILED);
            }
            else
            {
                MVXRSDKLog.Warning($"SocketModule:等待重连（{m_Attempt}/{MAX_ATTEMPTS}），{m_RetryDelay:F1}s 后重试");
            }
        }

        #endregion

        #region WebSocket 回调

        private void BindSocketHandlers(IWebSocket socket, long generation)
        {
            socket.OnOpen += (s, e) => { if (generation == m_Generation) OnOpen(); };
            socket.OnMessage += (s, e) => { if (generation == m_Generation) OnMessage(e); };
            socket.OnClose += (s, e) => { if (generation == m_Generation) OnClosed(e); };
            socket.OnError += (s, e) => { if (generation == m_Generation) OnError(e); };
        }

        private void OnOpen()
        {
            bool wasReconnecting = m_Attempt > 0;
            m_HasOpenedOnce = true;
            EnterState(SocketState.Connected);
            if (wasReconnecting)
                MVXRSDKLog.Info($"SocketModule:重连握手成功 → {m_Address}");
            else
                MVXRSDKLog.Info($"SocketModule:连接握手成功 → {m_Address}");
            m_ConnectSuccess?.Invoke(true);
        }

        private void OnError(ErrorEventArgs e)
        {
            MVXRSDKLog.Error($"SocketModule:连接错误 → {e.Message}");
            if (m_State == SocketState.Connecting || m_State == SocketState.Connected)
                HandleConnectionFailed();
        }

        private void OnClosed(CloseEventArgs e)
        {
            MVXRSDKLog.Warning($"SocketModule:连接关闭 code={e.Code} reason={e.Reason}");
            if (m_State == SocketState.Connecting || m_State == SocketState.Connected)
                HandleConnectionFailed();
        }

        private void OnMessage(MessageEventArgs e)
        {
            if (!e.IsBinary) return;

            byte[] data = e.RawData;
            // 账号异常处理（踢线）
            if (data.Length == 1 && data[0] == ServerControlByte_Kick)
            {
                MVXRSDKLog.Warning("SocketModule:收到踢线指令");
                IsKicked = true;
                EnterState(SocketState.Disconnected);
                CloseWebSocket();
                if (MVXRSDK.State == MVXRSDKState.Connected || MVXRSDK.State == MVXRSDKState.Connecting)
                {
                    MVXRSDK.SetState(MVXRSDKState.Disconnected);
                }
                FailAllPendingRequests(-1);
                return;
            }

            if (!SocketSystem.TryParse<WSResponse>(data, out var response, "Socket.WSResponse"))
            {
                return;
            }
            byte[] responseData = response.Data.ToByteArray();
            if (response.Zip)
            {
                if (!TryGZipDecompress(responseData, out responseData))
                {
                    return;
                }
            }

            if (m_ClientRequests.TryGetValue(response.ReqId, out var cr))
            {
                // 先移出在途字典再回调业务，允许回调内安全重入发起新请求
                m_ClientRequests.Remove(response.ReqId);
                try { cr.CallBack?.Invoke(response.Code, responseData); }
                catch (Exception ex) { MVXRSDKLog.Error($"SocketModule:请求回调异常 api={cr.MessageType} → {ex}"); }
                return;
            }

            if (m_ClientSubscribes.TryGetValue(response.MessageType, out var cd) && cd.Count > 0)
            {
                // 快照遍历 + 异常隔离：允许消息回调内安全重入 Subscribe / Unsubscribe / UnInit
                var snapshot = cd.ToArray();
                for (int i = 0; i < snapshot.Length; i++)
                {
                    try { snapshot[i].CallBack?.Invoke(response.Code, responseData); }
                    catch (Exception ex) { MVXRSDKLog.Error($"SocketModule:推送回调异常 api={response.MessageType} → {ex}"); }
                }
            }
        }

        #endregion

        #region 消息收发

        public void SendMessage(string api, ByteString buffer = null, MessageCallBack callBack = null, bool isLog = true)
        {
            if (!IsConnect || WebSocket == null)
            {
                callBack?.Invoke(-1, null);
                return;
            }

            int dotIndex = string.IsNullOrEmpty(api) ? -1 : api.IndexOf('.');
            if (dotIndex <= 0 || dotIndex >= api.Length - 1)
            {
                MVXRSDKLog.Error($"SocketModule.SendMessage: 非法消息路由格式 '{api}'（期望 module.service）");
                callBack?.Invoke(-1, null);
                return;
            }

            int reqId = 0;
            if (callBack != null)
            {
                reqId = ++m_SendMessageIndex;
                m_ClientRequests.Add(reqId, new MessageSendData
                {
                    Index = reqId,
                    MessageType = api,
                    CallBack = callBack,
                    IsLog = isLog,
                    SendTime = m_Clock()
                });
            }

            WSMessage wsMessage = new WSMessage
            {
                Module = api[..dotIndex],
                ServiceName = api[(dotIndex + 1)..],
                Data = buffer ?? ByteString.Empty,
                ReqId = reqId
            };

            byte[] data = wsMessage.ToByteArray();
            byte[] bytes = new byte[data.Length + 1];
            bytes[0] = ClientFrame_Message;
            Array.Copy(data, 0, bytes, 1, data.Length);
            WebSocket.SendAsync(bytes);
        }

        public void SubscribeMessage(string api, MessageCallBack callBack, bool isLog = true)
        {
            if (!m_ClientSubscribes.ContainsKey(api))
            {
                m_ClientSubscribes.Add(api, new List<MessageReciveData>());
            }
            m_ClientSubscribes[api].Add(new MessageReciveData
            {
                MessageType = api,
                CallBack = callBack,
                IsLog = isLog
            });
        }

        public void UnsubscribeMessage(string api)
        {
            m_ClientSubscribes.Remove(api);
        }

        #endregion

        internal static bool TryGZipDecompress(byte[] bytes, out byte[] decompressed)
        {
            if (bytes == null || bytes.Length == 0)
            {
                decompressed = bytes;
                return true;
            }
            try
            {
                using var src = new MemoryStream(bytes);
                using var gz = new GZipStream(src, CompressionMode.Decompress);
                using var dst = new MemoryStream();
                byte[] chunk = new byte[8192];
                int total = 0;
                int read;
                while ((read = gz.Read(chunk, 0, chunk.Length)) > 0)
                {
                    total += read;
                    if (total > MAX_DECOMPRESSED_BYTES)
                    {
                        MVXRSDKLog.Error($"SocketModule: GZip 解压大小超过上限 {MAX_DECOMPRESSED_BYTES} 字节，丢弃异常帧");
                        decompressed = null;
                        return false;
                    }
                    dst.Write(chunk, 0, read);
                }
                decompressed = dst.ToArray();
                return true;
            }
            catch (Exception ex)
            {
                MVXRSDKLog.Error($"SocketModule: GZip 解压失败，丢弃损坏帧 → {ex.Message}");
                decompressed = null;
                return false;
            }
        }

        #region 超时清理

        private void CheckRequestTimeouts(float now)
        {
            if (m_ClientRequests.Count == 0) return;
            m_TimeoutKeys.Clear();
            foreach (var kv in m_ClientRequests)
            {
                if (now - kv.Value.SendTime >= REQUEST_TIMEOUT_SEC)
                    m_TimeoutKeys.Add(kv.Key);
            }
            foreach (var key in m_TimeoutKeys)
            {
                if (!m_ClientRequests.TryGetValue(key, out var item)) continue;
                m_ClientRequests.Remove(key);
                MVXRSDKLog.Warning($"SocketModule:请求超时已清理 key={key}");
                item.CallBack?.Invoke(RequestTimeoutCode, null);
            }
        }

        private void FailAllPendingRequests(int code)
        {
            if (m_ClientRequests.Count == 0) return;
            var snapshot = new List<MessageSendData>(m_ClientRequests.Values);
            m_ClientRequests.Clear();
            foreach (var item in snapshot)
            {
                item.CallBack?.Invoke(code, null);
            }
        }

        #endregion
    }
}
