using System;
using System.Collections.Generic;

namespace MyVerseXRSDK
{
    internal enum VestBackendAvailability
    {
        Ready = 0,
        PermissionRequired = 1,
        PermissionDenied = 2,
        UnsupportedOrDisabled = 3
    }

    internal readonly struct DiscoveredVestDevice
    {
        internal string Name { get; }
        internal string Address { get; }

        internal DiscoveredVestDevice(string name, string address)
        {
            Name = name ?? string.Empty;
            Address = address ?? string.Empty;
        }
    }

    /// <summary>马甲底层硬件（Android BLE）或调试通道（PC TrueGear Player）统一传输后端。</summary>
    internal interface IVestBackend : IDisposable
    {
        /// <summary>是否为需要蓝牙扫描匹配名称的真机 BLE 后端。</summary>
        bool IsHardwareBle { get; }

        /// <summary>底层连接是否正在建立中。</summary>
        bool IsConnecting { get; }

        /// <summary>底层硬件 GATT 特征或调试 WebSocket 是否已就绪可写。</summary>
        bool IsConnected { get; }

        /// <summary>当前已连接或正在连接的目标地址。</summary>
        string ConnectedAddress { get; }

        /// <summary>最近一次底层传输错误描述。</summary>
        string LastError { get; }

        VestBackendAvailability CheckAvailability(out string reason);
        void RequestPermissions();
        bool StartScanning();
        IReadOnlyList<DiscoveredVestDevice> GetDiscoveredDevices();
        bool Connect(string addressOrEndpoint);
        void Disconnect();
        void Tick();
        bool TrySendEffect(VestEffectSpec effect, string rawJson, out string error);
    }

    /// <summary>非 Android 且未连接本机调试器时的静默空后端。</summary>
    internal sealed class NoopVestBackend : IVestBackend
    {
        private static readonly DiscoveredVestDevice[] EmptyDevices = Array.Empty<DiscoveredVestDevice>();
        public bool IsHardwareBle => false;
        public bool IsConnecting => false;
        public bool IsConnected => false;
        public string ConnectedAddress => string.Empty;
        public string LastError => string.Empty;

        public VestBackendAvailability CheckAvailability(out string reason)
        {
            reason = "当前平台无原生蓝牙马甲驱动，可连接本机 TrueGear Player 调试";
            return VestBackendAvailability.UnsupportedOrDisabled;
        }

        public void RequestPermissions() { }
        public bool StartScanning() => false;
        public IReadOnlyList<DiscoveredVestDevice> GetDiscoveredDevices() => EmptyDevices;
        public bool Connect(string addressOrEndpoint) => false;
        public void Disconnect() { }
        public void Tick() { }

        public bool TrySendEffect(VestEffectSpec effect, string rawJson, out string error)
        {
            error = "马甲硬件或本机 TrueGear Player 尚未连接";
            return false;
        }

        public void Dispose() { }
    }
}
