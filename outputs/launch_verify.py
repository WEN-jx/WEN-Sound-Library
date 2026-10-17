# -*- coding: utf-8 -*-
"""实机验证：经快捷方式启动测试版，核验窗口/数据库隔离/日志/重启能力。"""
import ctypes
import hashlib
import os
import subprocess
import time

LNK = r"C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk"
TESTDIR = r"C:\Users\W E N\Desktop\WEN Sound Library Test"
PROD_DB = r"C:\Users\W E N\AppData\Local\WEN Sound Library\data\library.db"
TEST_DB = os.path.join(TESTDIR, "data", "library.db")
LOGDIR = os.path.join(TESTDIR, "logs")
IMG = "WENSoundLibrary.App.exe"


def md5(p):
    h = hashlib.md5()
    with open(p, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def tasklist_info():
    r = subprocess.run(
        ["tasklist", "/FI", "IMAGENAME eq %s" % IMG, "/V", "/FO", "CSV"],
        capture_output=True)
    return r.stdout.decode("utf-8", "replace").strip()


def dump_logs(tag):
    if not os.path.isdir(LOGDIR):
        print("[%s] logs 目录不存在" % tag)
        return
    for fn in sorted(os.listdir(LOGDIR)):
        p = os.path.join(LOGDIR, fn)
        print("[%s] log_file=%s size=%d" % (tag, fn, os.path.getsize(p)))
        with open(p, "r", encoding="utf-8", errors="replace") as f:
            lines = f.readlines()
        print("[%s] --- log 尾部 15 行 ---" % tag)
        for ln in lines[-15:]:
            print("[%s] %s" % (tag, ln.rstrip()))


print("########## 阶段 1：启动前基线 ##########")
prod_md5_before = md5(PROD_DB)
test_md5_before = md5(TEST_DB)
print("prod_db_md5_before = %s" % prod_md5_before)
print("test_db_md5_before = %s" % test_md5_before)
print("exe_exists = %s" % os.path.exists(os.path.join(TESTDIR, IMG)))

print()
print("########## 阶段 2：经快捷方式启动（等同双击）##########")
os.startfile(LNK)
time.sleep(15)  # WPF 初始化 + Platform 尽力启动（最长 10s 兜底）

tl = tasklist_info()
print("--- tasklist /V ---")
print(tl)

proc_alive = IMG.lower() in tl.lower()
print("process_alive = %s" % proc_alive)
print("window_title_present = %s" % ("WEN Sound Library" in tl))

print()
print("########## 阶段 3：启动后数据与日志检查 ##########")
print("test_db_exists = %s" % os.path.exists(TEST_DB))
print("test_db_mtime = %s" % time.ctime(os.path.getmtime(TEST_DB)))
test_md5_after = md5(TEST_DB)
prod_md5_after = md5(PROD_DB)
print("test_db_md5_after  = %s (变化属预期：测试库被打开/写入)" % test_md5_after)
print("prod_db_md5_after  = %s" % prod_md5_after)
print("PROD_DB_UNCHANGED  = %s" % (prod_md5_after == prod_md5_before))
dump_logs("RUN1")

print()
print("########## 阶段 4：关闭后重启验证 ##########")
# 优雅关闭（taskkill 无 /F 发送 WM_CLOSE，触发 OnExit 关闭钩子）
subprocess.run(["taskkill", "/IM", IMG], capture_output=True)
time.sleep(6)
tl2 = tasklist_info()
still_alive = IMG.lower() in tl2.lower()
print("closed_after_wm_close = %s" % (not still_alive))
if still_alive:
    subprocess.run(["taskkill", "/F", "/IM", IMG], capture_output=True)
    time.sleep(3)
    print("force_killed = %s" % (IMG.lower() not in tasklist_info().lower()))

# 重启
os.startfile(LNK)
time.sleep(12)
tl3 = tasklist_info()
print("--- tasklist /V (重启后) ---")
print(tl3)
print("relaunch_alive = %s" % (IMG.lower() in tl3.lower()))
print("relaunch_window = %s" % ("WEN Sound Library" in tl3))

print()
print("########## 阶段 5：关闭 + 最终状态 ##########")
subprocess.run(["taskkill", "/IM", IMG], capture_output=True)
time.sleep(6)
if IMG.lower() in tasklist_info().lower():
    subprocess.run(["taskkill", "/F", "/IM", IMG], capture_output=True)
    time.sleep(3)
print("final_closed = %s" % (IMG.lower() not in tasklist_info().lower()))
prod_md5_final = md5(PROD_DB)
print("prod_db_md5_final = %s" % prod_md5_final)
print("PROD_DB_NEVER_TOUCHED = %s" % (prod_md5_final == prod_md5_before))
dump_logs("FINAL")
print()
print("########## 验证结束 ##########")
