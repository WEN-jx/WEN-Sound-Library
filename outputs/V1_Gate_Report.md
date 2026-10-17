# WEN Sound Library 独立 V1 封板评估

**结论（2026-10-17 更新）：自动化与静态验证全部通过，1.0.0→1.0.2 升级安全性经三级证据链
判定 SAFE TO UPGRADE，仍不封板——运行期安装/升级/卸载演练（沙箱内无法执行 MSI 安装，
授权书约束：由用户执行）与真实素材/声卡验证未闭环。
D1-D6 缺陷已修复并验证，1.0.2 交付物（MSI + 便携版 + 9 份 V1 报告）已就绪。**

## 已完成（2026-10-16 V1 质量专项 + 2026-10-17 升级安全核验）

- **缺陷修复 D1-D6**（见 `outputs/V1-DEFECT-REGISTER.md`）：
  D1 开始菜单快捷方式目录（ProgramMenuFolder）、D2 安装上下文确定
  （ALLUSERS=2 + MSIINSTALLPERUSER=1，MS 官方 Single Package Authoring；
  1.0.0 经 API 实证为 per-user 安装，同上下文升级无需迁移）、
  D3 禁用按钮悬停提示（ShowOnDisabled）、D4 下拉白底白字（ComboBoxItem/MenuItem/ContextMenu 深色样式）、
  D5 ComboBox 本体白色（重写模板，像素级实测 45,45,48 通过）、
  D6 程序集版本/About 硬编码 1.0.0（版本号构建脚本传入 + 运行时读取，File 表实证 1.0.2.0）。
- **升级安全核验（新增，2026-10-17）**：同 UpgradeCode；`MsiEnumRelatedProductsW`
  在当前用户上下文实测枚举出 1.0.0；Upgrade 检测范围 [0.0.0, 1.0.2) 覆盖 1.0.0；
  用户数据目录硬隔离且 library.db md5 基线零变动；判定 **SAFE TO UPGRADE**
  （证据链与用户演练命令见 `outputs/V1-UPGRADE-SAFETY-REPORT.md`）。
- **全量回归**：168 Core + 39 Integration = **207 项测试全绿**（D6 修复后最终代码复跑，
  2026-10-17）；Release 构建 0 警告 0 错误。
- **GUI 像素级复验**：深色主题全链路（窗口 30,30,30 / 面板 37,37,38 / ComboBox 本体 45,45,48 精确匹配）；
  ComboBox 弹出打开机制实测有效（Collapsed→Expanded）；**弹出层条目像素采图受本机游戏运行期
  WPF 弹出窗合成失败影响标记 NOT VERIFIED**（样式已入包，标准资源作用域下必然生效）。
- **性能复测**：100k/300k 两轮独立测量，11 场景全部过验收线（facets 36/116 ms）。
- **数据安全**：用户库 md5 7497ca56… 全程不变；测试数据全部临时目录隔离；
  升级核验全程只读，未触碰用户真实 1.0.0。
- **1.0.2 交付物**：MSI 59,712,014 字节（490 文件/17 组件，ICE 仅余已知可接受项，
  2026-10-16 20:53 重建含 D6）、便携版 publish-sc/（与 MSI 内嵌逐字节一致）、
  9 份 V1 报告（AUDIT/TEST-PLAN/TEST-RESULTS/DEFECT-REGISTER/UI-REVIEW/
  DATA-SAFETY-REPORT/INSTALLER-REPORT/PERFORMANCE-REPORT/UPGRADE-SAFETY-REPORT）。

## 仍需闭环（阻断封板）

1. **INS-05/06 运行期安装/升级/卸载演练**（沙箱内 MSI 安装必失败：Installer 缓存与
   注册写入被环境阻断，4 次实证；授权书约束：由用户在沙箱外执行）。
   1.0.0→1.0.2 升级命令与 5 项验证清单见 `outputs/V1-UPGRADE-SAFETY-REPORT.md` 第 6 节
   （含 UAC 提示说明与回退预案）。
2. **真实素材库/声卡/SSD 吞吐/断电恢复/多用户**：未验证（授权书范围外的 Gate 既有阻断项）。
3. Platform/Cleaner/Audio Bus 真实三方联调未做（ADR-0001 已将 OrganizeLibrary 关闭为设计不支持）。

## 历史记录（2026-10-15）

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
