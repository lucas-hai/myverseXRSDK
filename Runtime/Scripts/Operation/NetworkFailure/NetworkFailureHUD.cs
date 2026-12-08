using UnityEngine;
using UnityEngine.Rendering;

namespace MyVerseXRSDK
{
    internal static class NetworkFailureHUD
    {
        private const string FallbackMaterialResourcesPath = "MVXRSDK/RegionTileMaterial";

        private static GameObject m_HudRoot;
        private static Material m_BgMaterial;
        private static Material m_TextMaterial;
        private static bool m_ShouldShow;

        public static void Init()
        {
            m_ShouldShow = false;
            EventSystem.AddEventListener(MVXRSDKEventType.SOCKET_RECONNECT_FAILED, Show);
            EventSystem.AddEventListener(MVXRSDKEventType.LOGIN_SUCCESS, Hide);
            MVXRSDK.OnSelfNodeRegistered -= OnSelfNodeRegistered;
            MVXRSDK.OnSelfNodeRegistered += OnSelfNodeRegistered;
            MVXRSDK.OnSelfNodeUnregistered -= OnSelfNodeUnregistered;
            MVXRSDK.OnSelfNodeUnregistered += OnSelfNodeUnregistered;
        }

        public static void UnInit()
        {
            EventSystem.RemoveEventListener(MVXRSDKEventType.SOCKET_RECONNECT_FAILED, Show);
            EventSystem.RemoveEventListener(MVXRSDKEventType.LOGIN_SUCCESS, Hide);
            MVXRSDK.OnSelfNodeRegistered -= OnSelfNodeRegistered;
            MVXRSDK.OnSelfNodeUnregistered -= OnSelfNodeUnregistered;
            Hide();
        }

        private static void OnSelfNodeRegistered(Transform newCamera)
        {
            if (!m_ShouldShow) return;
            // 断网期间相机晚注册或热替换：销毁旧节点上的 HUD 并在新相机前重建
            DestroyHudObjects();
            BuildHudOnCamera(newCamera);
        }

        private static void OnSelfNodeUnregistered()
        {
            // 保留 m_ShouldShow 状态以便新相机注册时补显，仅清理旧相机下的实例与材质
            DestroyHudObjects();
        }

        private static void Show()
        {
            m_ShouldShow = true;
            if (m_HudRoot != null) return;

            Transform camera = MVXRSDK.SelfTransform;
            if (camera == null)
            {
                MVXRSDKLog.Warning("NetworkFailureHUD:相机节点未就绪,将在注册相机节点后自动补显网络失败提示");
                return;
            }

            BuildHudOnCamera(camera);
        }

        private static void BuildHudOnCamera(Transform camera)
        {
            if (camera == null || m_HudRoot != null) return;

            // 容器节点：挂在相机前方 1m，保持 scale=1，避免子级被拉伸
            m_HudRoot = new GameObject("NetworkFailureHUD");
            m_HudRoot.transform.SetParent(camera, false);
            m_HudRoot.transform.localPosition = new Vector3(0f, 0f, 1f);
            m_HudRoot.transform.localRotation = Quaternion.identity;
            m_HudRoot.transform.localScale = Vector3.one;

            // 背景 Quad（容器的子节点，负责控制遮罩尺寸）
            var bgQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bgQuad.name = "Background";
            DestroyUnityObject(bgQuad.GetComponent<MeshCollider>());
            bgQuad.transform.SetParent(m_HudRoot.transform, false);
            bgQuad.transform.localPosition = new Vector3(0f, 0f, 0.1f);
            bgQuad.transform.localRotation = Quaternion.identity;
            bgQuad.transform.localScale = new Vector3(1.6f, 0.8f, 1f);

            m_BgMaterial = CreateHudBackgroundMaterial(new Color(0f, 0f, 0f, 0.9f));
            var bgRenderer = bgQuad.GetComponent<MeshRenderer>();
            if (bgRenderer != null && m_BgMaterial != null)
            {
                bgRenderer.sharedMaterial = m_BgMaterial;
            }

            // 文字节点（容器的子节点，位于相机侧，确保在 Quad 前方）
            var textGO = new GameObject("Text");
            textGO.transform.SetParent(m_HudRoot.transform, false);
            textGO.transform.localPosition = Vector3.zero;
            textGO.transform.localRotation = Quaternion.identity;
            textGO.transform.localScale = Vector3.one * 0.02f;

            var textMesh = textGO.AddComponent<TextMesh>();
            textMesh.text = "网络连接失败，请退出重试";
            textMesh.fontSize = 200;
            textMesh.color = Color.white;
            textMesh.alignment = TextAlignment.Center;
            textMesh.anchor = TextAnchor.MiddleCenter;
            textMesh.characterSize = 0.2f;

            // 克隆文字材质调整渲染队列并显式纳管，防止访问 renderer.material 产生未释放的材质克隆泄漏
            var textRenderer = textGO.GetComponent<MeshRenderer>();
            if (textRenderer != null && textRenderer.sharedMaterial != null)
            {
                m_TextMaterial = new Material(textRenderer.sharedMaterial)
                {
                    renderQueue = 5000
                };
                textRenderer.sharedMaterial = m_TextMaterial;
            }

            MVXRSDKLog.Warning("NetworkFailureHUD:网络重连失败,已显示提示遮罩");
        }

        private static Material CreateHudBackgroundMaterial(Color color)
        {
            // 优先复用包内 Resources 预置的透明 Unlit 材质，确保真机出包不会被 Shader Stripping 剥离
            var shipped = Resources.Load<Material>(FallbackMaterialResourcesPath);
            if (shipped != null)
            {
                var mat = new Material(shipped);
                mat.SetColor("_BaseColor", color);
                mat.SetColor("_Color", color);
                mat.SetInt("_ZWrite", 0);
                mat.renderQueue = 4999;
                return mat;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader != null)
            {
                var mat = new Material(shader);
                mat.SetColor("_BaseColor", color);
                mat.SetColor("_Color", color);
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.renderQueue = 4999;
                return mat;
            }

            shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
            if (shader != null)
            {
                return new Material(shader)
                {
                    color = color,
                    renderQueue = 4999
                };
            }

            // 极端无图形环境（如 batchmode -nographics）下返回 null 而不抛 ArgumentNullException，避免打断事件链
            return null;
        }

        private static void Hide()
        {
            m_ShouldShow = false;
            DestroyHudObjects();
        }

        private static void DestroyHudObjects()
        {
            if (m_HudRoot != null)
            {
                DestroyUnityObject(m_HudRoot);
                m_HudRoot = null;
            }
            if (m_BgMaterial != null)
            {
                DestroyUnityObject(m_BgMaterial);
                m_BgMaterial = null;
            }
            if (m_TextMaterial != null)
            {
                DestroyUnityObject(m_TextMaterial);
                m_TextMaterial = null;
            }
        }

        private static void DestroyUnityObject(Object obj)
        {
            if (obj == null || MVXRSDK.IsInHostOnDestroy) return;
            if (Application.isPlaying)
                Object.Destroy(obj);
            else
                Object.DestroyImmediate(obj);
        }
    }
}
