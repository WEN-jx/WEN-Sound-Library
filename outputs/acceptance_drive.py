# -*- coding: utf-8 -*-
"""实机验收驱动 v3：SendMessage 直投消息队列（不抢前台、不干扰用户前台应用）。

与 v2 的差异：
- 对话框打开改鼠标点击探测（Tab+Enter 对未激活 WPF 窗口不可靠）；
- count_files 改用普通连接 + busy_timeout（WAL 库只读 URI 连接会失败）；
- 搜索框先点击再输入；截图全程留证。
"""
import ctypes
import os
import subprocess
import sys
import time
from ctypes import wintypes

LNK = r"C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk"
TESTDIR = r"C:\Users\W E N\Desktop\WEN Sound Library Test"
TEST_DB = os.path.join(TESTDIR, "data", "library.db")
AUDIO_DIR = r"C:\Windows\Media"
OUT = os.path.dirname(os.path.abspath(__file__))
PS_SHOT = os.path.join(OUT, "screenshot.ps1")
PY = "C:/Users/W E N/.workbuddy-ai/binaries/python/versions/3.13.12/python.exe"

UNTIL = int(sys.argv[1]) if len(sys.argv) > 1 else 99

user32 = ctypes.windll.user32
WM_KEYDOWN, WM_KEYUP, WM_CHAR = 0x0100, 0x0101, 0x0102
WM_LBUTTONDOWN, WM_LBUTTONUP, WM_MOUSEMOVE = 0x0201, 0x0202, 0x0200
WM_RBUTTONDOWN, WM_RBUTTONUP = 0x0204, 0x0205

VK = {"tab": 0x09, "enter": 0x0D, "esc": 0x1B, "down": 0x28, "up": 0x26, "space": 0x20, "f": 0x46}

RESULTS = []


def note(ok, label, detail=""):
    RESULTS.append((ok, label, detail))
    print(("  [PASS] " if ok else "  [FAIL] ") + label + (" :: " + str(detail) if detail else ""))


def find_windows(title_contains):
    results = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def enum_proc(hwnd, lparam):
        if user32.IsWindowVisible(hwnd):
            buf = ctypes.create_unicode_buffer(256)
            user32.GetWindowTextW(hwnd, buf, 256)
            if title_contains.lower() in buf.value.lower():
                results.append((hwnd, buf.value))
        return True

    user32.EnumWindows(enum_proc, 0)
    return results


def main_hwnd():
    ws = [h for h, t in find_windows("WEN Sound Library") if t.strip() == "WEN Sound Library"]
    return ws[0] if ws else None


def dialog_hwnd(title):
    ws = find_windows(title)
    return ws[0] if ws else None


def key(hwnd, name, n=1):
    vk = VK.get(name, 0)
    for _ in range(n):
        user32.SendMessageW(hwnd, WM_KEYDOWN, vk, 0)
        time.sleep(0.03)
        user32.SendMessageW(hwnd, WM_KEYUP, vk, 0)
        time.sleep(0.06)


def send_text(hwnd, s):
    for ch in s:
        user32.SendMessageW(hwnd, WM_CHAR, ord(ch), 0)
        time.sleep(0.012)


def rect(hwnd):
    r = wintypes.RECT()
    user32.GetWindowRect(hwnd, ctypes.byref(r))
    return r


def click(hwnd, sx, sy, right=False, dbl=False, shift=False):
    pt = wintypes.POINT(sx, sy)
    user32.ScreenToClient(hwnd, ctypes.byref(pt))
    cx, cy = pt.x, pt.y
    lp = (cy << 16) | (cx & 0xFFFF)
    mk = 0x0004 if shift else 0x0001  # MK_SHIFT / MK_LBUTTON
    if dbl:
        user32.SendMessageW(hwnd, WM_MOUSEMOVE, 0, lp)
        user32.SendMessageW(hwnd, WM_LBUTTONDOWN, mk, lp)
        time.sleep(0.03)
        user32.SendMessageW(hwnd, WM_LBUTTONUP, 0, lp)
        time.sleep(0.03)
        user32.SendMessageW(hwnd, WM_LBUTTONDOWN, mk, lp)
        time.sleep(0.03)
        user32.SendMessageW(hwnd, WM_LBUTTONUP, 0, lp)
        time.sleep(0.15)
        return
    dn, up = (WM_RBUTTONDOWN, WM_RBUTTONUP) if right else (WM_LBUTTONDOWN, WM_LBUTTONUP)
    user32.SendMessageW(hwnd, WM_MOUSEMOVE, 0, lp)
    time.sleep(0.02)
    user32.SendMessageW(hwnd, dn, mk, lp)
    time.sleep(0.05)
    user32.SendMessageW(hwnd, up, 0, lp)
    time.sleep(0.12)


