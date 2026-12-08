# Changelog

本文件记录 MyVerse XR SDK 所有版本的变更。

格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，版本号遵循 [SemVer](https://semver.org/lang/zh-CN/)。

---

## [4.1.1] - 2026-12-08

- **全面切入 Unity 6 基线（停止支持 Unity 6 以下版本）**：
  - `package.json` 最低引擎要求由 `2022.3` 升级至 `6000.0`（兼容 Unity 6.0 ~ 6.3+ LTS），不再支持 Unity 2022 及以下版本，并清理旧版条件编译分支。
  - 随包依赖全面升级至 Unity 6 正式版：`com.unity.webrtc` 升级至 `3.0.0` 正式版（含 Android 16KB 页对齐与 `VideoStreamTrack` 启动修复），`com.unity.render-pipelines.universal` 升级至 `17.0.3`，`com.unity.nuget.newtonsoft-json` 升级至 `3.2.2`。

## [4.1.0] - 2026-12-07

- 新增人体空间触觉马甲域服务 `SdkClient.Vest`（`VestService`）、配置开关 `SdkOptions.EnableVest`（默认关闭，不弹蓝牙权限、不轮询中控）以及可复用触觉资产 `VestHapticClip`（`Create → MyVerse XR SDK → Vest Haptic Clip`）：
  - 对外屏蔽底层硬件马达编号、协议状态码与发送节流参数，仅暴露空间定向受击 `PlayHit`、触觉资产播放 `Play(VestHapticClip)`、归一化部位冲量 `SendImpulse`（`0~1` 强度 + 秒单位）与动态开关 `SetEnabled`；
  - 后台全自动托管中控 `/v1/open/api/vest` 配对轮询、Android 多权限申请与弹窗返回自愈、MTU 协商与 GATT 回压分包桥接（内置 `MyVerseBleBridge` 与 ProGuard 保活规则于 `Runtime/Plugins/Android/truegear_sdk.aar`，移除对外部 `Gson` / `ActivityCompat` 的隐式类依赖）、中途掉线重连、80ms 真实时间硬件写节流、即时受击穿透静默停顿及退出解绑；
  - 新增 `VestHapticClip` 可视化一键试听 Inspector 与 **MyVerse → XRSDK → 马甲调试面板**（`VestDebugWindow`），直连 Windows 本机 TrueGear Player 支持编辑态资产试听与 Play 模式运行态自动预览。
- `Samples/EditorDemos` 新增第八个独立接入示例场景 `08_Vest`（`VestExample`）与示例资产 `Config/EditorDemoVestClip.asset`，同步接入场景构建器、发布脱敏工具与自动化场景冒烟测试。
- 全模块稳定性与发布门禁加固：
  - 修复推流活跃或延迟关闭期宿主 `OnDestroy` 导致的 `MVXRSDK.Create` 单例槽位锁死，并在 `SubsystemRegistration` 增加失效实例兜底回收；
  - `MediaAudioFeeder` 监听音频设备变更自动恢复驱动并防虚拟化静音，`GameAudioBuffer` 支持 1–8 声道环绕声下混，`SdpMunger.SetBandwidth` 遵循 RFC 4566 行序且 `ValidateVideoPayload` 排除 `rtx`/`red`/`ulpfec` 伪视频轨，`RenderTextureStreamSource` 改为相位累加帧节拍消除 72Hz/90Hz 混叠掉帧，同 URL 开流续期支持热切导演自动相机；
  - `Directory` 模式目录发现失败支持周期重试自愈，`UnityNetworkSocket` 关闭前非阻塞排空离线状态帧，`AdmissionService` 同代次重连保留准入请求，`WebSocketUpgrade` 兼容 TLS 1.2/1.3；
  - `RegionDataSeal` 归一化 `-0.0f` 符号位并补齐地块编辑器/出包几何与重复 ID 校验，批处理模式启动同步执行旧版地块迁移；`NetworkAnimation` 避免篡改共享动画资产，虚影显示与行走切换增加迟滞带与 5Hz 去抖；
  - `prepare-package.py` 将全部 EditMode 边界单测纳入发版门禁，`publish-package.ps1` 精确匹配目标版本变更日志，`check-staged-demo.py` 扩展校验全部 8 个暂存示例场景；移除未使用的 `SharpZipLib`/`zlib.net` 依赖与历史遗留空目录。

## [4.0.0-preview.7] - 2026-12-07

- 修复同房间 WebSocket 重连代次与推流保护：`NativeSessionConnection` 在重连握手与重登期间保持 `SessionState.Reconnecting`，`SessionService.ResumeOrBeginSession` 在重连回同一 `RoomId` 时复用当前 `SessionEpoch` 并保留 `DeviceStore` 远端设备缓存，不再因 `Epoch` 递增而误停正在进行的独立 WHIP 推流。
- 修复“握手即断”无限重连风暴与登录失败死锁：`SocketMessageTransport` 改为在 `logic.Binding` 登录确认成功后（`ConfirmSession`）才重置重连计数，登录报错或超时转入 `FailSession` 关闭套接口并执行指数退避重试。
- 增加长时断网耗尽重试后的轮询自愈：因网络中断进入 `SessionState.Failed` 后，中控分配轮询一旦恢复连通并返回原房间地址将自动重连恢复（服务端主动踢线 `[3]` 除外，避免抢连死循环）。
- 加固底层 WebSocket 握手与保活：`WebSocketUpgrade` 为 `TcpClient.ConnectAsync` / TLS 握手绑定 `CancellationToken` 关闭回调，开启系统 TCP `KeepAlive` 并将 WebSocket 保活间隔收紧至 15 秒；同时修正 `03_Business` 示例录制菜单文案为 `业务/按配置发起远端录制`。

## [4.0.0-preview.6] - 2026-12-04

- `StreamingService` 升级 `WebRTC.Update()` 为客户端推流域常驻驱动（安全释放后统一停止），消除跨多轮推流频繁启停协程及早于 `VideoStreamTrack` 延迟释放窗口停泵导致的渲染线程悬垂纹理缓冲；`WebRtcMediaPeer.Dispose` 时优先停用音视频轨道切断送帧以加速硬件编码器释放。
- 新增建连首帧视频出包快速探针：`MediaOptions` / `StreamConfigAsset` 增加 `FirstVideoPacketTimeoutSeconds`（默认 `1.5s`），建连后首包发出前高频探测 `outbound-rtp(video)` 字节数，抢在接收端单轨收集截断前快速触发自愈重连。
- `CameraStreamSource` 补充 `gameObject.activeInHierarchy` 激活层级校验，拒绝绑定失活层级相机并在转场隐藏相机节点时自动清源恢复黑帧。

## [4.0.0-preview.5] - 2026-12-02

- 远端录制新增真实摄像头云台可选参数：`RecordingRequest` 增加 `Preset`（`int?`，`0–254`，`0` 为 `#0` 正中心）、`DelaySeconds`（`double?`，对应协议 `delaySec`：`0` 同时开录、`> 0` 延迟秒数、`-1` 播控自动检测电机停稳即录）、`ResetAfter`（`bool?`，录完是否自动归位 `#0` 正中心）。未传（`null`）时不写入 Protobuf `optional` 存在位（维持原地直接录），显式传 `0` 或 `false` 均完整透传；本地拦截越界预置位与非法延迟并以 `InvalidArgument` 拒绝。
- 同步更新 `03_Business` 示例场景与 `BusinessExample` Inspector 配置，支持在编辑器直接配置设备/真实摄像头录制目标与云台可选参数。
- 同步通用 Protobuf 生成文件（`Logic.cs` / `Ws.cs` 收归 `MyVerseXRSDK.Protocol` 命名空间），完成内部传输与消息映射适配，公开业务契约保持兼容。
- 随包文档补充双大版本轨道说明：`#main` 持续跟进 4.x 最新版，`#release/3.x` 供旧工程持续跟进 3.x 热修。

## [4.0.0-preview.4] - 2026-11-30

- 加固推流状态机防重入：`StreamSessionController` 在源准备（`beginning`）、握手（`Starting`）、推流（`Streaming`）、等待释放（`Stopping`）及恢复（`Recovering`）期间收到相同 `whipUrl` 一律视为续期幂等忽略，避免重复建连或误清自动相机源。
- 增加硬编异步释放冷却与视频停流自愈：`MediaOptions` / `StreamConfigAsset` 新增 `ReconnectCooldownSeconds`（默认 `0.5s`）与 `VideoStallTimeoutSeconds`（默认 `8s`）；旧原生 `WebRtcMediaPeer` 释放后等待冷却期满才允许重建（缓解 PICO `MediaCodec` 抢占失败），建连后视频持续 0 字节发送达到阈值自动触发恢复重连。
- 强化发 Offer 前双轨就绪校验：`WebRtcMediaPeer` 在 `CreateOffer` 前校验音视频双轨均处于 `Enabled` 且 `Live` 状态并在运行期等待首帧渲染与 `WebRTC.Update` 抓帧；`SdpMunger` 新增 `ContainsAudioOpus` 校验，确保双轨 H.264 + Opus 就绪后再发起 WHIP 协商。
- `NativeMessageReceiver` 收到 `NotifyLivePush` 时过滤非本机 `DeviceId` 的控制通知（未填 `DeviceId` 保持兼容）。
- 说明：当前 `NotifyLive` Protobuf 协议不含 `durationSec`，本地不做倒计时停推；Editor 自动导入与测试不代替 PICO 真机 `MediaCodec` 与真实 WHIP 接收端长稳验收。

## [4.0.0-preview.3] - 2026-11-18

- 04 和 07 共享可选的示例画质配置；默认示例资产为 640×360、30 fps，清空引用使用 SDK 默认 1280×720、30 fps。
- 宿主工程升级为 Unity 6.3，SDK 最低 Unity 版本仍为 2022.3；不将 Editor 的导入验证当作 PICO/Vulkan 或真实接收端验收。

- 业务撤销空间参考帧时，不再取消尚未完成的目录发现或分房；构建按 Player 的 Resources 键校验唯一地块，不接受备份或 Editor 专用资产。
- 换源回调中修改输出尺寸返回 `Busy`，不释放旧纹理或消耗配置版本；恢复期间只改 FPS 不延后重试。仅有在途音频回调才报告音频排空超时，不改变安全停流条件。
- 04 增加 Play 临时 WHIP 地址输入，分别提示请求提交、本机媒体连接及发送统计；Editor 令牌验证面板不再暗示已确认 AppId 权限。
- 远端设备位姿只刷新该设备的虚影；本机水平位置、空间或显示策略变化及周期刷新仍重新评估所有设备，不更改可见距离。
- 随包推流示例收拢为04直推和07中控推流。03仅接收准入通知、发送独立远端录制命令，不启用推流；原03的五项机位申请参数和操作移至07。SDK运行时API及协议不变。

## [4.0.0-preview.2] - 2026-10-26

### 推流可选接入（行为调整）
- 新增SdkOptions.EnableStreaming，默认false且Create捕获；未启用收到开流通知只诊断，不创建媒体资源或发起WHIP。
- 新增MediaOptions/StreamConfigAsset.AllowBlackFrameStart，默认false；源准备先于Peer创建，无有效源拒绝本次控制意图，补源/配置更新不复活旧通知。
- 保留Starting同步接源和导演自动相机；已开流清源、源失效及控制会话恢复继续使用黑帧，资源所有权与安全释放规则不变。
- 03/04/07及媒体专项宿主显式启用；02和现有场景资产不改。Rig和配置资产不能隐式开启能力。

### Editor业务示例
- 03移除账务地址配置、自助扣费方法和菜单；03/04/07推流示例均不提供扣费入口。SDK Billing独立可选能力保持不变。
- 03_Business新增独立的中控推流请求配置组，对应Source、Lenses、DurationSeconds、Record、FileName；统一按配置显式申请，不再由快捷菜单覆盖来源或固定10秒。
- 本地独立相机引用与中控参数分离；仅Source为unity时附自动相机，空Source保留原直播语义，不改SDK协议或场景资产。
- 补充导演录制FileName的协议约定：名称不含扩展名；SDK原样透传，不追加/删除后缀。正常示例与后缀透传边界测试分开，不把替代传输的受理结果当作后端录制验证。

### 升级与验证边界
- 从preview.1升级的推流宿主须在Create前显式设置EnableStreaming=true并准备有效画面源；首次无源黑帧仅在明确选择AllowBlackFrameStart时允许。
- 本版仍为预览版；Editor自动回归与UPM导入不代替真实WHIP收端、远端录制文件及Android/PICO/Vulkan真机验收。

## [4.0.0-preview.1] - 2026-10-24

### 破坏性变更
- 入口改为 `MVXRSDK.Create(SdkOptions) → SdkClient` 及所属域服务；删除旧静态业务 API、自动 Bootstrap、Manager/Module 和全局调度/事件/网络/媒体链，不保留兼容门面。
- 程序集改为 `MVXRSDK.Contracts / MVXRSDK.Runtime / MVXRSDK.Editor`，分场景示例为`MVXRSDK.EditorDemos / MVXRSDK.EditorDemos.Editor`；旧名称引用须迁移。
- 地图不再被 SDK 移动。显式绑定 MotionRoot、独占 CalibrationRoot、TrackingRoot、Head；保留原 G→R 公式，将其完整逆 C 写入 CalibrationRoot.localPose。默认 HorizontalYaw，可选 Rigid3D，禁止缩放。
- 本机采样、障碍物、虚影和区域地面统一使用 R 坐标；区域地面取 Region 自身位姿/尺寸，不再是独立常驻的地图根表现。
- 准入通知不自动扣费；账务/导演/录制返回有 RequestId/TargetId 的操作结果。取消不撤销远端动作，未知远端结果明确标记；非幂等命令不自动重试。
- 接源返回 Accepted/Busy/Invalid；仅 Accepted 转移源所有权。拒绝对象由调用者释放，手动源跨正常停流保留；自动源按控制会话释放。
- 媒体配置整体版本化；StreamConfigAsset 提供 ToMediaOptions/ApplyTo，删除全局 Apply/ToStreamConfig。MVXRStreamRig 必须 Bind(client)。
- 构建检查对 CI 与交互采用同一策略，必需地块缺失/封签无效/环境不一致会阻断；不再允许交互绕过或 CI 静默放行。

### 新增与修复
- 新增菜单的客户端创建入口拒绝编辑态误触，避免没有Update调度时留下Stopping实例；公开接入方法和02保持不变。
- 除04外的接入示例统一Inspector配置、Play自动连接正式/测试中控，移除许可复选框、离线空间数据和重复交互面板；业务命令仍显式触发，04手动直推，07等待中控开停。保留普通RT预览、游戏音和源寿命示例；02脚本/场景/GUID不变。
- 接入文档主入口改为EditorDemos七场景；删除旧联合Demo及专用程序集，只保留七个EditorDemos场景。其释放再创建、External专属输入、完整Rig解绑三项回归迁到公开API测试，测试程序集解除旧Sample依赖。
- 补充正式发现→设备分配轮询→WS登录流程、API按任务索引、同房/跨房虚影与物理防撞提示的失效边界；不把本地测试或用户中控连接验收扩展为媒体/真机验收。
- 正式Directory入口固定为原SDK的`http://localhost:8868/v1/vr/service/config`，移除DirectoryUrl配置及示例目录地址输入；仅测试ControlServer需要填写中控地址。
- 计费遵守一次有效初始化一次成功扣费：`Billing.VerifyAccess(completed)`不再接收BillingRequest，删除AccessScope/UseCachedApproval；同客户端成功后统一返回缓存，重连/退房/换场景不重扣，新客户端开启新周期。
- 空间与中控推流示例补齐正式Directory/测试ControlServer选择；空间示例保持Inspector自动启动、无运行时UI及无离线注入。畸形设备分配响应先报告错误，不误当房间解散；有效空字符串仍断开WS并继续HTTP轮询。
- 新增`Space.TryWorldToRoom`，与Room→World使用同一有效参考帧，包含当前业务移动；双向拒绝非法Pose并在失败时清空输出。
- 新增`SdkOptions.Logging`实例日志策略及只读`SdkLogEntry`：等级/Unity输出开关、自定义sink、有界主线程延后派发、关闭排空、异常隔离及凭据字段脱敏；不改变错误结果或Diagnostics.Error。
- Runtime各域、网络/媒体适配、地面视图、绑定Rig及接管期内置源统一接入实例日志；地面视图改显式初始化，避免Awake早于依赖注入。独立源与Editor/宿主日志不误归属活动客户端。
- Runtime、会话、传输、绑定和媒体代次隔离；配置捕获、主线程派发、至多一次命令完成与可取消操作句柄。
- External专属写入租约、各域revision验证；同房显隐立即重评缓存，静止远端也能随Self接近出现；节点晚绑定、热替换和销毁防护。
- WHIP迟到Location接管、有限清理预算与一次best-effort DELETE，明确报告失败；200/204/404视为清理完成。此策略不保证远端必达。
- PCM ring并发保护、连续重采样、8k–192k校验；音频/native在途使用屏障，安全释放前保持Stopping，不用远端超时强行释放音轨。
- Editor请求固定环境/凭据上下文与资产修订检查；保存/重新封签不覆盖期间发生的新修改。
- 默认故障HUD成为实例观察者，可由ShowNetworkFailureHud关闭；随绑定/会话/客户端释放收敛。
- 默认prefab的NetworkTransform、SpaceObstacles、NetworkAnimation保留脚本GUID，收敛为内部被动表现组件；不在玩家相机安装Reporter。

- 增加网络/设备/障碍物可配置资源上限；组帧和排队阶段有界，压缩膨胀与待应答容量同样受限，超限明确诊断。
- 修复诊断/启动/空间回调关闭重入、源调用在途的输出释放顺序、账务畸形code悬挂及构造失败资源回滚。
- WebSocket改为显式拥有TCP/TLS升级流和单一收件队列、持久发送worker；Connecting可终止实际IO，不再遗留迟到握手连接。

### 迁移与验证边界
- PB生成文件和既有后端字段语义未修改；地块资产/封签规范保留。默认prefab与用户场景未自动重写或保存。
- Demo/PICO/区域手测C#已迁移；旧场景必须人工或通过显式可撤销工具补齐CalibrationRoot及四节点引用。
- 本条为待发布预览版，最终发布状态以包仓Tag为准。中控连接验收、Editor自动回归、真实媒体及Android/PICO/Vulkan验收分别记录，不相互替代。接入与验证要求见Documentation~/index.md。

---

## [3.3.1] - 2026-07-23

### Fixed
- **录屏并发守卫误串行化**：`RecordModule` 原用单个 `bool m_Pending` 把**所有** `StartRecord` 串成"同一时刻只允许一个在途请求"，与录制目标无关。因此 PICO 头显 + 外部真实摄像机**同帧触发**时，先占坑的那路正常发出，第二路被 `m_Pending` 挡下——只回一条 `RecordAlreadyRecording`、不打印"发起 StartRecord"日志（延迟到第一路应答后再触发才正常）。服务端支持多路并发录制，守卫改为按**录制目标**键控（真机 `cam:{CameraId}` / PICO `pico:{PicoDeviceId}`）：不同目标可同时在途、各自独立收敛，仅**同一目标**在途时重复请求才去重拒绝（防抖）。超时/断连兜底不变（每路回调闭包各带 target key，精确移除，互不污染）。
  - 被拒日志文案随之调整为 `该录制目标已有进行中的请求，拒绝重复 StartRecord key=...`（旧文案 `已有进行中的录屏请求，拒绝 StartRecord`），有日志按串匹配的需同步。
  - `OnRecordResult(code, msg)` 签名未变——并发多路时业务暂无法从结果区分是哪一路（pb `Response` 只含 `Success`，不回显 fileName/目标）。

---

## [3.3.0] - 2026-07-17

### Added
- **SDK 环境化**：验证面板改为环境选择（正式/测试/离线，默认正式），地址内置只读（正式 `http://developer-platform.myverse.fans`、测试 `http://172.0.0.218:3888`；`serverUrlOverride` 留作应急联调）。appId/AccessToken 与验证状态**按环境独立**保存；规格拉取/地块上传按激活环境走。离线环境无验证概念（远端功能不可用、不自动弹验证窗）。环境事实源：编辑器侧 `MVXRSDKSettingsAsset.activeEnvironment`，运行时侧 `LocalRegionDataList.activeEnvironment`（面板/编辑器同步写入的构建期快照——设置资产不进包）
- **地块数据按环境分组**：`LocalRegionDataList` 改为 `sets`（每环境一组 entries + 封签），运行时按激活环境组匹配（`LocalRegionTileStore` 统一收口：加载→取激活组→验签→查找，替代两模块各自加载）。地块编辑器环境化：列表/新建/保存/删除均作用于当前环境组，顶部环境徽标；离线环境保存 = 本地直存（新建手填 id，无上传门禁）
- **地块数据防篡改封签（HMAC 方案）**：正式/测试环境组落盘（保存/删除）时对规范化数据（条目按 id 排序、float F6 InvariantCulture）计算 HMAC-SHA256 封签；运行时验签失败**整组拒用 + Error**（无签名同判失败，防删签绕过）；离线组免验。威胁模型：防绕过地块编辑器手改资产导致本地与平台不一致——经编辑器修改必过上传门禁（需该环境已验证），数据保持一致。规范化格式 v1 预留服务端签名升级（后端就绪后仅替换签名生产方与校验算法）。`LocalRegionDataList` 新增只读 Inspector（含各环境组封签状态）
- 验证面板"重新封签"按钮：迁移后的存量地块逐条重传，全部成功写回签名
- **出包前地块环境校验**（`IPreprocessBuildWithReport`）：运行时按构建期快照（`LocalRegionDataList.activeEnvironment`）取地块组，编辑器切环境调试后忘切回会把错误环境打进包——出包时激活环境非正式、或激活组封签无效即弹窗确认（可取消出包）；激活组无条目告警不拦；批处理/CI 只告警不阻塞；无地块资产的工程不打扰

### Changed
- **旧版数据自动迁移（幂等，编辑器侧惰性触发）**：设置资产旧单环境凭据迁入**测试环境**（旧默认地址即测试环境，符合凭据事实；正式环境需重新验证）；地块旧平铺 `entries` 迁入**测试环境组**（签名留空，需在验证面板"重新封签"后运行时方可用）
- `SdkAuthStore.TryGetApiContext/IsVerified` 语义改为当前激活环境；`LocalRegionDataList.FindById/ContainsId` 增加环境参数
- 操作说明文档 `editor-tools-guide.md` 全面翻新：环境概念/按环境验证/重新封签/离线手填 id/防篡改说明/升级迁移步骤；手册 §12 同步
- **规格选择换 AdvancedDropdown**（Add Component 同款）：自带搜索框/滚动/键盘导航，替代 GenericMenu（规格上百条时不可搜索、超屏无法定位）；条目按宽、长数值排序（避免字符串序把 10x12 排到 2x4 前），已创建 id 置灰并计数

---

## [3.2.1] - 2026-07-15

### Changed
- **区域地块可视物位姿改用区域对齐计算结果**：位置/旋转不再取地块 local `position/rotation`，改为 `RegionAlignmentCalculator` 算出的**世界位姿**（与场景根节点同一值），使地块落到区域对齐后的物理位置；尺寸仍取地块长×宽。
- **区域地块可视物改为独立常驻对象**：由「挂已注册 XR 偏移节点下、按 XR 注册/注销显隐」改为**独立场景根对象 + `DontDestroyOnLoad`**（跨场景常驻、不随场景卸载删除，区域物理固定故位姿也常驻）。`RegionTileModule` 去除对 XR 偏移节点的依赖（不再订阅 `OnXROffsetNode*`、不再挂父/移父）；显示条件为 `ShowFloor=true` + 命中本地地块 + 已有快照，仅 UnInit 时销毁。副作用：服务端形态若下发 `showFloor=true` 也会建出该对象（无相机不出画面）

---

## [3.2.0] - 2026-07-15

### Added
- **本地区域地块运行时显示**：Region 快照 `GameInfo.showFloor` 字段控制显隐——`true` 且远端长宽命中本地地块条目时，在已注册的 XR 偏移节点下显示一块**自发光半透明矩形**（尺寸=地块长×宽，位姿=地块 local 位姿）标出区域；`false`/无匹配/无 XR 节点则隐藏。可视物用 Unlit 材质（不吃场景光照/烘焙，第三方烘焙光工程动态实例化也可见），随推送实时切换（SetActive 复用），XR 节点热替换移父复用/注销销毁。新增 `RegionTileView`（可视物）+ `RegionTileModule`（生命周期），运行时构建 mesh；材质走包内预置 `Resources/MVXRSDK/RegionTileMaterial.mat`（URP Unlit 透明自发光）——序列化引用强制 shader 进 build，规避第三方工程 URP/Unlit 被剥离导致地块不显示（缺失时才退化到运行时 `Shader.Find`）
- **Demo 增区域地块显隐入口**：`MVXRSDKDemo` 按 `F` 键（或 ContextMenu 显示/隐藏）本地注入 `RegionInfoPush` 模拟服务端推送切 `ShowFloor`，默认 len/width=6/6 命中仓库自带 `6x6` 条目；连服模式为本地模拟（服务端真推会覆盖），稳定验证可切 Offline

### Fixed
- **区域对齐改为世界层级刚体变换**（修正区域旋转下根节点错位）：旧公式逐分量加减（`center−地块position`、欧拉角逐分量相减），区域一旦带旋转就错位。改为层级模型——A=远端区域为父节点、B=游戏偏移为子节点、C=本地地块与 A 同级：先求 B 世界位姿 `rot = Rotate(区域rotation)·Rotate(gameOffsetRotation)`、`B.worldPos = center + Rotate(区域rotation)·gameOffset`，再对位置减去 C：`pos = B.worldPos − 地块position`。语义定型：`gameOffset/gameOffsetRotation`=**B 相对 A** 的偏移（被区域旋转带动）；地块 C **与 A 同级**，只有 `position` 参与、**世界层级直接相减不被区域旋转带动**，`rotation` 不参与对齐（仅影响可视物显示朝向）。计算结果是**世界位姿**，模块改赋 `transform.position/eulerAngles`（世界坐标，根节点有父物体时也正确）。`RegionInfo.offset/offsetRotation` 彻底废弃——已从 `RegionSnapshot` 结构与快照归一化中移除对应字段（PB 生成类仍保留字段供老客户端，SDK 不再读取）

---

## [3.1.5] - 2026-07-14

### Added
- 操作说明文档 `Documentation~/editor-tools-guide.md`：SDK 验证与地块编辑器逐步操作指引——开发者平台凭据获取（创建游戏生成 appId/AccessToken）、验证失败原因对照、地块创建/编辑/上传门禁、运行时匹配速览、常见问题表；手册 §12 挂链接

### Fixed
- Demo 场景地块编辑器"未保存"标记残留复位

---

## [3.1.4] - 2026-07-10

### Changed
- 编辑器菜单统一挂顶级 `MyVerse`（与 MyVerse/Mocap 系工具对齐）：SDK 验证 `Tools/MyVerse XRSDK/SDK 验证` → `MyVerse/XRSDK/SDK 验证`；地块编辑器 Hierarchy 右键 `GameObject/MyVerse XRSDK/` → `GameObject/MyVerse/`

---

## [3.1.3] - 2026-07-10

### Added
- Region 联调日志：快照到达时打印全量字段（长宽 / 区域 center+rotation / 偏移 offset+offsetRotation / 游戏偏移 gameOffset+gameOffsetRotation，无匹配时也打印）；匹配后打印地块位姿与公式计算结果（服务端形态不注册根节点时这是计算结果的唯一日志出口）

---

## [3.1.2] - 2026-07-10

### Changed
- 地块 id 契约定稿为**小写 x**（与后端约定，替代 API 文档样例的大写形态）：`MakeRuntimeId` 生成 `宽x长` 小写（如 `6x12`），`TryParseId` 兼容大写 X；宽在前的分量顺序不变。3.1.0/3.1.1 期间创建的大写 id 地块条目需重建（或手改 id 为小写）

---

## [3.1.1] - 2026-07-10

### Added
- `MVXRSDK.ApplyRegionInfo(byte[])` 字节重载：宿主工程存在自有同名 PB 生成类时（同名类型在宿主程序集内遮蔽 SDK 导出类型，无法直接传 SDK 的 `RegionInfoPush` 实例），消息回调原始 buffer 直接透传、登录响应字段 `ToByteArray()` 后传入；SDK 内部用自身 Parser 解析，失败告警忽略

---

## [3.1.0] - 2026-07-10 - Region 区域对齐

### Added
- SDK 验证面板：未验证时打开工程自动弹出（每编辑器会话一次），菜单 `Tools/MyVerse XRSDK/SDK 验证`；凭据存 `MVXRSDKSettingsAsset`（随项目入 git，团队共享，验证一次全员生效）。区域规格拉取与地块上传未验证时拦截并引导验证
- 本地区域地块编辑器：Hierarchy 右键"生成本地区域地块编辑器"，从远端规格列表选 id 创建条目（本地已有 id 置灰）、SceneView 底框拖拽/数值编辑、保存需上传远端成功（失败不落盘、可重试）。数据资产 `LocalRegionDataList`（运行时契约路径 `Resources/MVXRSDK/LocalRegionData`）
- 包内首个 Editor 程序集 `MVXRSDK.Editor`
- **Region 区域对齐运行时链路**：登录响应 `Login.Response.regionInfo(13)` 首帧 + `RegionInfoPush` 变更推送（全量快照）；远端实际长宽取**绝对值截断取整**（不四舍五入）按远端 tagId 形态（`宽X长`、大写 X，如 `6X12`）生成临时 id 匹配本地地块条目，区域公式（逐分量：center−地块position+offset+gameOffset / rotation−地块rotation+offsetRotation+gameOffsetRotation）驱动场景根节点
- **接入开发者平台真实接口**（联调环境 `http://192.168.1.220:7888`，服务地址存 `MVXRSDKSettingsAsset.serverUrl`）：SDK 验证 `POST /api/auth/accessToken/verify`（`HttpAccessTokenVerifier`）、区域规格列表 `GET /api/region/list`（`HttpRegionSpecSource`，tagId→id / height→len / width→width）、地块上传 `POST /api/region/block`（`HttpRegionDataUploader`）。Editor 侧 HTTP 统一走 `EditorHttp`（UnityWebRequest + `EditorApplication.update` 异步，不阻塞主线程）
- **Region 服务端形态 API**（宿主自持中控连接、SDK 不建网络时的接入通道，**纯增量，直连接入方零影响**）：`MVXRSDK.ApplyRegionInfo(RegionInfoPush)` 注入全量快照（Offline 模式可用）；`MVXRSDK.OnRegionApplied(position, eulerAngles)` 计算完成事件（宿主写自己的同步通道分发客户端，可不注册根节点；联网模式同样触发，不订阅不感知）；`MVXRSDK.TryGetRegionPose` 查询最近计算结果（晚订阅补齐）

### Changed
- SDK 验证模型定稿为 **appId + AccessToken**（开发者平台生成的长期 API 令牌，"验证密钥"概念作废）：`MVXRSDKSettingsAsset.secretKey` 更名 `accessToken`（`FormerlySerializedAs` 平滑迁移）；验证面板新增服务器地址栏
- 地块 id 契约对齐远端 tagId：`RegionIdUtil.MakeRuntimeId` 由 `长x宽`（如 `12x6`）改为 `宽X长` 大写（如 `6X12`）；`TryParseId` 同步换序并兼容大小写 x；删除已无调用方的 `MakeId`/`FormatSize`（去尾零规则作废）。**既有本地地块资产的旧格式 id 需重建**

### Removed
- **删除全部【临时假数据】Mock**（后端接口定稿）：`MockCredentialVerifier` / `MockRegionSpecSource` / `MockRegionDataUploader`（连同"模拟上传失败"调试菜单）及配套单测
- **旧 `GameScenePush` 根节点偏移功能废弃**：Offset/Rotation 字段客户端不再解析（后端为老版本客户端保留），Region 成为场景根节点唯一驱动源；未接入 Region 的房间根节点不偏移。障碍物同步（SceneData）与 `RegisterRootNode` 系列注册接口不变

---

## [3.0.3] - 2026-06-25

### Fixed
- 主工程导入时一批**资源**（角色模型 / 障碍 / shader / pbLib DLL）GUID 冲突被 Unity 忽略：这些资源同样是从主工程复制进包、沿用了相同 `.meta` GUID。其中角色 / 障碍 prefab 被忽略会让 SDK `Resources.LoadAsync<GameObject>`（`ResSystem.cs`）**运行时拿到 null → 虚影 / 障碍显示失败**（DLL/shader 仅 Warning）。修复：给包内 `Runtime/Resources` + `Runtime/Plugins` 全部资源换发全新唯一 GUID，并同步 remap 包内引用链（prefab→mat→texture/shader/fbx，零残留校验），让包资源 GUID 与主工程彻底独立、互不影响

---

## [3.0.2] - 2026-06-25

### Fixed
- 包导入到（从其复制源码的）主工程时全量 GUID 冲突、类型整体编译失败：`Pool` / `Http` / `Socket` / `Res` 等脚本当初是从主工程**复制**进包、沿用了相同 `.meta` GUID，与主工程残留的同名脚本撞 GUID，Unity 静默丢弃包内副本 → 整个 `MVXRSDK.asmdef` 缺类型、报一片 `CS0234/CS0246`。给这批脚本（`GameObjectPoolModule`/`GameObjectPoolData`/`ObjectPoolModule`/`ObjectPoolData`/`HttpCallBackArgs`/`HttpSystem`/`ResSystem`/`SocketSystem`）的 `.meta` 换发全新唯一 GUID

### Changed
- **边界收缩**：把不面向业务的内部基础设施类型从 `public` 收为 `internal`（兑现 3.0.0 文档已预告的收敛）——`PoolSystem` 及对象池族（`GameObjectPoolModule`/`GameObjectPoolData`/`ObjectPoolModule`/`ObjectPoolData`）、`SocketSystem`、`SocketModule`/`MessageSendData`/`MessageReciveData`、内置 WebSocket 协议栈（`IWebSocket`/`WebSocket`/`*EventArgs`/`CloseStatusCode`/`Opcode`/`WebSocketState`）、`GameAudioStreamCapture`。业务连接状态查询统一用 `MVXRSDK.IsConnected`（测试经 `InternalsVisibleTo` 不受影响；`Samples/Demo` 不引用这些类型）

---

## [3.0.1] - 2026-06-25

### Fixed
- 包导入到第三方工程编译失败（一片 `CS0234`/`CS0246`，遍布 Pool/Http/Event/Mono）：`GameObjectPoolModule.cs` / `PoolSystem.cs` 残留未使用的 `using Unity.Collections;`，而 `package.json` 未声明 `com.unity.collections`（本机靠 URP 14 传递依赖才让该命名空间可见）。第三方工程该命名空间不可见时，这两个文件 `using` 解析失败 → 文件编译失败 → 连带整个 `MVXRSDK.asmdef` 程序集垮掉，程序集内所有类型（含没有该 using 的模块）全部报"不存在"。删除冗余 using，SDK 对 `com.unity.collections` 零依赖

---

## [3.0.0] - 2026-06-25 - 切镜化推流重构

### Breaking Changes
- `SendDirectorRequest(int, int)` 删除，改为 `SendDirectorRequest(DirectorRequestOptions)` 与自动接源重载 `SendDirectorRequest(DirectorRequestOptions, Camera)`（DirectorInsert 新增 source/record 字段）
- `MVXRStreamRig` 不再承载画面推流：`mainCamera`/`directorCameras`/`SwitchCameraTemporary`/`RestoreOriginalCamera`/`Ready`/`OnSwitched`/`OnRestored`/`StreamTexture` 删除，仅保留音频采集与 StreamConfigAsset 应用
- `CameraStreamSource(Camera)` / `RenderTextureStreamSource(RenderTexture)` 构造去宽高参数（InternalRT 固定尺寸）
- 删除 `CameraStreamCapture`（主相机/第一视角推流由播控承担）
- 推流不再包含麦克风语音：删除 `MVXRSDK.PushMicPcm`、`MicrophoneStreamCapture`、`MVXRStreamRig` 的 `captureMicrophone`/`micSampleRate`/`micDevice` 字段；`AudioMixingSystem` 去掉 mic 一路（推流音频仅游戏音）

### Added
- `DirectorSource` 常量（`"unity"`=本机 Unity 游戏内机位；空/`"mr"`=原直播）与 `DirectorRequestOptions`（Source/Lenses/DurationSec/Record/FileName 五字段；`FileName` 录制文件名，仅 `Record=true` 时有意义，SDK 原样透传不校验）
- `OnDirectorRequestResult`：DirectorInsert 受理结果（受理 ≠ 被选中，被选中以 NotifyLive 为准，即 `OnPushStreamStarting`）
- `OnPushStreamStarting`：会话开始建立（被选中信号），业务在此接源
- 推流无源启动（推黑帧等待接源）；一相机推流保护（推流中新 `SetStreamSource` 请求丢弃，Warning 日志）
- 相机销毁自保护：attach 中相机被销毁自动清源推黑帧 + Warning
- 接入 `logic.UpdateDeviceOnlineStatus` 协议：登录成功（含重连重登录）上报 online=true；退出房间（UnInit / 房间解散 / 应用退出兜底）上报 online=false
- `MVXRSDK.SetSyncSameRoomAvatar(bool enable, float displayDistanceMeters = 2f)` / `IsSyncSameRoomAvatar` / `SameRoomAvatarDistance`：开关是否同步"同房间（本房间）其他玩家虚影"，默认 false（不同步）。虚影显示距离规则：本机自己一律不显示（按 `DeviceId` 过滤）、其他房间虚影固定 2m、同房间虚影显示距离由 `displayDistanceMeters` 外部传参（默认 2m、仅开启时生效）。开启后本房间位置推送创建虚影，关闭立即回收本房间虚影且不影响非本房间虚影（`RoleSnapshot.RoomId` 维度支撑按房间精确回收，`NetworkTransform` 按实例持有显示距离）

### Changed
- InternalRT 固定尺寸（`StreamConfig.StreamMaxLongSide` 按 16:9，默认 1280×720），任意源可热切；`ClearStreamSource` 清黑保留 RT，`Dispose` 才释放
- `StreamConfig.StreamMaxLongSide` 语义更新为 InternalRT 长边（原语义：推流画面长边上限）
- `PushGameAudioPcm` 采样率放宽：8000–192000 Hz（原 {48000, 44100} 白名单其余抛 `ArgumentException`）；音频工作采样率改为跟随设备输出率（`AudioSettings.outputSampleRate`，Init 时锁定），输入等率直通、异率线性重采样

### Fixed
- WHIP DELETE 必失败：mediamtx 201 响应的 `Location` 头是相对路径，SDK 未拼 base URL 直接发 DELETE（缺 host 连接层失败），重试耗尽后误报"mediamtx 不可达"。现以请求 URL 为 base 按 RFC 3986 解析为绝对 URL（Editor WsDirect 真链路日志实测发现）
- 服务端主动停流（`NotifyLive start=false` → `ServerStop`）后 WHIP DELETE 不再重试：session 已由服务端清理，改为单次 best-effort 通知，未达降为 Info（原先重试 3 次 + Error 告警）
- 设备音频输出非 48kHz 时游戏音推流不可用/失真（PICO 4U 实测输出 24000Hz 必现）：
  - Rig 游戏音采集被采样率白名单拒绝，音频线程每个回调抛 `ArgumentException`（游戏音整体推不出去）
  - 混音缓冲固定 48k 重采样与 `AudioStreamFeeder.SetData` 按设备率声明不一致 → 音调/速度失真；且 ring 写入快于消费 → 周期性丢音。现 feeder 声明率恒等于混音工作率
- `AudioMixingSystem.PushInternal` 在音频线程打 Warning 日志的隐患移除（校验与报错统一收口到 facade `ValidatePcmArgs`）

---

## [2.0.1] - 2026-06-05

### Changed
- `UnRegisterXROffsetNode` 注销时连带注销挂在 XR 子树下的自身节点，清掉内部悬挂引用（Self 独立挂载不受影响）；配合既有的障碍物 / 远端玩家虚影自动清理，适配"切场景销毁整个 XR Origin"用法
- 场景根节点偏移应用时打印更新前后坐标（节点名 + pos/rot 前后值），覆盖服务端推送（`OnOffsetChanged`）与注册时缓存回放（`RegisterSceneRootNode`）两条路径

### Fixed
- `NetworkTransform` 远端角色距离检测读 `MVXRSDK.SelfTransform` 缺 null 检查：自身节点未注册 / 已随 XR 销毁时抛 MissingReferenceException，补判空跳过（对齐 `SpaceObstacles`）
- `SpaceObstaclesModule.ClearAll` 入池前判空，避免障碍物 GO 已随 XR 子树销毁时把已销毁对象推入对象池

---

## [2.0.0] - 2026-05-21

### BREAKING

#### API 重命名
- `MVXRSDK.PicoId` → `MVXRSDK.DeviceId`（SDK 不再绑死 PICO 设备，字段名去 PICO 化）
- `MVXRSDK.InitMVXRSDK(string picoId, ...)` 参数名 → `string deviceId`（按值传，不影响调用）
- 内部 `RoomModule.SetPicoId` → `SetDeviceId`

#### 状态查询接入面重整
- **删除** `internal MVXRSDK.IsInitSdk` / `private m_IsBeDoingInitSDK` —— 由新 `MVXRSDKState` 状态机完全替代
- **删除** `public SocketSystem.IsConnect`（改为 `internal`）—— 业务方走 `MVXRSDK.IsConnected`
- **新增** `public enum MVXRSDKState`：7 态 `NotInitialized / Initializing / LocalReady / Connecting / Connected / Disconnected / Disposed`
- **新增** `public MVXRSDK.State` / `IsReady` / `IsConnected` / `IsInitializing` 公开属性

#### 事件签名重整
- `OnPushStreamFailed(int code, string msg)` → `(MVXRSDKErrorCode code, string msg)`
- `OnPushStreamStopped(bool active)` → `(StreamStopReason reason)` — 4 种原因枚举
- `OnRecordResult(bool success, string errMsg)` → `(MVXRSDKErrorCode code, string errMsg)` —— 成功时 `code == MVXRSDKErrorCode.Ok`
- 内部 `IWebRTCSession.OnFailed` / `PushStreamModule.OnFailed` / `OnStopped` / `RecordModule.OnResult` 跟随
- 删除 `StreamErrorCode static class`（合并到 `MVXRSDKErrorCode` 4xxx 段，数值不变）

#### Init 入参校验
- `MVXRSDK.InitMVXRSDK` 在 `deviceId` 为空、超长 64、含 ` ` `/` `?` `#` 时抛 `ArgumentException`
- `MVXRSDK.PushGameAudioPcm` / `PushMicPcm` 在 `pcm == null` / `sampleRate ∉ {48000, 44100}` / `channels ∉ {1, 2}` 时抛 `ArgumentException`

#### 节点注册顺序约束放宽（推翻旧规则）
- `RegisterXROffsetNode` 任何时机可调用（Init 前/中/后），SDK 实时读取最新值
- 重复传入不同节点视为**热替换**，传入同一节点幂等忽略
- 旧约定「必须在 Init 前调用」**作废**——SDK 内部读取该节点的代码（SpaceObstacles / NetworkTransform）都做了 null 检查，未注册时对应功能静默不启用

#### HTTP/Json 后端切换
- 删除整个 LitJson 库（9 文件 ~50KB），改用 `Newtonsoft.Json`（`com.unity.nuget.newtonsoft-json` 3.0.2+）
- `HttpSystem.SendData` 的 `body` 入参类型由 `Dictionary<string, object>` 改为 `byte[]`——调用方自己负责 POCO 序列化
- 业务方若直接用过 SDK 包内的 `JsonMapper` / `JsonData`（不应该但理论可能），需自行迁移

### Added

#### 状态机 + 可观测性
- `public event Action<MVXRSDKErrorCode, string, string> OnError`：全局错误聚合（code, msg, sourceModule）

#### 启动模式
- `InitMode.Production` / `WsDirect` / `Offline` 三档启动模式
- `MVXRSDK.InitMVXRSDK(deviceId, InitMode, controlServerAddress)` 重载

#### 错误体系
- `public enum MVXRSDKErrorCode`：按域分段 1xxx-7xxx，覆盖通用/网络/房间/推流/录屏/节点/积分
- `public enum StreamStopReason`：4 种推流停止原因（ServerStop / UserStop / NetworkLost / ConfigChanged）

#### API 表面
- `MVXRSDK.SetStreamSource(IStreamSource)`：业务方可自实现 IStreamSource，订阅 OnAttached/OnDetached 生命周期

### Changed
- **生命周期对称重构**：每个 Manager 加 `s_Initialized` 防重入；UnInit 严格四件套清理（Socket 订阅 → EventSystem → MonoSystem Update → 静态缓存）；handler 入口加 `if (!s_Initialized) return` 守卫
- **MVXRSDK.UnInitMVXRSDK 集中清理钩子**：Manager 反向卸载 → MVXRSDK 资源释放 → 系统层 reset（`EventSystem.Clear` / `SocketSystem.ResetAfterUnInit` / `MonoSystem.ResetForUnInit`）→ 静态字段全部 reset
- **Protobuf 反序列化统一兜底**：新增 `SocketSystem.TryParse<T>(buffer, out msg, contextTag)`，10 个调用点全部转。空 buffer 内化为空对象 + 返回 true，调用方不必手写 null 检查
- **MVXRSDKLog 格式化重载短路**：`Debug(format, args)` 等改为 `ShouldLog` 前置短路，避免被级别过滤后仍执行 `string.Format` + params 数组分配
- **SocketModule 协议常量化**：踢线字节 `3` 和消息前缀字节 `2` 抽 `internal const`；重连成功 vs 首次连接日志区分
- **MonoSystem 主线程队列**：加高水位预警（深度 ≥ 128）+ 无锁 CAS 峰值追踪，Diagnostics 可观测
- **去 PICO 绑死（文案）**：README / Documentation / 注释中"必须 PICO"措辞缓和为"推荐 PICO 设备，兼容 OpenXR"。SDK Runtime 不引用任何 PICO 程序集（asmdef 验证）

### Removed
- `Runtime/Scripts/Tool/LitJson/` 整个目录（9 个 .cs，~50KB）
- `Runtime/Scripts/Utils/GZipUtils.cs`（仅 SocketModule.OnMessage 一处调用，内联为私有 `GZipDecompress`）
- `Runtime/Scripts/Tool/CoroutineTool.cs`（全工程零调用）
- `Tests/Runtime/SmokeTest.cs`（占位测试，被 ProductionFlow / WsDirectRecordSwitch 真机场景取代）

### Fixed
- `MVXRSDK.TransactionVerification`：BaseUrl 为空时显式 `cb(false)` + Warning，避免拼出残缺 URL
- `WebRTCSystem.OnFailed` / `ProductionFlowTester` / `StreamManager.StartRecord` 早返回路径跟随 PR-4 错误码签名

### 空间模块重构 (2026-05-20)

#### Changed
- `Operation/Space/` 模块拆分为数据/表现两层：新增 `SpaceStateStore` 持有最近一次推送快照，`SpaceObstaclesModule`/`SpatialAlternationModule` 改为订阅 Store + 监听 XR Offset Node 注册/注销事件，自动按"最新值缓存 + 注册时回放"模式收敛
- XR Offset Node 注册早晚于 WS 推送均能正确收敛；热替换会清空旧节点下障碍物并在新节点重建；注销会清空所有障碍物
- Scene Root Node 注册时立即按 Store 缓存回放偏移（仅作用于新注册节点）

#### Removed
- 内部事件常量 `MVXRSDKEventType.GAME_SCENE_DATA_UPDATE`（已被 `SpaceStateStore` 强类型 event 替代）

#### Fixed
- 修复 XR Offset Node 未注册时，`SpaceObstaclesModule` 错误地 `Instantiate(parent: null)` 导致障碍物落到根场景的退化行为（现改为不创建 GO，等节点注册后回放）

### MVXRSDK.cs partial 拆分 (2026-05-21) [PR-C]

#### Changed (零行为变化，纯结构重组)
- `MVXRSDK.cs` 780 → 308 行；新增 4 个 partial 文件 + 3 个独立 enum 文件：
  - `MVXRSDK.cs` —— Core: Bootstrap / State machine / InitMVXRSDK / UnInitMVXRSDK / TransactionVerification
  - `MVXRSDK.Events.cs` —— 全部 public events（推流/录屏/切镜/积分/全局错误）+ internal Raise 入口 + Clear*Subscribers
  - `MVXRSDK.Nodes.cs` —— XR Offset / Self / Root 三类节点的 Register/UnRegister + 内部事件
  - `MVXRSDK.Stream.cs` —— SetStreamSource / SetStreamConfig / StartRecord / PushXxxPcm / SendDirectorRequest / Debug_SimulateNotifyLive
  - `MVXRSDKErrorCode.cs` / `MVXRSDKState.cs` / `StreamStopReason.cs` —— 三个 enum 各自独立文件

#### 收益
- 每个文件 100-310 行，单一职责，新人能从文件名快速定位到目标 API
- 修改一项时不再与其它修改 conflict（events / nodes / stream API 各自一个文件）
- Editor "Solution Explorer" 树形结构能直接看到 MVXRSDK 类被拆成几块
- `MVXRSDK.cs` Core 文件聚焦 lifecycle，读起来不再被 ~600 行事件/节点/流式 API 噪音冲淡

### EventSystem 4-15 参数死代码删除 (2026-05-21) [PR-B]

#### Removed
- `EventSystem.cs` 删 4-15 参数版 `AddEventListener` / `EventTrigger` / `RemoveEventListener` 共 36 个方法
- `EventModule.cs` 删 4-15 参数版 `EventTrigger` 实现 12 个

#### 保留
- 0-3 参数变体（覆盖现有所有真实使用 + 1 档余量）
- `AddEventListener<TAction>` / `RemoveEventListener<TAction>` 多参泛型路径（基于 `MulticastDelegate` 约束，参数数量无关）

#### 收益
- `EventSystem.cs` 462 → 158 行（-304 行）
- `EventModule.cs` 271 → 155 行（-116 行）
- 顺手解决 P0 #14 line 125 typo 在死代码段里也不再出现
- 文件总行数 ~420 行 → 真正核心 ~310 行；新人 onboarding 时不再被"为什么有 16 路重载"刷屏

#### 实际使用范围审计
- `AddEventListener / RemoveEventListener` 最高 1 泛型参数（仅 `<string>`，1 处）
- `EventTrigger` 最高 2 个参数（推流错误 `(code, msg)`，多处）
- 全 SDK runtime + Tests 零个 4+ 参数调用

### MonoSystem 自绑定 + ResetForUnInit 收敛 (2026-05-21) [PR-A + 时序补丁]

#### Fixed (补丁)
- **EnsureBootstrap AddComponent 顺序：MonoSystem 必须先于 MVXRSDKManager 添加**——
  AddComponent 同步触发 Awake，MVXRSDKManager.Awake 调 *Manager.Start()；当前所有 Start()
  都没调 MonoSystem.AddUpdateListener 所以恰好不踩坑，但顺序反了的话未来在 Start() 加任何
  监听订阅就 NRE。调换顺序后 Manager.Start 阶段 MonoSystem.instance 已稳定绑定
- 新增防御测试 `Bootstrap_OrderEnsuresMonoSystemBoundBeforeManagers` 钉死这个顺序约束



#### Changed
- `MonoSystem.Awake` 自绑定 `static instance`：组件挂载即可用，不再依赖 `MonoSystem.Init()` 调用时机；删除 `EnsureInstance` 懒绑定补丁
- `MonoSystem.ResetForUnInit` 收敛职责：只停 SDK 自家协程，**不再**清 `updateEvent / lateUpdateEvent / fixedUpdateEvent` 监听
- `MonoSystem.Init` 方法删除（不再需要）；`MVXRSDK.InitSystems` 同步去掉对应调用
- `MonoSystem.OnDestroy` 清 `instance == this` 时的 static 引用，避免悬空

#### Fixed
- **跨 Init/UnInit 长生命周期外部订阅丢失**：玩家相机上的 `NetworkTransform`、障碍物上的 `SpaceObstacles` 等 MonoBehaviour 在 UnInit 后保留订阅，二次 Init 后继续 tick（之前 ResetForUnInit 一刀切清空导致失效）
- `EventSystem.cs:125` AddEventListener<T0..T12> 泛型签名最后一个参数 typo（`T2` → `T12`）

#### Added (regression tests)
- `Assets/Tests/Runtime/MonoSystemLifecycleTests.cs` 4 条：
  - `AddUpdateListener_BeforeInit_NoNRE` — Awake 阶段订阅不 NRE
  - `InitMVXRSDK_DoesNotClearExistingSubscriptions` — Init 不清外部订阅
  - `ResetForUnInit_DoesNotClearExistingSubscriptions` — UnInit 不清外部订阅
  - `InitUnInitInit_ExternalSubscription_Preserved` — 二次 Init 后订阅 invoke 正常

### Tests 移出 SDK 包 (2026-05-21)

#### Changed
- `Assets/com.myverse.xrsdk/Tests/` → `Assets/Tests/`：测试代码与场景脱离 SDK 包，不再随 UPM 分发
- SDK 包对外只剩 `Runtime/` + `Samples/Demo/` + 文档
- asmdef 引用未改（仍依赖 `MVXRSDK`），EditMode/PlayMode 测试入口不变
- CLAUDE.md / ONBOARDING.md 路径引用同步

### Demo 场景修复缺失引用 + 视觉完善 (2026-05-21)

#### Changed
- `Samples~/Demo` → `Samples/Demo`：脚本不再被 `~` 排除，dev workspace 直接编译，场景 MVXRSDKDemo 组件不再 Missing Script
- `package.json` samples path 同步指向 `Samples/Demo`
- 文档（index.md / CLAUDE.md）路径引用同步

#### Added (场景视觉)
- `Directional Light`（rotX=50, rotY=-30，避免场景全黑）
- `RootNode/Marker_Red` / `Marker_Green` / `Marker_Blue`（3 个彩色立方体标记点）+ `Marker_Yellow`（黄色球体，场景中心高度参考物）
- 5 份 URP Lit 材质 `Samples/Demo/Materials/Mat_*.mat`（Red / Green / Blue / Yellow / Floor）
- 3 台相机 ClearFlags=SolidColor + 不同背景色（主蓝灰 / Director1 紫色 / Director2 青色），切镜时画面变化肉眼可辨
- DirectorCamera1 / 2 转向场景中心（rotY=-110 / +110，rotX=15 向下俯视）

### Samples Demo 全模块联合示例 (2026-05-21)

#### Added
- `Samples~/Demo/MVXRSDKDemo.cs` —— 总控脚本（覆盖启动模式 Production/WsDirect、节点注册、积分扣除、推流装配、切镜真链路/本地直切、录屏、全局错误、热替换/注销）
- `Samples~/Demo/MVXRSDKDemo.unity` —— 测试场景（XR Rig + MainCamera + DirectorCamera×2 + RootNode + Floor + Demo 总控 GO 全部装配完毕）
- Documentation~/index.md §2.3 增补按键说明表

#### Removed
- `Samples~/Demo/TestSDK.cs` —— 被新 MVXRSDKDemo 完全覆盖

#### Changed
- `package.json` samples 描述更新为"全模块联合示例"

### 推流工具完整文档化 (2026-05-21)

#### Added (Documentation~/index.md)
- §8.2 画面源（IStreamSource）：`RenderTextureStreamSource` 与 `CameraStreamSource` 两种用法，各自的性能/约束/生命周期事件
- §8.3 推流装配组件 `MVXRStreamRig`：Inspector 字段、Ready/OnSwitched/OnRestored 事件、状态查询、与"业务自管"路径的对比
- §8.4 切镜（运行时切换画面源）：Rig 的 `SwitchCameraTemporary`/`RestoreOriginalCamera` + 底层 `SetStreamSource` 切源约定
- §8.5 音频推流（PCM 推送）：`PushGameAudioPcm` / `PushMicPcm` API 用法 + 采样率/通道约束 + Rig 自动调用关系

#### Changed
- §8 推流与录屏 章节顺序调整：原 8.2 录屏 / 8.3 Editor Debug / 8.4 推流配置 顺延为 8.6 / 8.7 / 8.8

### 文档收敛 (2026-05-21)

#### Removed
- 删除 `README.md`：内容（安装/依赖/快速开始/功能模块/FAQ）合并到 `Documentation~/index.md`
- 从 `Third Party Notices.md` 移除已删除的 LitJson 条目（v2 已删除该库）

#### Changed
- `Documentation~/index.md` 章节号顺延：新增 `2. 安装与依赖`（吸收原 README 的安装/依赖/示例/功能模块表）；原 2-10 节顺延为 3-11 节
- 全 SDK 用户文档收敛到两份：
  - **说明文档** = `Documentation~/index.md`
  - **更新文档** = `CHANGELOG.md`
- `LICENSE.md` / `Third Party Notices.md` 作为法律合规文件保留（BSD-3-Clause / zlib 许可要求保留版权声明，不可删）

### 自身节点改为主动注册 (2026-05-21)

#### BREAKING
- **删除** `[RuntimeInitializeOnLoadMethod(AfterSceneLoad)]` 自动抓取 `Camera.main` 的逻辑——业务侧改为主动调 `MVXRSDK.RegisterSelfNode(Transform)`
- 旧依赖 `Camera.main` 抓取，在测试场景 / 多相机 / 延迟构造场景下会失效；改为主动注册避免意外

#### Added
- **新增** `public MVXRSDK.RegisterSelfNode(Transform node)`：注册（或热替换）自身节点；自动挂 `NetworkTransform` 组件并切到 Reporter 角色
- **新增** `public MVXRSDK.UnRegisterSelfNode()`：注销自身节点；停止本机位姿上报（节点上的 NetworkTransform 组件保留，messageType 置 None）
- **新增** internal events `OnSelfNodeRegistered` / `OnSelfNodeUnregistered`（仅 SDK 内部使用）

#### Changed
- `SpaceObstacles` 改为每帧实时读 `MVXRSDK.SelfTransform`（去掉 OnEnable 缓存），支持自身节点运行时注册/热替换/注销即时生效
- `UnInitMVXRSDK` 资源释放阶段追加 `UnRegisterSelfNode()` 调用

### NetworkTransform 模块重构 (2026-05-21)

#### Changed
- `Operation/NetworkTransform/` 模块拆分为数据/表现两层：新增 `NetworkTransformStateStore` 持有每个远端玩家最新位姿快照，`NetworldTransformModule` 改为订阅 Store + 监听 XR Offset Node 注册/注销事件
- XR Offset Node 未注册时只缓存远端玩家位姿，不实例化角色 GO；XR Node 注册（或热替换）时按最新快照回放角色 GO；XR Node 注销时清空所有角色 GO 但保留快照
- 房间解散事件改为 `Store.ClearAndBroadcast()` 广播每个角色移除，表现层同步释放 GO，订阅关系保留

#### Fixed
- 修复 XR Offset Node 未注册时，`NetworldTransformModule.AcquireRole` 错误地 `Instantiate(parent: null)` 导致远端玩家落到根场景的退化行为
- `ApplyToScene` 对 `SelfTransform` 为空（如测试场景无 Main Camera）做容错：跳过距离判定而非 NRE

### SDK 生命周期对称修复 (2026-05-21)

#### Fixed
- **二次 Init NRE**：`InitSystems()` 调用从 `RuntimeInitializeOnLoadMethod` bootstrap 搬到 `InitMVXRSDK`，让 `UnInit → 再 Init` 路径下 `SocketSystem` 等 System 正确重建（修 PR-3 遗留 bug）
- **PoolRoot GO 泄漏**：`PoolSystem` 新增 `ResetForUnInit` 销毁 PoolRoot GO 并 null 模块字段，反复 Init/UnInit 不再累积 GO
- **OnApplicationQuit 未 Init 状态 NRE**：`SocketSystem.Clear` 加 null 守卫，未 Init 或 UnInit 后退出应用不再抛 NRE

#### Changed
- 抽取 `MVXRSDK.EnsureBootstrap()` 幂等方法承载 bootstrap 主体，启动钩子与 EditMode 测试都调它
- `RuntimeInitializeOnLoadMethod Init()` bootstrap 只创建 `MVXRSDKManager` GO + `MonoSystem` MonoBehaviour，不再触发 System 层初始化
- `EventSystem` 新增 `ResetForUnInit` 替代 `UnInitMVXRSDK` 内的 `EventSystem.Clear()` 调用——既清监听又 null 模块，符合对称释放语义

### Migration Guide (v1.x → v2.x)

```csharp
// 1. 字段重命名
MVXRSDK.PicoId            → MVXRSDK.DeviceId

// 2. 状态查询
MVXRSDK.IsInitSdk          → MVXRSDK.IsReady           (State >= LocalReady)
SocketSystem.IsConnect     → MVXRSDK.IsConnected
                            或 MVXRSDK.State == MVXRSDKState.Connected

// 3. 事件签名
OnPushStreamFailed += (int c, string m) => ...
                            → (MVXRSDKErrorCode c, string m) => ...
OnPushStreamStopped += (bool active) => ...
                            → (StreamStopReason reason) => ...
OnRecordResult += (bool ok, string err) => ...
                            → (MVXRSDKErrorCode code, string err) => {
                                bool ok = code == MVXRSDKErrorCode.Ok;
                                ...
                              }

// 4. 推流录屏的 PicoDeviceId pb 字段（pb 协议字段名不变，但传入用 DeviceId）
new StartRecordOptions {
    PicoDeviceId = MVXRSDK.DeviceId    // 旧：MVXRSDK.PicoId
}

// 5. 节点注册顺序约束放宽
// 旧版本：必须 Init 前调；v2 任何时机可调，无需调整代码顺序
```

---

## [1.1.0] - 2026-05-14

### BREAKING
- `MVXRSDK.OnTransactionVerification` 从 `Action<bool>` 升级为 `event Action<bool>`
  - **影响**：使用 `= handler`（赋值）或 `?.Invoke(...)`（外部触发）的代码将编译失败
  - **迁移**：把 `MVXRSDK.OnTransactionVerification = h;` 改为 `MVXRSDK.OnTransactionVerification += h;`；外部不能再触发该事件
- 推流/录屏对外 API 全部接入 pb 真实协议，签名变化：
  - `MVXRSDK.StartRecord(string tag)` → `MVXRSDK.StartRecord(StartRecordOptions opts)`：游戏必须填写 5 个 pb 字段（RealCamera / CameraId / DurationSec / FileName / PicoDeviceId）
  - 移除 `MVXRSDK.StopRecord()`：pb 协议无 StopRecord，限时由 `DurationSec` 控制，服务端到时自动停
  - `OnPushStreamStarted (string sessionId)` → `(string streamServerIp)`：从来自 NotifyLive 的服务器 IP
  - `OnPushStreamStopped (string sessionId, bool active)` → `(bool active)`：去 sessionId
  - `OnPushStreamFailed (string sessionId, int code, string msg)` → `(int code, string msg)`：去 sessionId
  - `OnRecordResult (bool, string, string, string)` → `(bool success, string errMsg)`：去 recordId 和 fileUrl（pb Response 只含 Success）

### Added
- 推流功能（被动接收播控 WebSocket NotifyLive 推送）
  - `MVXRSDK.SetStreamSource(RenderTexture)` / `ClearStreamSource()`
  - `event OnPushStreamStarted` / `OnPushStreamStopped` / `OnPushStreamFailed`
- 录屏信令转发（游戏主动调，SDK 通过 WebSocket 下发 `logic.StartRecord`；SDK 不做实际录制）
  - `MVXRSDK.StartRecord(StartRecordOptions opts)`
  - `event OnRecordResult (bool success, string errMsg)`
- Editor Debug 入口（仅 Editor，供手测脚本脱离服务端跑通推流链路）
  - `MVXRSDK.Debug_SimulateNotifyLive(string ip, bool start)`
- 引入 Unity Test Framework 测试体系（`Tests/Editor/` + `Tests/Runtime/`）
- `SocketSystem` 暴露公开属性 `IsConnect`

---

## [1.0.3] - 2026-04-09

### Added
- 场景根节点支持注册多个：`RegisterRootNode(Transform)` 可多次调用，每次将节点追加至列表
- 新增 `UnRegisterRootNode(Transform)`：注销指定单个场景根节点
- 网络断线重连失败后，在相机前生成遮罩提示"网络连接失败"（`NetworkFailureHUD`）

### Changed
- `UnRegisterRootNode()` 更名为 `UnRegisterAllRootNodes()`，语义更清晰

### Fixed
- 修复 `SpaceObstaclesModule.RemoveObstacle` 遍历列表时修改列表导致元素跳过的 Bug
- 修复 `NetworkTransform` 与 `SpaceObstacles` 组件销毁时 MonoSystem 监听器未注销的内存泄漏

### Performance
- `SocketModule`：发送请求新增 30 秒超时机制，超时自动回调失败并清理，防止 `m_ClientRequests` 无限驻留
- `SocketModule`：消息 API 解析从两次 `Split` 改为单次 `IndexOf`，减少临时数组分配
- `NetworkTransform`：热路径上报位置时复用 `Vector3` 字段（`.Set()`），消除每帧 GC 分配
- `SpaceObstacles`：缓存 `MVXRSDK.SelfTransform` 引用，距离阈值平方值在 `SetObstacleInfo` 时预算，LateUpdate 不再重复计算
- WebSocket 重连次数上限由无限改为 5 次（耗尽后触发 `SOCKET_RECONNECT_FAILED` 事件）
