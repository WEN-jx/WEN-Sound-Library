# WEN Sound Library — 迁移校验记录（MIGRATION-VERIFICATION）

- 日期：2026-10-18
- 源工程：`E:\WorkBuddy Ai\2026-10-13-14-53-41\`
- 目标工程：`E:\WEN Sound Library Project\`
- 运行数据目标：`E:\WEN Sound Library Data\`
- 迁移提交：`9b2f0d8`（父 `7d46895`）

---

## 1. 复制方式

**完整目录复制（Robocopy），非 `git clone`。**

```
robocopy "E:\WorkBuddy Ai\2026-10-13-14-53-41" "E:\WEN Sound Library Project" ^
         /E /COPY:DAT /DCOPY:DAT /R:2 /W:2 /MT:16
```

- Robocopy 结果：目录 1590/1590，**文件 7465/7465，失败 0**，2.765 GB，exit code 1（= 有文件被复制，成功）。
- 保留：完整 `.git`（所有分支/历史/reflog）、全部源码/项目/配置/测试/文档/outputs/发布/资源、
  **未提交修改**、以及被 `.gitignore` 忽略但属于工程的本地文件（`.nuget`、`scratch`、`publish-sc`）。

---

## 2. 文件完整性校验（独立复核）

校验脚本：`E:\Temp\wen-audit\verify.ps1`（结果 `E:\Temp\wen-audit\verify-result.txt`）

| 校验项 | 结果 |
| --- | --- |
| 文件数量对比 | src 7465 = dst 7465 ✅ |
| 相对路径对比 | missing 0 / extra 0 ✅ |
| 文件大小对比 | size mismatch **0** ✅ |
| **SHA-256 全量哈希对比** | 7465/7465 逐文件哈希一致，**mismatch 0** ✅ |
| 分批策略 | 每 200 文件报告进度，避免一次性占用内存 ✅ |

> 说明：源与目标均含本次新增的 `outputs/MIGRATION-INTEGRITY-REPORT.md`，故计数为 7465（原始扫描为 7464）。

---

## 3. `.git` 完整性校验

| 校验项 | 结果 |
| --- | --- |
| `git fsck --full` | 无错误（空输出） ✅ |
| HEAD 对比 | src `7d46895…6d06` = dst `7d46895…6d06` ✅ |
| `rev-list HEAD` 对比 | 14 个提交逐个一致（IDENTICAL） ✅ |
| 分支 | `main`（唯一） ✅ |
| `git status --porcelain` 对比 | 逐行一致（含未提交修改与未跟踪文件） ✅ |
| 未提交修改 | `V1-UI-MANUAL-ACCEPTANCE.md`（被修改）+ 34 个 outputs 采图（未跟踪）**完整保留** ✅ |

---

## 4. 数据库完整性校验

源库：`C:\Users\W E N\AppData\Local\WEN Sound Library\data\library.db`

| 项 | 源 | 快照 | 迁移后目标 `E:\WEN Sound Library Data\data\library.db` |
| --- | --- | --- | --- |
| `PRAGMA integrity_check` | ok | ok | **ok** |
| 表数量 | 23 | 23 | **23** |
| 各表行数 | （见下） | 相同 | **相同** |
| 迁移记录 | 0001/0002/0003 | 相同 | **相同** |
| 大小 | 258,048 B | 258,048 B | **258,048 B** |
| sha256 | `7c149bfc…f545` | — | `bb5ffca1…31c2`（SQLite backup 重建页，字节不同、逻辑一致） |

- 方法：SQLite 在线备份 API（`sqlite3.Connection.backup`）+ `wal_checkpoint(TRUNCATE)`，
  再以 `integrity_check` 与逐表行数比对确认。
- **未发现 WAL/SHM 残文件**（库处于一致状态），仍按 SQLite 正确方式备份。
- 另存逐字节原始副本 `data/library.db.origcopy`（sha256 = 源 sha256，用于哈希证据）。
- 原库**保留在 C 盘原位**，未删除、未修改。
- 行数：库 0 / 文件 0 / 分类 8 / 其余 0（空库）。

---

## 5. E 盘工程验证

| 项 | 结果 |
| --- | --- |
| 打开解决方案 | `WEN-Sound-Library.slnx`（src 4 + tests 3）✅ |
| 项目引用/资源路径/配置 | 无指向 `C:\` 或旧工程路径的引用（grep 无匹配）✅ |
| `nuget.config` | 缓存路径更新为 `E:\WEN Sound Library Project\.nuget\packages` ✅ |
| 清理陈旧 `bin/obj` | 删除 16 个目录（避免复制来的绝对路径污染构建）✅ |
| **Release 构建** | 成功，**0 警告 / 0 错误**，全部输出位于 `E:\WEN Sound Library Project\…` ✅ |
| Core 测试 | **168 通过 / 0 失败** ✅ |
| Integration 测试 | **39 通过 / 0 失败** ✅ |
| 合计 | **207 / 207 全绿** ✅ |
| `--smoke` 实跑（`--data-root="E:\WEN Sound Library Data"`） | 输出 `SMOKE OK`，退出码 0 ✅ |
| 数据落点验证 | 生成 `E:\WEN Sound Library Data\logs\app-20261018.log`；DB `integrity_check=ok`，sha256 不变（只读打开）✅ |

> 结论：**构建与运行实际使用 E 盘源码与 E 盘数据根，未引用 C 盘旧工程。**

---

## 6. C 盘处置（本阶段）

- C 盘原始源码**不存在**（源码本就在 E 盘）；
  C 盘仅保留：已安装版本、正式数据（已复制一份至 E）、桌面测试副本、备份。
- 本阶段**未删除任何 C 盘文件**，**未卸载**已安装版本。
- 详细清理计划与执行见后续 `E:\WEN Sound Library Releases\C-DRIVE-CLEANUP-PLAN.md` /
  `C-DRIVE-CLEANUP-REPORT.md`（在 E 盘版本通过完整验证后执行）。

---

## 7. 判定

第二部分全部校验项通过：

- [x] 文件数量/路径/大小/SHA-256 全部一致
- [x] `.git` 完整（fsck/HEAD/rev-list）
- [x] 未提交修改完整保留
- [x] 数据库 integrity_check 通过
- [x] E 盘 Release 构建成功
- [x] E 盘版本可正常初始化运行（`--smoke` 通过）
- [x] 程序实际读取 E 盘数据根

**→ 允许进入第三部分（UI 研究）与第四部分（UI 2.0）。**
