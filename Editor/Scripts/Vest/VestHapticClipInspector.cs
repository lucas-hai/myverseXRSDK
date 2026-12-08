using UnityEditor;
using UnityEngine;

namespace MyVerseXRSDK.Editor
{
    using MessageType = UnityEditor.MessageType;

    /// <summary>
    /// VestHapticClip 触觉资产可视化编辑器：按“震动 / 停顿”分卡片展示时间轴，
    /// 提供常用体感模板一键套用与「▶ 本机马甲试听」按钮，让策划无需改代码即可调优震感。
    /// </summary>
    [CustomEditor(typeof(VestHapticClip))]
    internal sealed class VestHapticClipInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            var regionProperty = serializedObject.FindProperty("region");
            var stepsProperty = serializedObject.FindProperty("steps");

            EditorGUILayout.LabelField("作用部位", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(regionProperty, new GUIContent("默认人体区域"));

            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("触觉时间轴（秒 + 0~1 强度）", EditorStyles.boldLabel);

            int removeAt = -1;
            for (int i = 0; i < stepsProperty.arraySize; i++)
            {
                var element = stepsProperty.GetArrayElementAtIndex(i);
                var isPause = element.FindPropertyRelative("isPause");
                var duration = element.FindPropertyRelative("durationSeconds");
                var amplitude = element.FindPropertyRelative("amplitude");
                var envelope = element.FindPropertyRelative("envelope");

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField($"段 #{i + 1}", EditorStyles.boldLabel, GUILayout.Width(52f));
                        int selectedKind = EditorGUILayout.Popup(isPause.boolValue ? 1 : 0, new[] { "震动段", "静默停顿段" });
                        isPause.boolValue = selectedKind == 1;
                        if (GUILayout.Button("删除", GUILayout.Width(48f))) removeAt = i;
                    }

                    duration.floatValue = EditorGUILayout.Slider(
                        isPause.boolValue ? "停顿时长 (秒)" : "持续时长 (秒)",
                        Mathf.Max(0.02f, duration.floatValue),
                        0.02f,
                        5f);

                    if (!isPause.boolValue)
                    {
                        if (amplitude.floatValue <= 0f) amplitude.floatValue = 0.565f;
                        amplitude.floatValue = EditorGUILayout.Slider("震动强度 (0~1)", amplitude.floatValue, 0.05f, 1f);
                        EditorGUILayout.PropertyField(envelope, new GUIContent("强度包络"));
                    }
                }
            }

            if (removeAt >= 0) stepsProperty.DeleteArrayElementAtIndex(removeAt);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("+ 添加震动段"))
                {
                    AppendStep(stepsProperty, VestHapticStep.Vibrate(0.2f, VestStrength.Medium));
                }
                if (GUILayout.Button("+ 添加停顿段"))
                {
                    AppendStep(stepsProperty, VestHapticStep.Pause(0.1f));
                }
            }

            serializedObject.ApplyModifiedProperties();

            EditorGUILayout.Space(8f);
            DrawPresetTemplates((VestHapticClip)target);
            EditorGUILayout.Space(8f);
            DrawLivePreviewControls((VestHapticClip)target);
        }

        private static void AppendStep(SerializedProperty stepsProperty, VestHapticStep step)
        {
            int index = stepsProperty.arraySize;
            stepsProperty.InsertArrayElementAtIndex(index);
            var element = stepsProperty.GetArrayElementAtIndex(index);
            element.FindPropertyRelative("isPause").boolValue = step.isPause;
            element.FindPropertyRelative("durationSeconds").floatValue = step.durationSeconds;
            element.FindPropertyRelative("amplitude").floatValue = step.amplitude;
            element.FindPropertyRelative("envelope").enumValueIndex = (int)step.envelope;
        }

        private static void DrawPresetTemplates(VestHapticClip clip)
        {
            EditorGUILayout.LabelField("快捷体感模板（点击后可继续微调）", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("标准受击"))
                {
                    ApplyTemplate(clip, VestRegion.Front,
                        VestHapticStep.Vibrate(0.2f, VestStrength.Medium, VestEnvelope.Constant));
                }
                if (GUILayout.Button("重击冲击"))
                {
                    ApplyTemplate(clip, VestRegion.WholeBody,
                        VestHapticStep.Vibrate(0.32f, VestStrength.Heavy, VestEnvelope.FadeOut));
                }
                if (GUILayout.Button("左胸心跳"))
                {
                    ApplyTemplate(clip, VestRegion.LeftChest,
                        VestHapticStep.Vibrate(0.12f, 0.55f, VestEnvelope.Pulse),
                        VestHapticStep.Pause(0.10f),
                        VestHapticStep.Vibrate(0.16f, 0.80f, VestEnvelope.Pulse));
                }
                if (GUILayout.Button("爆炸余波"))
                {
                    ApplyTemplate(clip, VestRegion.WholeBody,
                        VestHapticStep.Vibrate(0.15f, VestStrength.Max, VestEnvelope.Constant),
                        VestHapticStep.Pause(0.06f),
                        VestHapticStep.Vibrate(0.45f, 0.75f, VestEnvelope.FadeOut));
                }
            }
        }

        private static void ApplyTemplate(VestHapticClip clip, VestRegion region, params VestHapticStep[] steps)
        {
            GUI.FocusControl(null);
            Undo.RecordObject(clip, "套用触觉模板");
            clip.region = region;
            clip.steps = steps;
            EditorUtility.SetDirty(clip);
        }

        private static void DrawLivePreviewControls(VestHapticClip clip)
        {
            EditorGUILayout.LabelField("本机穿戴试听", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("▶ 本机马甲试听", GUILayout.Height(28f)))
                {
                    VestDebugWindow.PreviewClip(clip);
                }
                if (GUILayout.Button("■ 停止", GUILayout.Width(68f), GUILayout.Height(28f)))
                {
                    VestDebugWindow.StopPreview();
                }
                if (GUILayout.Button("打开调试面板", GUILayout.Width(100f), GUILayout.Height(28f)))
                {
                    VestDebugWindow.Open();
                }
            }
            EditorGUILayout.HelpBox("试听自动连接本机 Windows TrueGear Player，无需打包 APK 或进入 Play 模式。", MessageType.None);
        }
    }
}
