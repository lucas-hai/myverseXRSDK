using System;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MyVerseXRSDK
{
    /// <summary>
    /// Windows 本机 TrueGear Player（默认 ws://127.0.0.1:18233/v1/tact/）非阻塞 WebSocket 客户端。
    /// 供运行时本地联调后端与 Editor 马甲调试面板共同复用，不阻塞 Unity 主线程。
    /// </summary>
    internal sealed class TrueGearPlayerClient : IDisposable
    {
        private const int MaxSendQueueSize = 128;

        private readonly byte[] receiveBuffer = new byte[2048];
        private readonly Queue<byte[]> sendQueue = new Queue<byte[]>();
        private ClientWebSocket socket;
        private CancellationTokenSource lifetime;
        private CancellationTokenSource connectTimeout;
        private Task connectTask;
        private Task sendTask;
        private Task<WebSocketReceiveResult> receiveTask;
        private bool disposed;

        internal bool IsConnecting => socket != null && connectTask != null;
        internal bool IsConnected => socket != null && connectTask == null && socket.State == WebSocketState.Open;
        internal string Endpoint { get; private set; } = string.Empty;
        internal string LastError { get; private set; } = string.Empty;
        internal int SentCount { get; private set; }

        internal bool Connect(string webSocketUrl, out string error)
        {
            if (disposed)
            {
                error = "客户端已释放";
                return false;
            }
            if (!Uri.TryCreate(webSocketUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme != "ws" && uri.Scheme != "wss"))
            {
                error = "TrueGear Player 地址必须为有效的 ws:// 或 wss:// 地址";
                return false;
            }
            if ((IsConnected || IsConnecting) && string.Equals(Endpoint, uri.AbsoluteUri, StringComparison.Ordinal))
            {
                error = string.Empty;
                return true;
            }
            CloseInternal(string.Empty);
            try
            {
                Endpoint = uri.AbsoluteUri;
                LastError = string.Empty;
                socket = new ClientWebSocket();
                socket.Options.Proxy = null;
                lifetime = new CancellationTokenSource();
                connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                connectTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                connectTask = socket.ConnectAsync(uri, connectTimeout.Token);
                error = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                CloseInternal("连接本机 TrueGear Player 失败：" + exception.Message);
                error = LastError;
                return false;
            }
        }

        internal void Disconnect() => CloseInternal(string.Empty);

        internal bool TryEnqueueEffectJson(string effectJson, out string error)
        {
            if (!IsConnected)
            {
                error = string.IsNullOrEmpty(LastError) ? "尚未连接本机 TrueGear Player" : LastError;
                return false;
            }
            if (sendQueue.Count >= MaxSendQueueSize)
            {
                error = "本机 TrueGear Player 发送队列已满";
                return false;
            }
            string base64Body = Convert.ToBase64String(Encoding.UTF8.GetBytes(effectJson));
            byte[] payload = Encoding.UTF8.GetBytes("{\"Method\":\"play_no_registered\",\"Body\":\"" + base64Body + "\"}");
            sendQueue.Enqueue(payload);
            PumpSendQueue();
            error = string.Empty;
            return true;
        }

        internal void Tick()
        {
            if (socket == null) return;
            try
            {
                if (connectTask != null)
                {
                    if (!connectTask.IsCompleted) return;
                    connectTask.GetAwaiter().GetResult();
                    connectTask = null;
                    connectTimeout?.Dispose();
                    connectTimeout = null;
                    BeginReceive();
                }
                if (receiveTask != null && receiveTask.IsCompleted)
                {
                    var result = receiveTask.GetAwaiter().GetResult();
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        CloseInternal("本机 TrueGear Player 已关闭连接");
                        return;
                    }
                    BeginReceive();
                }
                if (sendTask != null)
                {
                    if (!sendTask.IsCompleted) return;
                    sendTask.GetAwaiter().GetResult();
                    sendTask = null;
                    SentCount++;
                }
                PumpSendQueue();
            }
            catch (Exception exception)
            {
                CloseInternal("本机 TrueGear Player 连接中断：" + exception.Message);
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            CloseInternal(string.Empty);
        }

        private void PumpSendQueue()
        {
            if (!IsConnected || sendTask != null || sendQueue.Count == 0) return;
            byte[] payload = sendQueue.Dequeue();
            sendTask = socket.SendAsync(new ArraySegment<byte>(payload), WebSocketMessageType.Text, true, lifetime.Token);
        }

        private void BeginReceive()
        {
            receiveTask = socket.ReceiveAsync(new ArraySegment<byte>(receiveBuffer), lifetime.Token);
        }

        private void CloseInternal(string errorReason)
        {
            sendQueue.Clear();
            LastError = errorReason ?? string.Empty;
            if (string.IsNullOrEmpty(errorReason)) Endpoint = string.Empty;
            connectTimeout?.Cancel();
            lifetime?.Cancel();
            try { socket?.Abort(); } catch { /* 忽略已关闭套接字的终止异常 */ }
            socket?.Dispose();
            socket = null;
            connectTimeout?.Dispose();
            connectTimeout = null;
            lifetime?.Dispose();
            lifetime = null;
            ObserveFault(connectTask);
            ObserveFault(receiveTask);
            ObserveFault(sendTask);
            connectTask = null;
            receiveTask = null;
            sendTask = null;
        }

        private static void ObserveFault(Task task)
        {
            // Abort 后异步任务可能延迟故障结束，仅观察异常避免触发 UnobservedTaskException。
            task?.ContinueWith(completed => { _ = completed.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    /// <summary>将 TrueGearPlayerClient 适配为运行时 IVestBackend。</summary>
    internal sealed class LocalPlayerVestBackend : IVestBackend
    {
        private static readonly DiscoveredVestDevice[] EmptyDevices = Array.Empty<DiscoveredVestDevice>();
        private readonly TrueGearPlayerClient client = new TrueGearPlayerClient();

        public bool IsHardwareBle => false;
        public bool IsConnecting => client.IsConnecting;
        public bool IsConnected => client.IsConnected;
        public string ConnectedAddress => client.Endpoint;
        public string LastError => client.LastError;

        public VestBackendAvailability CheckAvailability(out string reason)
        {
            reason = string.Empty;
            return VestBackendAvailability.Ready;
        }

        public void RequestPermissions() { }
        public bool StartScanning() => false;
        public IReadOnlyList<DiscoveredVestDevice> GetDiscoveredDevices() => EmptyDevices;
        public bool Connect(string addressOrEndpoint) => client.Connect(addressOrEndpoint, out _);
        public void Disconnect() => client.Disconnect();
        public void Tick() => client.Tick();

        public bool TrySendEffect(VestEffectSpec effect, string rawJson, out string error) =>
            client.TryEnqueueEffectJson(rawJson, out error);

        public void Dispose() => client.Dispose();
    }
}