def click_rel(hwnd, rx, ry, **kw):
    r = rect(hwnd)
    click(hwnd, r.left + rx, r.top + ry, **kw)


def shot(name):
    subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass",
                    "-File", PS_SHOT, os.path.join(OUT, name)], capture_output=True)
    p = os.path.join(OUT, name)
    print("  shot:", name, "OK" if os.path.exists(p) else "MISSING")


def dbq(sql):
    for _ in range(8):
        r = subprocess.run(
            [PY, "-c",
             "import sqlite3;con=sqlite3.connect(%r,timeout=10);cur=con.execute(%r);"
             "print([tuple(x) for x in cur.fetchall()]);con.close()" % (TEST_DB, sql)],
            capture_output=True, text=True)
        s = r.stdout.strip().splitlines()
        if s:
            try:
                return eval(s[-1])
            except Exception:
                pass
        time.sleep(0.7)
    return None


def n_files():
    r = dbq("SELECT COUNT(*) FROM audio_files")
    return r[0][0] if r else -1


def n_libs():
    r = dbq("SELECT COUNT(*) FROM libraries WHERE is_removed=0")
    return r[0][0] if r else -1


print("=== STEP 0: 经快捷方式启动（等同双击） ===")
os.startfile(LNK)
hw = None
for i in range(30):
    time.sleep(1)
    hw = main_hwnd()
    if hw:
        break
assert hw, "主窗口未找到"
r = rect(hw)
print("  main_hwnd =", hw, "rect =", (r.left, r.top, r.right, r.bottom))
time.sleep(1.5)
shot("ui-01-empty.png")
note(n_libs() == 0, "空库启动：libraries=0", n_libs())
print("  files_in_db:", n_files())
if UNTIL <= 0:
    sys.exit(0)

print()
print("=== STEP 1: 点击工具栏“＋ 音效库”打开添加对话框（坐标探测） ===")
d = None
probes = [672, 690, 710, 730, 750, 660, 640]
for px in probes:
    click_rel(hw, px, 51)
    time.sleep(0.7)
    d = dialog_hwnd("添加音效库")
    if d:
        print("  dialog_opened at toolbar x_rel =", px, "hwnd =", d)
        break
    key(hw, "esc")  # 关掉可能误触的排序下拉
    time.sleep(0.3)
if not d:
    # 回退：面板头部“添加”按钮
    for py in (98, 110, 86):
        for px in (149, 130, 170):
            click_rel(hw, px, py)
            time.sleep(0.6)
            d = dialog_hwnd("添加音效库")
            if d:
                print("  dialog_opened via nav-header btn x=%d y=%d" % (px, py))
                break
        if d:
            break
assert d, "未能打开添加音效库对话框"
dr = rect(d)
print("  dialog rect =", (dr.left, dr.top, dr.right, dr.bottom))
shot("ui-02-adddialog.png")
if UNTIL <= 1:
    sys.exit(0)

print()
print("=== STEP 2: 输入真实目录 C:\\Windows\\Media 并确认 ===")
click(hw, dr.left + 240, dr.top + 52)  # RootPath 文本框
time.sleep(0.5)
send_text(d, AUDIO_DIR)
time.sleep(1.0)
shot("ui-03-adddialog-filled.png")
key(d, "enter")
time.sleep(3.0)
if dialog_hwnd("添加音效库") is not None:
    # Enter 未触发则改点“添加”按钮
    key(d, "esc")
    time.sleep(0.2)
    click(hw, dr.left + 459, dr.top + 180)
    time.sleep(3.0)
note(dialog_hwnd("添加音效库") is None, "对话框已关闭")
libs = dbq("SELECT id, name, root_path FROM libraries")
print("  libraries:", libs)
note(bool(libs), "音效库已入库", libs)
if UNTIL <= 2:
    sys.exit(0)

print()
print("=== STEP 3: 等待初始扫描完成 ===")
n = 0
for i in range(90):
    time.sleep(1)
    n = n_files()
    if n > 0:
        print("  scan_done files =", n, "after", i + 1, "s")
        break
print("  files_in_db:", n)
note(n > 0, "扫描完成：audio_files > 0", n)
time.sleep(2)
hw = main_hwnd() or hw
r = rect(hw)
shot("ui-04-library-added.png")
time.sleep(1)
shot("ui-05-list-with-files.png")
print("  sample rows:", dbq("SELECT file_name, duration_ms FROM audio_files ORDER BY file_name LIMIT 5"))

print()
print("ACCEPTANCE_STEPS_0_3_DONE")
