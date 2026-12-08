# MyVerse XR SDK (`com.myverse.xrsdk`)

多人 XR 协作 SDK：房间同步、空间对齐、WebRTC 推流（WHIP）、导播切镜头。

- Unity 6000.0+（Unity 6 LTS）
- URP 17.0.3+（必需）
- 目标平台：PICO 4 / 4U（OpenXR）、Android

## 安装与更新（Unity Package Manager · Git URL）

Window → Package Manager → 左上角 `+` → **Add package from git URL**（或直接写入 `Packages/manifest.json`）：

| 接入诉求 | Git URL / `Packages/manifest.json` 写法 | 如何更新 |
|---|---|---|
| **跟进 3.x 最新热修（不升 4.x）** | `https://github.com/lucas-hai/myverseXRSDK.git#release/3.x` | 在 Package Manager 选中本包点 **Update** |
| **锁死指定 3.x 版本** | `https://github.com/lucas-hai/myverseXRSDK.git#v3.3.7` | 修改 `manifest.json` 中的 Tag 后保存 |
| **升级并跟进 4.x 最新版** | `https://github.com/lucas-hai/myverseXRSDK.git#main` | 在 Package Manager 选中本包点 **Update**（4.x API 与 3.x 不兼容） |

`Packages/manifest.json` 示例（持续接收 3.x 热修）：

```json
"com.myverse.xrsdk": "https://github.com/lucas-hai/myverseXRSDK.git#release/3.x"
```

> **重要**：包仓默认分支 `main` 已切至 4.x。使用 3.x 的工程**请勿省略 `#release/3.x` 或 `#v3.3.7`**，否则点击 Update 会拉取 `main` 跨大版本升级。

### 依赖说明

安装时 Unity 会自动解析以下依赖（无需手动添加）：

- `com.unity.webrtc` `3.0.0`
- `com.unity.nuget.newtonsoft-json` `3.2.2`
- `com.unity.render-pipelines.universal` `17.0.3`

> 私有仓库需在本机配置好 Git 凭据（SSH key 或 HTTPS token），Unity 才能拉取。

## 示例

Package Manager 选中本包 → Samples → 导入 **Demo**（SDK 全模块联合示例）。

完整 API 手册见 `Documentation~/index.md`。
