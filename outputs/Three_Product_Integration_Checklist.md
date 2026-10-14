# 后续三产品联合测试清单（Library / Cleaner / Audio Bus）

> 在专用测试副本与测试目录执行，不得对用户原始素材执行未确认移动/删除。开始前备份 Library 库并验证 manifest；记录三产品版本与 Platform 协议版本。

- [ ] Platform Host 在线注册 Library、Cleaner 与 Audio Bus；检查各自 App ID、Capability、协议版本协商和离线降级。
- [ ] 签署 `OrganizeLibrary` Parameters schema（版本、库范围、资产 ID、目标目录、冲突策略、保护清单、预览/确认、失败恢复）；Cleaner 明确校验非法参数并拒绝。
- [ ] Library 扫描两盘真实 WAV/MP3 并注册资产；同内容不同路径应对应独立 Asset ID；哈希待算与失败状态留痕。
- [ ] 用户确认标签/分类/显示名后发事件；Cleaner/Platform 回送非用户来源数据不能覆盖已确认字段；循环回放幂等。
- [ ] 整理任务贯通：待整理→提交→接受→执行→完成，以及部分成功/失败/等待用户/取消/可恢复全部状态；核对 Task ID、Operation ID、Correlation ID、幂等键。
- [ ] Cleaner 移动/重命名后 Library 依据 TaskResult.Changes 更新位置；旧路径不匹配、盘离线、同名目标占用时留 Conflict 与可恢复记录。
- [ ] Platform 重启/断线及事件重复、乱序：游标、重投、outbox 去重不丢用户元数据；离线期间 Library 仍可试听/搜索/编辑。
- [ ] Audio Bus 接收/发送资产时保持来源/父 Asset ID 和 Content ID；多份物理副本不能被误合并；事件回流不形成自触发循环。
- [ ] Windows 真实声卡 + DAW 项目引用试听与外部拖放工作流；物理改名后外部项目路径影响必须可预警与恢复。
- [ ] 10万/30万真实资产扫描、查询、播放并行压力，记录 CPU、内存、p50/p95；断电模拟、数据库备份恢复及升级回滚演练。
