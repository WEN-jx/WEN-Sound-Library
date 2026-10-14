# Platform 1.0 接入说明

WEN Sound Library 使用仓库内嵌的官方 `WEN.Audio.SDK` + `WEN.Audio.Contracts`（见 `src/vendor/NOTICE.md`），不直接访问 Platform 内部数据库/管道实现。身份：`wen.sound-library` / `ApplicationKind.SoundLibrary`，能力声明见 `src/WENSoundLibrary.Core/Platform/PlatformConstants.cs`。离线时 Gateway 进入 Unavailable，本地 SQLite 与 NAudio 不依赖 Platform。

对应关系：`audio_files.id` 是 Library 本地记录，`platform_asset_id` 是 Platform Asset ID；`content_hash` 对应内容指纹但不能作为 Asset ID，`path` 是当前缓存位置，用户编辑保存在 `file_user_meta` 和 `file_tags`。内容相同的不同文件副本保持两条记录与独立身份。`operation_log` / `task_projection` / `event_cursor` 跟踪操作、任务和事件消费。

同步：本地编辑先提交本地事务，再通过 outbox 以幂等键投影元数据；连接/发送失败保留待发项并重试。`EventProcessor` 对事件序号、处理记录、路径冲突执行 R1–R7 规则；平台事件不覆盖 Library 用户确认标签/描述。整理任务见 `CLEANER_WORKFLOW.md`。

发布包内含 SDK DLL 与 SQL 迁移脚本，不需要本机存在 Platform 仓库；只有实际跨应用连接需要运行 Platform Host。升级 SDK 时先核对 Platform 官方 1.0 协议与版本矩阵，替换 `src/vendor` 两个完整项目，再跑离线启动、协议兼容和事件幂等回归，禁止直接改写 vendored 源码。V1 未完成在线 Platform 主机 + Cleaner + Audio Bus 的真实三方联调。
