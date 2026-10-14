# WEN.Audio.Platform.SDK (vendored)

本目录为 **WEN Audio Platform 1.0 官方 SDK 的内嵌副本（vendored copy）**。

- 来源：`WEN-Audio-Platform` 仓库 `src/WEN.Audio.Contracts` 与 `src/WEN.Audio.SDK`
- 来源版本：1.0.0（协议冻结版，契约 `SchemaVersions.* = "1.0"`）
- 内嵌原因：WEN Sound Library 必须**独立启动、独立构建**（不依赖 Platform 仓库在磁盘上的位置），
  同时必须使用 Platform 1.0 正式 SDK 与协议（开发单第十一节）。
- 升级方式：用新版官方 SDK 源码整体替换本目录两个项目，并核对 `docs/PLATFORM_INTEGRATION.md`
  中的协议版本矩阵。禁止私自修改 vendored 源码；如需定制，请在 Core 的 Platform 适配层包装。

SDK 约定见平台官方文档：

- `WEN-Audio-Platform/handoff/Step5_Library_Integration_Spec.md`（Library 接入规范）
- `WEN-Audio-Platform/docs/Spec/api-reference.md`
- `WEN-Audio-Platform/docs/ADR/ADR-008-sdk-language-strategy.md`
