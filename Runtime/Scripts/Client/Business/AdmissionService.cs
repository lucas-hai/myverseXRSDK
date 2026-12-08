using System;
using UnityEngine;

namespace MyVerseXRSDK
{
    /// <summary>中控游戏准入信号，不执行扣费或游戏状态切换。</summary>
    public sealed class AdmissionService : IDisposable
    {
        private readonly SdkRuntimeContext context;
        private readonly SessionService session;
        private long requestEpoch;
        private bool disposed;
        public GameStartRequest? LastRequest { get; private set; }
        public event Action<GameStartRequest> StartRequested;

        internal AdmissionService(SdkRuntimeContext context, SessionService session)
        {
            this.context = context;
            this.session = session;
            session.AdmissionReceived += OnRequest;
            session.SessionChanged += OnSession;
        }

        private void OnRequest(GameStartRequest request)
        {
            if (disposed || !context.IsRunning || !session.Current.IsJoined || request.DeviceId != context.Options.DeviceId) return;
            LastRequest = request;
            requestEpoch = session.Current.Epoch;
            var callbacks = StartRequested;
            if (callbacks == null) return;
            foreach (Action<GameStartRequest> callback in callbacks.GetInvocationList())
            {
                try { callback(request); }
                catch (Exception error) { context.Log.Exception("Admission", error); }
            }
        }

        private void OnSession(SessionSnapshot snapshot)
        {
            // 同房间闪断重连期间复用相同 Epoch，保留本局准入请求；仅在退房、停用或切换新房间代次时清空
            if (snapshot.State == SessionState.Ended || snapshot.State == SessionState.Disabled ||
                snapshot.Epoch == 0 || (requestEpoch != 0 && snapshot.Epoch != requestEpoch))
            {
                LastRequest = null;
                requestEpoch = 0;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            session.AdmissionReceived -= OnRequest;
            session.SessionChanged -= OnSession;
            LastRequest = null;
            requestEpoch = 0;
            StartRequested = null;
        }
    }
}
