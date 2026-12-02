using UnityEngine;

namespace MyVerseXRSDK
{
    public enum RecordingTargetKind { Device, Camera }

    /// <summary>远端限时录制请求；SDK不持有录制任务或文件。</summary>
    public sealed class RecordingRequest
    {
        public RecordingTargetKind TargetKind { get; set; }
        public string TargetId { get; set; }
        public int DurationSeconds { get; set; } = 60;
        public string FileName { get; set; }
        /// <summary>可选：录前要转去的机位编号（0–254，0为初始#0正中心；null表示不传且不移动云台）。</summary>
        public int? Preset { get; set; }
        /// <summary>可选：发出转位指令后多久开始录制（0同时开录，大于0延迟秒数，-1电机停稳即录；null表示不传）。</summary>
        public double? DelaySeconds { get; set; }
        /// <summary>可选：本段采集完成后是否自动归位回#0正中心（null表示不传，显式false也会透传）。</summary>
        public bool? ResetAfter { get; set; }
    }

    /// <summary>导演仲裁请求；AutoCamera是借用的本机候选相机，不随请求发送到服务端。</summary>
    public sealed class DirectorRequest
    {
        public string Source { get; set; }
        public int Lenses { get; set; } = 1;
        public int DurationSeconds { get; set; } = 10;
        public bool Record { get; set; }
        /// <summary>Record为true时使用的录制名称；协议约定不含扩展名，SDK原样透传而不增删后缀。</summary>
        public string FileName { get; set; }
        public Camera AutoCamera { get; set; }
    }

}
