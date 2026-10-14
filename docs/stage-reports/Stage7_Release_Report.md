# Stage 7：性能、数据保护、回归与发布

日期：2026-10-14。状态：**工程发布候选物已产出；V1 正式封板未通过**。

- 构建 Release 0 错误 0 警告；163 Core + 38 Integration 共 201 项测试通过；发布目录 `outputs/WEN-Sound-Library-v1-win-x64/`，独立 `--smoke` 返回 `SMOKE OK`。
- 新增 0002 全库文件名索引并将迁移脚本纳入 publish；100k/300k 合成数据库实测，30 万行全库首页/翻页/标签/计数达标，facets 535 ms、宽前缀 292 ms 仍待优化，详见 `outputs/Performance_Report.md`。
- `BackupService` 支持 SQLite VACUUM INTO + SHA256 manifest、完整性校验、恢复前快照；用户数据说明详见 `docs/USER_DATA_PROTECTION.md`。未做断电/跨机迁移实测。
- 发布产物是可解压运行的 Windows x64 framework-dependent 程序，**不是 MSI/EXE 安装器**，需要预装 .NET 10 Windows Desktop Runtime；升级前备份库，覆盖应用目录但保留 `%LOCALAPPDATA%` 数据库。真实安装/卸载与用户升级演练未完成。
- V1 封板未通过原因：安装器缺失、真实音频库/声卡和专业工作流测试缺失、Cleaner schema 待签署、真实三产品联合测试缺失、标签/facets 目标未全达。相关阻断不应被“自动化测试全绿”掩盖。
