using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace MyVerseXRSDK
{
    /// <summary>
    /// Android 真机低功耗蓝牙马甲后端。
    /// 通过内置于 truegear_sdk.aar 的 MyVerseBleBridge 原生桥接类驱动 BLE 扫描、MTU 协商、
    /// GATT 连接与回压分包写入，彻底规避原厂 BluetoothLeConnectionService 的线程泄漏、
    /// UnityMain 2s 重连竞态与分包截断缺陷。
    /// </summary>
    internal sealed class AndroidBleVestBackend : IVestBackend
    {
        private static readonly DiscoveredVestDevice[] EmptyDevices = Array.Empty<DiscoveredVestDevice>();

#if UNITY_ANDROID && !UNITY_EDITOR
        private const string BleBridgeClassName = "com.myverse.xrsdk.vest.MyVerseBleBridge";
        private const string EffectClassName = "com.truegear.sdk.model.EffectObject";
        private const string TrackClassName = "com.truegear.sdk.model.TrackObject";
        private const string TrackJniDescriptor = "com/truegear/sdk/model/TrackObject";
        private const string TrackArrayFieldSignature = "[Lcom/truegear/sdk/model/TrackObject;";
        private const string BluetoothScanPermission = "android.permission.BLUETOOTH_SCAN";
        private const string BluetoothConnectPermission = "android.permission.BLUETOOTH_CONNECT";
        private const string LegacyBluetoothPermission = "android.permission.BLUETOOTH";
        private const string LegacyBluetoothAdminPermission = "android.permission.BLUETOOTH_ADMIN";
        private const double PermissionFocusReturnGraceSeconds = 1.2d;
        private const double PermissionDialogWatchdogSeconds = 15.0d;

        private readonly SdkLogger log;
        private readonly HashSet<string> pendingPermissions = new HashSet<string>(StringComparer.Ordinal);
        private AndroidJavaObject bleBridge;
        private bool permissionRequestInFlight;
        private bool permissionDenied;
        private bool sawUnfocusedDuringPermissionRequest;
        private double permissionRequestedAt;
        private double permissionRefocusedAt = -1d;
        private bool connecting;
        private string targetAddress = string.Empty;
        private string lastError = string.Empty;
        private int cachedSdkInt;

        internal AndroidBleVestBackend(SdkLogger log)
        {
            this.log = log;
        }

        public bool IsHardwareBle => true;
        public bool IsConnecting => (connecting || ReadBridgeFlag("isConnecting")) && !IsConnected;
        public bool IsConnected => ReadBridgeFlag("isReady");
        public string ConnectedAddress => targetAddress;
        public string LastError => lastError;

        public VestBackendAvailability CheckAvailability(out string reason)
        {
            string[] required = GetRequiredPermissions();
            for (int i = 0; i < required.Length; i++)
            {
                if (!Permission.HasUserAuthorizedPermission(required[i]))
                {
                    if (permissionDenied && !permissionRequestInFlight)
                    {
                        reason = "蓝牙权限已被拒绝：" + required[i];
                        lastError = reason;
                        return VestBackendAvailability.PermissionDenied;
                    }
                    reason = "等待授予蓝牙权限：" + required[i];
                    return VestBackendAvailability.PermissionRequired;
                }
            }
            permissionDenied = false;
            if (!IsBluetoothAdapterEnabled(out reason))
            {
                lastError = reason;
                return VestBackendAvailability.UnsupportedOrDisabled;
            }
            if (!EnsureServiceInitialized(out reason))
            {
                lastError = reason;
                return VestBackendAvailability.UnsupportedOrDisabled;
            }
            lastError = string.Empty;
            reason = string.Empty;
            return VestBackendAvailability.Ready;
        }

        public void RequestPermissions()
        {
            if (permissionRequestInFlight) return;
            string[] required = GetRequiredPermissions();
            var missing = new List<string>(required.Length);
            for (int i = 0; i < required.Length; i++)
            {
                if (!Permission.HasUserAuthorizedPermission(required[i])) missing.Add(required[i]);
            }
            if (missing.Count == 0) return;

            pendingPermissions.Clear();
            for (int i = 0; i < missing.Count; i++) pendingPermissions.Add(missing[i]);
            permissionRequestInFlight = true;
            permissionRequestedAt = Time.realtimeSinceStartupAsDouble;
            permissionRefocusedAt = -1d;
            sawUnfocusedDuringPermissionRequest = !Application.isFocused;
            var callbacks = new PermissionCallbacks();
            callbacks.PermissionGranted += OnPermissionGranted;
            callbacks.PermissionDenied += OnPermissionDenied;
            Permission.RequestUserPermissions(missing.ToArray(), callbacks);
        }

        public bool StartScanning()
        {
            if (bleBridge == null && !EnsureServiceInitialized(out lastError)) return false;
            try
            {
                int code = bleBridge.Call<int>("startScanning");
                if (code == 1) return true;
                if (code == 0)
                {
                    // 处于 Android 30s 扫描频率保护窗口，静默等待下一轮重试即可
                    return false;
                }
                lastError = "启动蓝牙低功耗扫描失败，返回码=" + code;
                return false;
            }
            catch (Exception exception)
            {
                lastError = "启动蓝牙扫描异常：" + exception.Message;
                log?.Exception("Vest", exception);
                return false;
            }
        }

        public IReadOnlyList<DiscoveredVestDevice> GetDiscoveredDevices()
        {
            if (bleBridge == null) return EmptyDevices;
            try
            {
                string[] pairs = bleBridge.Call<string[]>("getDiscoveredDevicePairs");
                if (pairs == null || pairs.Length < 2) return EmptyDevices;
                var result = new List<DiscoveredVestDevice>(pairs.Length / 2);
                for (int i = 0; i + 1 < pairs.Length; i += 2)
                {
                    string name = pairs[i];
                    string address = pairs[i + 1];
                    if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(address))
                    {
                        result.Add(new DiscoveredVestDevice(name, address));
                    }
                }
                return result;
            }
            catch (Exception exception)
            {
                log?.Exception("Vest", exception);
                return EmptyDevices;
            }
        }

        public bool Connect(string addressOrEndpoint)
        {
            if (string.IsNullOrWhiteSpace(addressOrEndpoint)) return false;
            if (bleBridge == null && !EnsureServiceInitialized(out lastError)) return false;
            try
            {
                targetAddress = addressOrEndpoint;
                connecting = bleBridge.Call<bool>("connect", addressOrEndpoint);
                if (!connecting) lastError = "蓝牙 GATT 发起连接失败：" + addressOrEndpoint;
                return connecting;
            }
            catch (Exception exception)
            {
                connecting = false;
                lastError = "蓝牙连接异常：" + exception.Message;
                log?.Exception("Vest", exception);
                return false;
            }
        }

        public void Disconnect()
        {
            connecting = false;
            targetAddress = string.Empty;
            if (!permissionRequestInFlight) permissionDenied = false;
            if (bleBridge == null) return;
            try
            {
                bleBridge.Call("disconnect");
            }
            catch (Exception exception)
            {
                log?.Exception("Vest", exception);
            }
        }

        public void Tick()
        {
            UpdatePermissionRequestWatchdog();
            if (connecting && (ReadBridgeFlag("isReady") || !ReadBridgeFlag("isConnecting")))
            {
                connecting = false;
            }
        }

        public bool TrySendEffect(VestEffectSpec effect, string rawJson, out string error)
        {
            if (bleBridge == null || !ReadBridgeFlag("isReady"))
            {
                error = "马甲蓝牙 GATT 特征尚未就绪";
                return false;
            }
            try
            {
                using var javaEffect = BuildJavaEffectObject(effect);
                if (!bleBridge.Call<bool>("playEffect", javaEffect))
                {
                    error = "马甲蓝牙写入通道未接受当前指令";
                    lastError = error;
                    return false;
                }
                error = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                error = "发送蓝牙震动指令失败：" + exception.Message;
                lastError = error;
                log?.Exception("Vest", exception);
                return false;
            }
        }

        public void Dispose()
        {
            Disconnect();
            pendingPermissions.Clear();
            permissionRequestInFlight = false;
            bleBridge?.Dispose();
            bleBridge = null;
        }

        private void OnPermissionGranted(string permissionName)
        {
            pendingPermissions.Remove(permissionName);
            if (pendingPermissions.Count == 0)
            {
                permissionRequestInFlight = false;
            }
        }

        private void OnPermissionDenied(string permissionName)
        {
            pendingPermissions.Remove(permissionName);
            permissionDenied = true;
            lastError = "用户拒绝授予蓝牙权限：" + permissionName;
            if (pendingPermissions.Count == 0)
            {
                permissionRequestInFlight = false;
            }
        }

        private void UpdatePermissionRequestWatchdog()
        {
            if (!permissionRequestInFlight) return;

            if (pendingPermissions.Count > 0)
            {
                pendingPermissions.RemoveWhere(Permission.HasUserAuthorizedPermission);
            }
            if (pendingPermissions.Count == 0)
            {
                permissionRequestInFlight = false;
                return;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            if (!Application.isFocused)
            {
                sawUnfocusedDuringPermissionRequest = true;
                permissionRefocusedAt = -1d;
                return;
            }
            if (sawUnfocusedDuringPermissionRequest && permissionRefocusedAt < 0d)
            {
                permissionRefocusedAt = now;
            }
            bool dismissedAfterRefocus = permissionRefocusedAt > 0d && (now - permissionRefocusedAt) >= PermissionFocusReturnGraceSeconds;
            bool dialogTimedOut = (now - permissionRequestedAt) >= PermissionDialogWatchdogSeconds;
            if (dismissedAfterRefocus || dialogTimedOut)
            {
                // 用户按系统返回键关闭权限弹窗或系统静默拦截而未触发回调时，解除挂起转入未授权终态
                pendingPermissions.Clear();
                permissionRequestInFlight = false;
                permissionDenied = true;
                if (string.IsNullOrEmpty(lastError)) lastError = "蓝牙权限请求未完成授权";
            }
        }

        private string[] GetRequiredPermissions()
        {
            if (cachedSdkInt == 0)
            {
                using var version = new AndroidJavaClass("android.os.Build$VERSION");
                cachedSdkInt = version.GetStatic<int>("SDK_INT");
            }
            return cachedSdkInt >= 31
                ? new[] { BluetoothScanPermission, BluetoothConnectPermission }
                : new[] { LegacyBluetoothPermission, LegacyBluetoothAdminPermission, Permission.FineLocation };
        }

        private static bool IsBluetoothAdapterEnabled(out string reason)
        {
            try
            {
                using var adapterClass = new AndroidJavaClass("android.bluetooth.BluetoothAdapter");
                using var adapter = adapterClass.CallStatic<AndroidJavaObject>("getDefaultAdapter");
                if (adapter == null)
                {
                    reason = "当前设备不支持蓝牙硬件";
                    return false;
                }
                if (!adapter.Call<bool>("isEnabled"))
                {
                    reason = "系统蓝牙未开启";
                    return false;
                }
                reason = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                reason = "检查系统蓝牙状态失败：" + exception.Message;
                return false;
            }
        }

        private bool EnsureServiceInitialized(out string reason)
        {
            if (bleBridge != null)
            {
                reason = string.Empty;
                return true;
            }
            try
            {
                using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var currentActivity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                if (currentActivity == null)
                {
                    reason = "无法获取 Unity Android currentActivity";
                    return false;
                }
                bleBridge = new AndroidJavaObject(BleBridgeClassName, currentActivity);
                reason = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                reason = "初始化马甲蓝牙桥接服务失败：" + exception.Message;
                log?.Exception("Vest", exception);
                return false;
            }
        }

        private bool ReadBridgeFlag(string methodName)
        {
            if (bleBridge == null) return false;
            try
            {
                return bleBridge.Call<bool>(methodName);
            }
            catch
            {
                return false;
            }
        }

        private static AndroidJavaObject BuildJavaEffectObject(VestEffectSpec effect)
        {
            var javaEffect = new AndroidJavaObject(EffectClassName);
            javaEffect.Set("name", effect.Name);
            javaEffect.Set("uuid", effect.Uuid);
            using (var booleanClass = new AndroidJavaClass("java.lang.Boolean"))
            using (var boxedKeep = booleanClass.GetStatic<AndroidJavaObject>(effect.Keep ? "TRUE" : "FALSE"))
            {
                javaEffect.Set("keep", boxedKeep);
            }

            IntPtr trackClassPtr = AndroidJNI.FindClass(TrackJniDescriptor);
            IntPtr trackArrayPtr = AndroidJNI.NewObjectArray(effect.Tracks.Length, trackClassPtr, IntPtr.Zero);
            try
            {
                for (int i = 0; i < effect.Tracks.Length; i++)
                {
                    using var javaTrack = BuildJavaTrackObject(effect.Tracks[i]);
                    AndroidJNI.SetObjectArrayElement(trackArrayPtr, i, javaTrack.GetRawObject());
                }
                IntPtr tracksFieldId = AndroidJNI.GetFieldID(javaEffect.GetRawClass(), "tracks", TrackArrayFieldSignature);
                AndroidJNI.SetObjectField(javaEffect.GetRawObject(), tracksFieldId, trackArrayPtr);
            }
            finally
            {
                if (trackArrayPtr != IntPtr.Zero) AndroidJNI.DeleteLocalRef(trackArrayPtr);
                if (trackClassPtr != IntPtr.Zero) AndroidJNI.DeleteLocalRef(trackClassPtr);
            }
            return javaEffect;
        }

        private static AndroidJavaObject BuildJavaTrackObject(VestTrackSpec track)
        {
            var javaTrack = new AndroidJavaObject(TrackClassName);
            javaTrack.Set("action_type", track.ActionType);
            javaTrack.Set("intensity_mode", track.IntensityMode);
            javaTrack.Set("once", track.Once);
            javaTrack.Set("stopName", track.StopName);
            javaTrack.Set("interval", track.Interval);
            javaTrack.Set("start_time", track.StartTime);
            javaTrack.Set("end_time", track.EndTime);
            javaTrack.Set("start_intensity", track.StartIntensity);
            javaTrack.Set("end_intensity", track.EndIntensity);

            IntPtr intArrayPtr = AndroidJNI.ToIntArray(track.Indices);
            try
            {
                IntPtr indexFieldId = AndroidJNI.GetFieldID(javaTrack.GetRawClass(), "index", "[I");
                AndroidJNI.SetObjectField(javaTrack.GetRawObject(), indexFieldId, intArrayPtr);
            }
            finally
            {
                if (intArrayPtr != IntPtr.Zero) AndroidJNI.DeleteLocalRef(intArrayPtr);
            }
            return javaTrack;
        }
#else
        internal AndroidBleVestBackend(SdkLogger log) { }
        public bool IsHardwareBle => false;
        public bool IsConnecting => false;
        public bool IsConnected => false;
        public string ConnectedAddress => string.Empty;
        public string LastError => "仅 Android 真机可用";
        public VestBackendAvailability CheckAvailability(out string reason)
        {
            reason = "仅 Android 真机可用";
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
            error = "仅 Android 真机可用";
            return false;
        }
        public void Dispose() { }
#endif
    }
}
