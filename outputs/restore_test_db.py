# -*- coding: utf-8 -*-
"""恢复测试库（从用户授权备份）并清理 data/ 内误放的 Migrations。"""
import hashlib, os, shutil

DST = r"C:\Users\W E N\Desktop\WEN Sound Library Test"
BACKUP_DB = r"C:\Users\W E N\Desktop\WEN-Sound-Library-Backup-20261017-153941\library.db"
PROD_DB = r"C:\Users\W E N\AppData\Local\WEN Sound Library\data\library.db"
EXPECT = "7497ca56edd90115101e65ea796ea5c0"

def md5(p):
    h = hashlib.md5()
    with open(p, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()

print("backup_md5 =", md5(BACKUP_DB))
print("prod_md5   =", md5(PROD_DB))

data_dir = os.path.join(DST, "data")
# 清理误放的 Migrations（data/ 只应含 library.db）
mig = os.path.join(data_dir, "Migrations")
if os.path.isdir(mig):
    shutil.rmtree(mig)
    print("removed spurious data/Migrations")

# 恢复测试库
target = os.path.join(data_dir, "library.db")
shutil.copy2(BACKUP_DB, target)
print("restored test db, md5 =", md5(target))
print("matches_backup_and_prod =", md5(target) == md5(BACKUP_DB) == md5(PROD_DB) == EXPECT)
print("data contents:", os.listdir(data_dir))
