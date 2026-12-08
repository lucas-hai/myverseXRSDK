using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace MyVerseXRSDK.Editor
{
    using MessageType = UnityEditor.MessageType;
    using SessionState = UnityEditor.SessionState;

    /// <summary>
    /// 触觉马甲本机调试面板：直连 Windows 本机 TrueGear Player，
    /// 支持人体空间方位/解剖区域试听、VestHapticClip 资产一键试听，以及 Play 模式运行态自动预览接管。
    /// </summary>
    public sealed class VestDebugWindow : EditorWindow
    {
        private const string ReconnectSessionKey = "MyVerseXRSDK.VestDebugWindow.Reconnect";
        private const string EndpointSessionKey = "MyVerseXRSDK.VestDebugWindow.Endpoint";

        private TrueGearPlayerClient player;
        private VestPulseScheduler scheduler;
        private Vector2 scrollPosition;
        private string playerUrl = VestOptions.DefaultLocalPlayerWebSocketUrl;
        private float singleDurationSeconds = 0.2f;
        private float singleAmplitude = 0.565f;
        private VestEnvelope singleEnvelope = VestEnvelope.Constant;
        private VestRegion customRegion = VestRegion.LeftChest;
        private VestRegion sequenceRegion = VestRegion.WholeBody;
        private List<VestHapticStep> sequenceSteps;
        private string playbackHint = "点击任意人体区域按钮或在 VestHapticClip 资产上点「本机马甲试听」，穿戴马甲确认体感。";
        private bool sinkRegistered;

        [MenuItem("MyVerse/XRSDK/马甲调试面板")]
        public static VestDebugWindow Open()
        {
            var window = GetWindow<VestDebugWindow>("马甲调试");
            window.minSize = new Vector2(410f, 470f);
            window.Show();
            return window;
        }

        /// <summary>在编辑态或运行态直接试听一份 VestHapticClip 触觉资产。</summary>
        public static void PreviewClip(VestHapticClip clip)
        {
            if (clip == null) return;
            Open().EnqueueClipPreview(clip, clip.region);
        }

        /// <summary>清空当前试听队列。</summary>
        public static void StopPreview()
        {
            if (!HasOpenInstances<VestDebugWindow>()) return;
            GetWindow<VestDebugWindow>("马甲调试", focus: false).ClearPendingQueue();
        }

        private void OnEnable()
        {
            player = new TrueGearPlayerClient();
            scheduler = new VestPulseScheduler(() => EditorApplication.timeSinceStartup, 0.08f, 256);
            if (sequenceSteps == null || sequenceSteps.Count == 0) ResetDefaultSequence();
            playerUrl = SessionState.GetString(EndpointSessionKey, VestOptions.DefaultLocalPlayerWebSocketUrl);

            EditorApplication.update += OnEditorTick;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            if (SessionState.GetBool(ReconnectSessionKey, false))
            {
                ConnectPlayer();
            }
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorTick;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            UnregisterPreviewSink();
            scheduler?.Clear();
            player?.Dispose();
            player = null;
        }

        private void OnDestroy()
        {
            SessionState.EraseBool(ReconnectSessionKey);
        }

        private void OnGUI()
        {
            scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);
            DrawConnectionSection();
            EditorGUILayout.Space(8f);
            DrawBodyRegionSection();
            EditorGUILayout.Space(8f);
            DrawSequenceSection();
            EditorGUILayout.EndScrollView();
        }

        private void DrawConnectionSection()
        {
            EditorGUILayout.LabelField("本机 TrueGear Player 连接", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                playerUrl = EditorGUILayout.TextField("服务地址", playerUrl);
                if (EditorGUI.EndChangeCheck())
                {
                    SessionState.SetString(EndpointSessionKey, playerUrl ?? string.Empty);
                }
                if (GUILayout.Button("默认", GUILayout.Width(48f)))
                {
                    playerUrl = VestOptions.DefaultLocalPlayerWebSocketUrl;
                    SessionState.SetString(EndpointSessionKey, playerUrl);
                    GUI.FocusControl(null);
                }
            }

            EditorGUILayout.HelpBox(BuildStatusText(), ResolveStatusMessageType());

            using (new EditorGUILayout.HorizontalScope())
            {
                bool activeSocket = player != null && (player.IsConnected || player.IsConnecting);
                if (!activeSocket)
                {
                    if (GUILayout.Button("连接 Player")) ConnectPlayer();
                }
                else if (GUILayout.Button("断开 Player"))
                {
                    SessionState.EraseBool(ReconnectSessionKey);
                    DisconnectPlayer();
                }

                using (new EditorGUI.DisabledScope(scheduler == null || scheduler.PendingCount == 0))
                {
                    if (GUILayout.Button("停止排队段")) ClearPendingQueue();
                }
            }
        }

        private void DrawBodyRegionSection()
        {
            EditorGUILayout.LabelField("人体空间方位与部位试听", EditorStyles.boldLabel);
            singleDurationSeconds = EditorGUILayout.Slider("持续时长 (秒)", singleDurationSeconds, 0.05f, 3f);
            singleAmplitude = EditorGUILayout.Slider("归一化强度 (0~1)", singleAmplitude, 0.05f, 1f);
            singleEnvelope = (VestEnvelope)EditorGUILayout.EnumPopup("包络曲线", singleEnvelope);

            EditorGUILayout.Space(4f);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("左前 (FrontLeft)")) TriggerRegionImpulse(VestRegion.FrontLeft);
                if (GUILayout.Button("正前 (Front)")) TriggerRegionImpulse(VestRegion.Front);
                if (GUILayout.Button("右前 (FrontRight)")) TriggerRegionImpulse(VestRegion.FrontRight);
            }
            if (GUILayout.Button("全身躯干 (WholeBody)", GUILayout.Height(26f)))
            {
                TriggerRegionImpulse(VestRegion.WholeBody);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("左后 (BackLeft)")) TriggerRegionImpulse(VestRegion.BackLeft);
                if (GUILayout.Button("正后 (Back)")) TriggerRegionImpulse(VestRegion.Back);
                if (GUILayout.Button("右后 (BackRight)")) TriggerRegionImpulse(VestRegion.BackRight);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                customRegion = (VestRegion)EditorGUILayout.EnumPopup("局部解剖部位", customRegion);
                if (GUILayout.Button("试听该部位", GUILayout.Width(96f))) TriggerRegionImpulse(customRegion);
            }
        }

        private void DrawSequenceSection()
        {
            EditorGUILayout.LabelField("时间轴多段试听", EditorStyles.boldLabel);
            sequenceRegion = (VestRegion)EditorGUILayout.EnumPopup("目标部位", sequenceRegion);

            int removeIndex = -1;
            for (int i = 0; i < sequenceSteps.Count; i++)
            {
                var step = sequenceSteps[i];
                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField($"#{i + 1}", GUILayout.Width(24f));
                    int kind = EditorGUILayout.Popup(step.isPause ? 1 : 0, new[] { "震动", "停顿" }, GUILayout.Width(52f));
                    float duration = EditorGUILayout.FloatField(step.durationSeconds, GUILayout.Width(48f));
                    EditorGUILayout.LabelField("s", GUILayout.Width(12f));
                    if (kind == 1)
                    {
                        EditorGUILayout.LabelField("（静默间隔）");
                        sequenceSteps[i] = VestHapticStep.Pause(Mathf.Max(0.02f, duration));
                    }
                    else
                    {
                        float amplitude = EditorGUILayout.Slider(step.amplitude <= 0f ? 0.565f : step.amplitude, 0.05f, 1f);
                        var envelope = (VestEnvelope)EditorGUILayout.EnumPopup(step.envelope, GUILayout.Width(82f));
                        sequenceSteps[i] = VestHapticStep.Vibrate(Mathf.Max(0.02f, duration), amplitude, envelope);
                    }
                    if (GUILayout.Button("×", GUILayout.Width(22f))) removeIndex = i;
                }
            }
            if (removeIndex >= 0) sequenceSteps.RemoveAt(removeIndex);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("+ 震动段")) sequenceSteps.Add(VestHapticStep.Vibrate(0.2f, VestStrength.Medium));
                if (GUILayout.Button("+ 停顿段")) sequenceSteps.Add(VestHapticStep.Pause(0.1f));
                if (GUILayout.Button("重置示例")) ResetDefaultSequence();
                if (GUILayout.Button("▶ 试听序列")) TriggerSequence();
            }

            EditorGUILayout.Space(4f);
            EditorGUILayout.HelpBox(
                playbackHint + "\n保持连接进入 Play 模式时，运行态 client.Vest 的触觉输出也会自动转发到本机 Player。",
                MessageType.None);
        }

        private void EnqueueClipPreview(VestHapticClip clip, VestRegion region)
        {
            scheduler.Clear();
            EnsureConnectingIfIdle();
            var steps = clip.CaptureSteps();
            var result = scheduler.EnqueueSequence(VestTopology.GetRegionMotors(region), steps);
            playbackHint = result.Success
                ? $"正在试听触觉资产 [{clip.name}]（部位：{region}，共 {steps.Length} 段）。"
                : "试听失败：" + result.Message;
            Repaint();
        }

        private void ClearPendingQueue()
        {
            scheduler?.Clear();
            playbackHint = "待发送的试听队列已清空。";
            Repaint();
        }

        private void ConnectPlayer()
        {
            if (player == null) return;
            if (player.Connect(playerUrl, out string error))
            {
                SessionState.SetBool(ReconnectSessionKey, true);
                playbackHint = "正在连接本机 TrueGear Player…";
            }
            else
            {
                SessionState.EraseBool(ReconnectSessionKey);
                playbackHint = error;
            }
            Repaint();
        }

        private void DisconnectPlayer()
        {
            UnregisterPreviewSink();
            scheduler?.Clear();
            player?.Disconnect();
            playbackHint = "已断开本机 TrueGear Player。";
            Repaint();
        }

        private void TriggerRegionImpulse(VestRegion region)
        {
            EnsureConnectingIfIdle();
            var step = VestHapticStep.Vibrate(singleDurationSeconds, singleAmplitude, singleEnvelope);
            var result = scheduler.EnqueueImpulse(VestTopology.GetRegionMotors(region), step);
            playbackHint = result.Success
                ? $"已触发 [{region}]：{singleDurationSeconds:0.00}s，强度 {singleAmplitude:0.00}，包络 {singleEnvelope}。"
                : "入队失败：" + result.Message;
            Repaint();
        }

        private void TriggerSequence()
        {
            EnsureConnectingIfIdle();
            var result = scheduler.EnqueueSequence(VestTopology.GetRegionMotors(sequenceRegion), sequenceSteps);
            playbackHint = result.Success
                ? $"已将 {sequenceSteps.Count} 段序列加入 [{sequenceRegion}] 试听队列。"
                : "序列入队失败：" + result.Message;
            Repaint();
        }

        private void EnsureConnectingIfIdle()
        {
            if (player != null && !player.IsConnected && !player.IsConnecting)
            {
                ConnectPlayer();
            }
        }

        private void OnEditorTick()
        {
            if (player == null) return;
            bool wasConnected = player.IsConnected;
            string previousError = player.LastError;
            int previousSent = player.SentCount;

            player.Tick();
            SyncPreviewSinkRegistration();

            if (player.IsConnected)
            {
                scheduler.Tick((_, json) => player.TryEnqueueEffectJson(json, out string _));
            }
            else if (!player.IsConnecting && !string.IsNullOrEmpty(player.LastError))
            {
                SessionState.EraseBool(ReconnectSessionKey);
                scheduler.Clear();
            }

            if (wasConnected != player.IsConnected ||
                previousSent != player.SentCount ||
                !string.Equals(previousError, player.LastError, StringComparison.Ordinal))
            {
                Repaint();
            }
        }

        private void SyncPreviewSinkRegistration()
        {
            bool shouldRegister = player != null && player.IsConnected;
            if (shouldRegister && !sinkRegistered)
            {
                VestService.EditorPreviewSink = ForwardRuntimePreviewJson;
                sinkRegistered = true;
            }
            else if (!shouldRegister && sinkRegistered)
            {
                UnregisterPreviewSink();
            }
        }

        private void UnregisterPreviewSink()
        {
            if (!sinkRegistered) return;
            if (VestService.EditorPreviewSink == ForwardRuntimePreviewJson)
            {
                VestService.EditorPreviewSink = null;
            }
            sinkRegistered = false;
        }

        private bool ForwardRuntimePreviewJson(string effectJson)
        {
            if (player == null || !player.IsConnected) return false;
            bool sent = player.TryEnqueueEffectJson(effectJson, out _);
            if (sent)
            {
                playbackHint = "已转发 Play 模式运行态 client.Vest 触觉指令至本机 Player。";
                Repaint();
            }
            return sent;
        }

        private void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.ExitingPlayMode)
            {
                scheduler?.Clear();
            }
        }

        private void ResetDefaultSequence()
        {
            sequenceSteps = new List<VestHapticStep>
            {
                VestHapticStep.Vibrate(0.18f, 0.62f, VestEnvelope.FadeIn),
                VestHapticStep.Pause(0.08f),
                VestHapticStep.Vibrate(0.24f, 0.78f, VestEnvelope.FadeOut)
            };
        }

        private string BuildStatusText()
        {
            if (player == null) return "未初始化";
            if (player.IsConnected)
            {
                return $"已连接本机 TrueGear Player（累计发送 {player.SentCount} 段，排队中 {scheduler.PendingCount} 段）";
            }
            if (player.IsConnecting) return "正在连接本机 TrueGear Player…";
            if (!string.IsNullOrEmpty(player.LastError))
            {
                return player.LastError + "\n请确认 Windows 端 TrueGear Player 已启动并已配对马甲。";
            }
            return "尚未连接本机 TrueGear Player";
        }

        private MessageType ResolveStatusMessageType()
        {
            if (player != null && !string.IsNullOrEmpty(player.LastError)) return MessageType.Warning;
            return MessageType.Info;
        }
    }
}
