using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace MyVerseXRSDK
{
    internal class SpaceObstacles : MonoBehaviour
    {


        private ObstacleType m_ObstacleType;
        private float m_ObstacleRadius;
        private float m_ObstacleLength;
        private float m_ObstacleWidth;




        [Header("是否开启距离检测")]
        [SerializeField]
        private bool m_EnableDisMap;

        /// <summary>
        /// 距离检测阈值
        /// </summary> 
        [Header("距离检测阈值")]
        [SerializeField]
        private float m_DisMapThreshold = 1f;

        private const float VisibilityHysteresisMeters = 0.15f;

        private GameObject m_Container;
        private float m_EnterThresholdSqr;
        private float m_ExitThresholdSqr;

        private Vector2 m_ObstaclePos;
        private Vector2 m_XRPos;

        void Awake()
        {
            if (transform.childCount > 0)
            {
                m_Container = transform.GetChild(0).gameObject;
            }
        }

        void OnEnable()
        {
            // SelfTransform 改为每帧实时查询，支持自身节点运行时注册/热替换/注销
            MonoSystem.AddLateUpdateListener(OnLateUpdate);
        }

        void OnDisable()
        {
            MonoSystem.RemoveLateUpdateListener(OnLateUpdate);
        }

        void OnDestroy()
        {
            MonoSystem.RemoveLateUpdateListener(OnLateUpdate);
        }

        public void SetObstacleInfo(ObstacleType type, float radius, float length, float height)
        {
            m_ObstacleType = type;
            m_ObstacleRadius = radius;
            m_ObstacleLength = length;
            m_ObstacleWidth = height;

            // 预算障碍物进入/离开补偿平方阈值（带迟滞带避免玩家站在警戒边缘呼吸微动导致高频闪烁）
            float compensationSqr = type == ObstacleType.Oval
                ? radius * radius
                : Mathf.Max(length, height) * Mathf.Max(length, height);
            float enterDist = Mathf.Max(0f, m_DisMapThreshold);
            float exitDist = enterDist + VisibilityHysteresisMeters;
            m_EnterThresholdSqr = enterDist * enterDist + compensationSqr;
            m_ExitThresholdSqr = exitDist * exitDist + compensationSqr;
        }



        private void OnLateUpdate()
        {
            if (!m_EnableDisMap || m_Container == null)
            {
                return;
            }
            DistanceDetection();
        }

        private void DistanceDetection()
        {
            var xr = MVXRSDK.SelfTransform;
            if (xr == null) return;

            Transform referenceSpace = transform.parent != null ? transform.parent : MVXRSDK.XROffsetNode;
            MVXRSDK.ResolvePoseInParentSpace(xr, referenceSpace, out Vector3 selfInSpace, out _);

            m_ObstaclePos.x = transform.localPosition.x;
            m_ObstaclePos.y = transform.localPosition.z;
            m_XRPos.x = selfInSpace.x;
            m_XRPos.y = selfInSpace.z;

            float dx = m_ObstaclePos.x - m_XRPos.x;
            float dy = m_ObstaclePos.y - m_XRPos.y;
            float distSqr = dx * dx + dy * dy;

            bool currentlyActive = m_Container.activeSelf;
            float thresholdSqr = currentlyActive ? m_ExitThresholdSqr : m_EnterThresholdSqr;
            bool shouldActive = distSqr <= thresholdSqr;
            if (currentlyActive != shouldActive)
            {
                m_Container.SetActive(shouldActive);
            }
        }


    }
}