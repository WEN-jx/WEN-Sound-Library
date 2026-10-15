# WEN Sound Library 独立 V1 封板评估

**结论（2026-10-15 更新）：暂不封板。安装器开发已完成（MSI 产出并通过构建/静态验证），
但所有运行期验证按计划推迟——真实安装/卸载/升级演练、GUI 复跑、测试套件重跑、
性能复测、真实素材库/声卡验证均未执行，不能对专业日常工作稳定性作无证据承诺。**

## 已验证

- 独立 .NET 10 WPF 工程；Platform 离线 `--smoke` 通过（10-14 实跑）。
- 多库扫描、WAV/MP3 信息探测、试听引擎、分页/多条件检索、标签/分类/收藏、显示名与物理重命名/预览/历史/回退、数据库备份/校验/恢复均有实现与合成测试。
- 正式 `WEN.Audio.SDK`/Contracts 内嵌；发件箱、事件及任务投影、Cleaner 工作流接口准备（未真联调）。
- 数据库迁移链 0001+0002+0003（0003 为 facets/FTS 索引优化，随包分发）；Release 构建 0 警告；**2026-10-14 全量跑过自动化测试（166 Core + 38 Integration = 204 项，见 Regression_Report.md）全绿；此后 GUI 修复（见下）尚未重跑测试**。
- 安装器（2026-10-15 新增，Stage 8）：per-user 自包含 MSI `installer/WEN-Sound-Library-1.0.0.msi`，`build_msi.sh/.cmd` 一键可复现构建；wxs 生成确定性（diff 为空）、490 文件清单与 publish 源逐一一致、无 .pdb、ICE38/ICE57 显式满足。详见 `docs/stage-reports/Stage8_Installer_Report.md`。

## GUI 启动修复（2026-10-15，已进入 MSI 与便携版，运行期未复验）

曾因 `InvariantGlobalization` 导致 `XmlLanguage.GetSpecificity` 抛异常、主窗口静默失败。已修复：
移除不变全球化（Directory.Build.props 注释说明原因）、主窗口创建失败改为响亮报错（日志+错误框+干净退出，不再静默挂起）、
`LibraryNavView` 根元素 Window→UserControl、ProgressBar 绑定 OneWay。修复后构建成功并打入两个交付物；
**GUI 实跑与截图复验尚未做**（10-15 01:39 的截图早于 01:51 的最后一处修复，已弃用）。

## 正式 V1 阻断项（按 2026-10-15 状态重新分级）

1. **运行期验证整体推迟（用户指示）**：MSI 安装/卸载/升级真实演练（含 10-15 凌晨 1603 疑点复验——`inprogressinstallinfo.ipi` 写入被拒，修复后未复验）、安装后 `--smoke`、GUI 人工走查、201 项测试重跑、100k/300k facets 性能复测（0003 索引优化后数据未测）。**这些不完成，第 1 项之前的"安装器缺失"虽已闭合，Gate 仍不通过。**
2. Cleaner `OrganizeLibrary`：**不再视为阻断，按 ADR-0001 决策关闭**——V1 与 Cleaner 的真实协作收敛为哈希校验（HashAsset），整理类任务按设计不支持并在 UI 移除入口；两侧契约文档化。Platform/Cleaner/Audio Bus 真实三方联调仍未做。
3. 30 万合成行性能：facets 优化（0003 索引 + index-driven 密集 FTS 分页）已落地但**未复测**；中文长标签/真实分布未测。
4. 未验证真实声卡/专业素材试听、SSD 实盘扫描吞吐、断电/数据库损坏恢复、多用户或多实例抢占。
5. 未完成 `.manifest` 之外的整机灾备演练（异地副本、系统还原后恢复）。

**后续建议**：按用户通知后进入测试阶段——先做 Stage 8 报告第 4 节安装演练清单与 201 项测试重跑，再做 facets 复测与真实库/声卡验证，全部闭环后重跑本 Gate。任何原素材物理操作必须由用户预览与明确确认。
