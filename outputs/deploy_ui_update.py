# -*- coding: utf-8 -*-
"""更新桌面测试版：替换程序文件，保留 data/（测试库）与 logs/。

⚠ Windows 大小写不敏感卷特性：发布产物的 `Data` 目录（Migrations）与测试库
`data` 目录在文件系统层是同一个目录（NTFS 查找不敏感）。因此：
- 移除阶段：大小写不敏感跳过 data/logs；
- 复制阶段：目录合并（dirs_exist_ok=True），不得整树覆盖，避免误删 library.db。
"""
import hashlib, os, shutil

SRC = r"E:/WorkBuddy Ai/2026-10-13-14-53-41/outputs/publish-sc-ui"
DST = r"C:/Users/W E N/Desktop/WEN Sound Library Test"
KEEP = {"data", "logs"}  # 测试库与日志（大小写不敏感）不替换

def md5(p):
    h = hashlib.md5()
    with open(p, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()

test_db = os.path.join(DST, "data", "library.db")
before = md5(test_db) if os.path.exists(test_db) else None
print("test_db_before =", before)

# 1) 清除旧程序文件（大小写不敏感保留 data/logs）
removed = 0
for name in os.listdir(DST):
    if name.lower() in KEEP:
        continue
    p = os.path.join(DST, name)
    if os.path.isdir(p):
        shutil.rmtree(p)
    else:
        os.remove(p)
    removed += 1
print("removed_top =", removed)

# 2) 复制新发布产物（目录合并，保库）
copied = 0
for name in os.listdir(SRC):
    s = os.path.join(SRC, name)
    d = os.path.join(DST, name)
    if os.path.isdir(s):
        shutil.copytree(s, d, dirs_exist_ok=True)
    else:
        shutil.copy2(s, d)
    copied += 1
print("copied_top =", copied)

after = md5(test_db) if os.path.exists(test_db) else None
print("test_db_after =", after)
print("TEST_DB_PRESERVED =", before is not None and before == after)

exe = os.path.join(DST, "WENSoundLibrary.App.exe")
print("exe_exists =", os.path.exists(exe), os.path.getsize(exe))
print("coreclr =", os.path.exists(os.path.join(DST, "coreclr.dll")))
print("data_dir =", os.listdir(os.path.join(DST, "data")))
