# WEN.Audio.Platform.SDK (vendored)

本目录为 **WEN Audio Platform 官方 SDK 的内嵌副本（vendored copy）**。

- 来源：`WEN-Audio-Platform` 仓库 `src/WEN.Audio.Contracts` 与 `src/WEN.Audio.SDK`（提交 `96674e8` 时代的 1.2）
- 来源版本：**1.2**（`ProtocolVersions.Current = Contract = "1.2"`，`MinClient = "1.0"`）
- 内嵌原因：WEN Sound Library 必须**独立启动、独立构建**（不依赖 Platform 仓库在磁盘上的位置），
  同时必须使用 Platform 正式 SDK 与协议。
- 升级方式：用新版官方 SDK 源码整体替换本目录两个项目，并核对 `docs/PLATFORM_INTEGRATION.md`
  中的协议版本矩阵。禁止私自修改 vendored 源码；如需定制，请在 Core 的 Platform 适配层包装。

## 版本历史

| vendored 版本 | 升级原因 |
|---|---|
| 1.0 | 首次内嵌（Step5 接入） |
| 1.2 | 原样带入 1.2 修复：①`SubscribeEventsAsync` 改为**在事件连接上注册**（旧实现用主管道令牌在事件管道上订阅，Host 判为未注册，事件流实际一条都收不到）②新增 `FileModel`（FileId/LocationId 与 `IsRename`）与 `UniversalModel`（协议版本常量） |

## 依赖边界（不得被破坏）

两个项目只依赖 .NET BCL，互相之间仅 SDK → Contracts。不含任何 Platform 内部项目
（Storage / Events / Tasks / Security / Protocol），因此可整体拷贝而不拖入宿主实现。

SDK 约定见平台官方文档：

- `WEN-Audio-Platform/handoff/Step5_Library_Integration_Spec.md`（Library 接入规范）
- `WEN-Audio-Platform/docs/Spec/api-reference.md`
- `WEN-Audio-Platform/docs/ADR/ADR-008-sdk-language-strategy.md`
