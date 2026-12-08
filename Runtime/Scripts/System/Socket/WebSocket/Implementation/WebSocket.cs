#if !NET_LEGACY && (UNITY_EDITOR || !UNITY_WEBGL)
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MyVerseXRSDK
{
    internal class WebSocket : IWebSocket
    {
        public string Address { get; private set; }
        public string[] SubProtocols { get; private set; }

        public WebSocketState ReadyState
        {
            get
            {
                var current = socket;
                if (current == null)
                    return WebSocketState.Closed;
                switch (current.State)
                {
                    case System.Net.WebSockets.WebSocketState.Closed:
                    case System.Net.WebSockets.WebSocketState.None:
                        return WebSocketState.Closed;
                    case System.Net.WebSockets.WebSocketState.CloseReceived:
                    case System.Net.WebSockets.WebSocketState.CloseSent:
                        return WebSocketState.Closing;
                    case System.Net.WebSockets.WebSocketState.Connecting:
                        return WebSocketState.Connecting;
                    case System.Net.WebSockets.WebSocketState.Open:
                        return WebSocketState.Open;
                }
                return WebSocketState.Closed;
            }
        }

        public string BinaryType { get; set; } = "arraybuffer";

        public event EventHandler<OpenEventArgs> OnOpen;
        public event EventHandler<CloseEventArgs> OnClose;
        public event EventHandler<ErrorEventArgs> OnError;
        public event EventHandler<MessageEventArgs> OnMessage;

        private readonly object lifecycleLock = new object();
        private ClientWebSocket socket;
        private CancellationTokenSource cts;
        private volatile bool closingOrDisposed;
        private bool isOpening
        {
            get
            {
                var current = socket;
                return current != null && current.State == System.Net.WebSockets.WebSocketState.Open;
            }
        }

        #region APIs
        public WebSocket(string address)
        {
            this.Address = address;
        }

        public WebSocket(string address, string subProtocol)
        {
            this.Address = address;
            this.SubProtocols = new string[] { subProtocol };
        }

        public WebSocket(string address, string[] subProtocols)
        {
            this.Address = address;
            this.SubProtocols = subProtocols;
        }

        public void ConnectAsync()
        {
            ClientWebSocket localSocket;
            CancellationTokenSource localCts;
            lock (lifecycleLock)
            {
                if (socket != null)
                {
                    HandleError(new Exception("Socket is busy."));
                    return;
                }
                closingOrDisposed = false;
                socket = new ClientWebSocket();
                socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
                // 局域网直连防系统代理（如 Clash/企业代理）劫持导致 10s 连接超时；部分平台不支持设置 Proxy 时静默忽略
                try { socket.Options.Proxy = null; } catch (Exception) { }
                if (this.SubProtocols != null)
                {
                    foreach (var protocol in this.SubProtocols)
                    {
                        if (string.IsNullOrEmpty(protocol)) continue;
                        Log($"Add Sub Protocol {protocol}");
                        socket.Options.AddSubProtocol(protocol);
                    }
                }
                cts = new CancellationTokenSource();
                localSocket = socket;
                localCts = cts;
            }
            Task.Run(() => ConnectTask(localSocket, localCts));
        }

        public void CloseAsync()
        {
            ClientWebSocket current;
            CancellationTokenSource currentCts;
            lock (lifecycleLock)
            {
                closingOrDisposed = true;
                current = socket;
                currentCts = cts;
            }
            if (current == null)
            {
                SafeCancel(currentCts);
                return;
            }
            if (current.State == System.Net.WebSockets.WebSocketState.Open)
            {
                SendBufferAsync(new SendBuffer(null, WebSocketMessageType.Close));
                return;
            }
            // Connecting / CloseReceived 等非 Open 态无法发 Close 帧，直接取消并 Abort 防止后台幽灵连接泄露
            SafeCancel(currentCts);
            try { current.Abort(); } catch (Exception) { }
            SocketDispose(current, currentCts);
        }

        public void SendAsync(byte[] data)
        {
            if (!isOpening || closingOrDisposed) return;
            var buffer = new SendBuffer(data, WebSocketMessageType.Binary);
            SendBufferAsync(buffer);
        }

        public void SendAsync(string text)
        {
            if (!isOpening || closingOrDisposed) return;
            var data = Encoding.UTF8.GetBytes(text);
            var buffer = new SendBuffer(data, WebSocketMessageType.Text);
            SendBufferAsync(buffer);
        }
        #endregion

        private async Task ConnectTask(ClientWebSocket localSocket, CancellationTokenSource localCts)
        {
            Log("Connect Task Begin ...");

            try
            {
                var uri = new Uri(Address);
                await localSocket.ConnectAsync(uri, localCts.Token).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                if (!closingOrDisposed && !localCts.IsCancellationRequested)
                {
                    HandleError(e);
                    HandleClose((ushort)CloseStatusCode.Abnormal, e.Message);
                }
                SocketDispose(localSocket, localCts);
                return;
            }

            if (closingOrDisposed || localCts.IsCancellationRequested)
            {
                SocketDispose(localSocket, localCts);
                return;
            }

            HandleOpen();

            Log("Connect Task End !");

            await ReceiveTask(localSocket, localCts).ConfigureAwait(false);
        }

        class SendBuffer
        {
            public byte[] data;
            public WebSocketMessageType type;
            public SendBuffer(byte[] data, WebSocketMessageType type)
            {
                this.data = data;
                this.type = type;
            }
        }

        private readonly object sendQueueLock = new object();
        private readonly Queue<SendBuffer> sendQueue = new Queue<SendBuffer>();
        private bool isSendTaskRunning;

        private const int MaxPendingFramesOnClose = 32;
        private const int MaxReceiveMessageBytes = 16 * 1024 * 1024;

        private void SendBufferAsync(SendBuffer buffer)
        {
            bool startWorker = false;
            lock (sendQueueLock)
            {
                if (buffer.type == WebSocketMessageType.Close)
                {
                    // 保留队列尾部待发业务帧（如退出房间/退出应用前刚入队的 ReportDeviceOffline），
                    // 仅在异常积压超出上限时丢弃陈旧帧，确保离线通知能在 Close 挥手前送达服务端
                    while (sendQueue.Count > MaxPendingFramesOnClose)
                    {
                        sendQueue.Dequeue();
                    }
                }
                sendQueue.Enqueue(buffer);
                if (!isSendTaskRunning)
                {
                    isSendTaskRunning = true;
                    startWorker = true;
                }
            }
            if (startWorker)
            {
                Task.Run(SendTask);
            }
        }

        private async Task SendTask()
        {
            Log("Send Task Begin ...");

            try
            {
                while (true)
                {
                    SendBuffer buffer;
                    ClientWebSocket localSocket;
                    CancellationTokenSource localCts;
                    lock (lifecycleLock)
                    {
                        localSocket = socket;
                        localCts = cts;
                    }
                    lock (sendQueueLock)
                    {
                        if (sendQueue.Count == 0 || localSocket == null ||
                            localSocket.State != System.Net.WebSockets.WebSocketState.Open)
                        {
                            isSendTaskRunning = false;
                            break;
                        }
                        buffer = sendQueue.Dequeue();
                    }
                    if (buffer.type == WebSocketMessageType.Close)
                    {
                        Log("Close Send Begin ...");
                        try
                        {
                            using var closeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                            await localSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Normal Closure", closeTimeout.Token).ConfigureAwait(false);
                        }
                        catch (Exception) { }
                        finally
                        {
                            SafeCancel(localCts);
                            SocketDispose(localSocket, localCts);
                        }
                        Log("Close Send End !");
                        lock (sendQueueLock)
                        {
                            isSendTaskRunning = false;
                        }
                        break;
                    }

                    if (closingOrDisposed)
                    {
                        // 关闭排干窗口：给前序待发业务帧最多 500ms 发送时间，超时后直接释放底层连接，防止死连接悬挂后台线程
                        try
                        {
                            using var drainTimeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                            await localSocket.SendAsync(new ArraySegment<byte>(buffer.data), buffer.type, true, drainTimeout.Token).ConfigureAwait(false);
                        }
                        catch (Exception)
                        {
                            SafeCancel(localCts);
                            SocketDispose(localSocket, localCts);
                            lock (sendQueueLock) { isSendTaskRunning = false; }
                            break;
                        }
                        continue;
                    }

                    var token = localCts != null ? localCts.Token : CancellationToken.None;
                    await localSocket.SendAsync(new ArraySegment<byte>(buffer.data), buffer.type, true, token).ConfigureAwait(false);
                }
            }
            catch (Exception e)
            {
                lock (sendQueueLock)
                {
                    isSendTaskRunning = false;
                }
                if (!closingOrDisposed)
                {
                    HandleError(e);
                }
            }

            Log("Send Task End !");
        }

        private async Task ReceiveTask(ClientWebSocket localSocket, CancellationTokenSource localCts)
        {
            Log("Receive Task Begin ...");

            string closeReason = "";
            ushort closeCode = 0;
            bool isClosed = false;
            var segment = new ArraySegment<byte>(new byte[8192]);
            var ms = new MemoryStream();

            try
            {
                while (!isClosed && !localCts.IsCancellationRequested)
                {
                    var result = await localSocket.ReceiveAsync(segment, localCts.Token).ConfigureAwait(false);
                    if (ms.Length + result.Count > MaxReceiveMessageBytes)
                    {
                        throw new InvalidDataException($"WebSocket 单帧消息超过上限 {MaxReceiveMessageBytes} 字节");
                    }
                    ms.Write(segment.Array, 0, result.Count);
                    if (!result.EndOfMessage) continue;
                    var data = ms.ToArray();
                    ms.SetLength(0);
                    switch (result.MessageType)
                    {
                        case WebSocketMessageType.Binary:
                            HandleMessage(Opcode.Binary, data);
                            break;
                        case WebSocketMessageType.Text:
                            HandleMessage(Opcode.Text, data);
                            break;
                        case WebSocketMessageType.Close:
                            isClosed = true;
                            closeCode = (ushort)result.CloseStatus;
                            closeReason = result.CloseStatusDescription;
                            break;
                    }
                }
            }
            catch (Exception e)
            {
                if (!closingOrDisposed && !localCts.IsCancellationRequested)
                {
                    HandleError(e);
                    closeCode = (ushort)CloseStatusCode.Abnormal;
                    closeReason = e.Message;
                }
            }
            finally
            {
                ms.Close();
            }

            if (!closingOrDisposed && !localCts.IsCancellationRequested)
            {
                HandleClose(closeCode, closeReason);
            }
            SocketDispose(localSocket, localCts);

            Log("Receive Task End !");
        }

        private static void SafeCancel(CancellationTokenSource tokenSource)
        {
            if (tokenSource == null) return;
            try { tokenSource.Cancel(); } catch (ObjectDisposedException) { }
        }

        private void SocketDispose(ClientWebSocket targetSocket, CancellationTokenSource targetCts)
        {
            lock (sendQueueLock)
            {
                sendQueue.Clear();
            }
            lock (lifecycleLock)
            {
                if (ReferenceEquals(socket, targetSocket)) socket = null;
                if (ReferenceEquals(cts, targetCts)) cts = null;
            }
            try { targetSocket?.Dispose(); } catch (Exception) { }
            try { targetCts?.Dispose(); } catch (Exception) { }
        }

        private void HandleOpen()
        {
            Log("OnOpen");
#if !UNITY_WEB_SOCKET_ENABLE_ASYNC
            HandleEventSync(new OpenEventArgs());
#else
            OnOpen?.Invoke(this, new OpenEventArgs());
#endif
        }

        private void HandleMessage(Opcode opcode, byte[] rawData)
        {
            Log($"OnMessage, type: {opcode}, size: {rawData.Length}\n{BitConverter.ToString(rawData)}");
#if !UNITY_WEB_SOCKET_ENABLE_ASYNC
            HandleEventSync(new MessageEventArgs(opcode, rawData));
#else
            OnMessage?.Invoke(this, new MessageEventArgs(opcode, rawData));
#endif
        }

        private void HandleClose(ushort code, string reason)
        {
            Log($"OnClose, code: {code}, reason: {reason}");
#if !UNITY_WEB_SOCKET_ENABLE_ASYNC
            HandleEventSync(new CloseEventArgs(code, reason));
#else
            OnClose?.Invoke(this, new CloseEventArgs(code, reason));
#endif
        }

        private void HandleError(Exception exception)
        {
            Log("OnError, error: " + exception.Message);
#if !UNITY_WEB_SOCKET_ENABLE_ASYNC
            HandleEventSync(new ErrorEventArgs(exception.Message));
#else
            OnError?.Invoke(this, new ErrorEventArgs(exception.Message));
#endif
        }

#if !UNITY_WEB_SOCKET_ENABLE_ASYNC
        private readonly Queue<EventArgs> eventQueue = new Queue<EventArgs>();
        private readonly object eventQueueLock = new object();
        private void HandleEventSync(EventArgs eventArgs)
        {
            lock (eventQueueLock)
            {
                eventQueue.Enqueue(eventArgs);
            }
        }

        public void Update()
        {
            while (true)
            {
                EventArgs e;
                lock (eventQueueLock)
                {
                    if (eventQueue.Count == 0) break;
                    e = eventQueue.Dequeue();
                }

                if (e is CloseEventArgs closeArgs)
                {
                    OnClose?.Invoke(this, closeArgs);
                }
                else if (e is OpenEventArgs openArgs)
                {
                    OnOpen?.Invoke(this, openArgs);
                }
                else if (e is MessageEventArgs messageArgs)
                {
                    OnMessage?.Invoke(this, messageArgs);
                }
                else if (e is ErrorEventArgs errorArgs)
                {
                    OnError?.Invoke(this, errorArgs);
                }
            }
        }
#else
        public void Update() { }
#endif

        [System.Diagnostics.Conditional("UNITY_WEB_SOCKET_LOG")]
        static void Log(string msg)
        {
            UnityEngine.Debug.Log($"<color=yellow>[UnityWebSocket]</color>" +
                $"<color=green>[T-{Thread.CurrentThread.ManagedThreadId:D3}]</color>" +
                $"<color=red>[{DateTime.Now.TimeOfDay}]</color>" +
                $" {msg}");
        }
    }
}
#endif
