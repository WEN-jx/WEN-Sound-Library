# -*- coding: utf-8 -*-
r"""RUN1：干净校准 + 添加音效库。
- 全新启动 → SetFocus → 逐 Tab 截图（12 次）
- 用 diff 判定每步焦点落点，自动找到“＋音效库”后 Enter 打开对话框
- 输入 C:\Windows\Media → Enter 确认 → 轮询扫描完成 → 截图
"""
import ctypes, os, subprocess, sys, time
sys.path.insert(0, r"C:\Users\W E N\.workbuddy-ai\binaries\python\envs\default\Lib\site-packages")
from ctypes import wintypes

OUT = r"E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs"
PYENV = r"C:/Users/W E N/.workbuddy-ai/binaries/python/envs/default/Scripts/python.exe"
LNK = r"C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk"
TEST_DB = r"C:\Users\W E N\Desktop\WEN Sound Library Test\data\library.db"
AUDIO_DIR = r"C:\Windows\Media"

user32 = ctypes.windll.user32
gdi32 = ctypes.windll.gdi32
kernel32 = ctypes.windll.kernel32
WM_KEYDOWN, WM_KEYUP, WM_CHAR = 0x0100, 0x0101, 0x0102
PW_RENDERFULLCONTENT = 0x00000002
VK_TAB, VK_ENTER = 0x09, 0x0D


def main_hwnd():
    r = subprocess.run(["powershell", "-NoProfile", "-Command",
                        "(Get-Process -Name WENSoundLibrary.App -ErrorAction SilentlyContinue | "
                        "Where-Object { $_.MainWindowTitle -eq 'WEN Sound Library' }).MainWindowHandle"],
                       capture_output=True, text=True)
    s = r.stdout.strip()
    return int(s) if s.isdigit() else None


def find_dialog():
    res = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def ep(h, l):
        if user32.IsWindowVisible(h):
            b = ctypes.create_unicode_buffer(256)
            user32.GetWindowTextW(h, b, 256)
            if "添加音效库" in b.value:
                res.append((h, b.value))
        return True

    user32.EnumWindows(ep, 0)
    return res[0][0] if res else None


def rect(h):
    r = wintypes.RECT()
    user32.GetWindowRect(h, ctypes.byref(r))
    return r


def attach_focus(h):
    tid = user32.GetWindowThreadProcessId(h, None)
    st = kernel32.GetCurrentThreadId()
    if tid != st:
        user32.AttachThreadInput(st, tid, True)
    user32.SetFocus(h)
    return tid, st


def key(h, vk, n=1):
    for _ in range(n):
        user32.SendMessageW(h, WM_KEYDOWN, vk, 0)
        time.sleep(0.04)
        user32.SendMessageW(h, WM_KEYUP, vk, 0)
        time.sleep(0.12)


def text(h, s):
    for ch in s:
        user32.SendMessageW(h, WM_CHAR, ord(ch), 0)
        time.sleep(0.015)


def printwindow(h, path):
    r = rect(h)
    w, ht = r.right - r.left, r.bottom - r.top
    hdc = user32.GetDC(0)
    mdc = gdi32.CreateCompatibleDC(hdc)
    hbm = gdi32.CreateCompatibleBitmap(hdc, w, ht)
    gdi32.SelectObject(mdc, hbm)
    user32.PrintWindow(h, mdc, PW_RENDERFULLCONTENT)

    class BI(ctypes.Structure):
        _fields_ = [("biSize", wintypes.DWORD), ("biWidth", wintypes.LONG), ("biHeight", wintypes.LONG),
                    ("biPlanes", wintypes.WORD), ("biBitCount", wintypes.WORD), ("biCompression", wintypes.DWORD),
                    ("biSizeImage", wintypes.DWORD), ("biXPelsPerMeter", wintypes.LONG),
                    ("biYPelsPerMeter", wintypes.LONG), ("biClrUsed", wintypes.DWORD),
                    ("biClrImportant", wintypes.DWORD)]

    bi = BI()
    ctypes.memset(ctypes.byref(bi), 0, ctypes.sizeof(bi))
    bi.biSize = ctypes.sizeof(bi)
    bi.biWidth = w
    bi.biHeight = -ht
    bi.biPlanes = 1
    bi.biBitCount = 32
    buf = (ctypes.c_char * (w * 4 * ht))()
    gdi32.GetDIBits(mdc, hbm, 0, ht, buf, ctypes.byref(bi), 0)
    raw = os.path.join(OUT, "_raw.bin")
    with open(raw, "wb") as f:
        f.write(buf.raw)
    subprocess.run([PYENV, "-c",
                    "from PIL import Image;import sys;im=Image.frombytes('RGBA',(%d,%d),open(sys.argv[2],'rb').read()).convert('RGB');im.save(sys.argv[1])"
                    % (w, ht), path, raw], capture_output=True)
    gdi32.DeleteObject(hbm)
    gdi32.DeleteDC(mdc)
    user32.ReleaseDC(0, hdc)


def dbq(sql):
    r = subprocess.run(["C:/Users/W E N/.workbuddy-ai/binaries/python/versions/3.13.12/python.exe", "-c",
                        "import sqlite3;con=sqlite3.connect(%r,timeout=10);print([tuple(x) for x in con.execute(%r)]);con.close()"
                        % (TEST_DB, sql)], capture_output=True, text=True)
    s = r.stdout.strip().splitlines()
    return eval(s[-1]) if s else None


def diff_center(p1, p2):
    from PIL import Image, ImageChops
    a = Image.open(p1).convert("RGB")
    b = Image.open(p2).convert("RGB")
    d = ImageChops.difference(a, b)
    px = d.load()
    xs = ys = cnt = 0
    x0, y0, x1, y1 = 10 ** 9, 10 ** 9, -1, -1
    for y in range(d.size[1]):
        for x in range(d.size[0]):
            r, g, bl = px[x, y]
            if r + g + bl > 60:
                xs += x; ys += y; cnt += 1
                x0 = min(x0, x); y0 = min(y0, y); x1 = max(x1, x); y1 = max(y1, y)
    if not cnt:
        return None
    return ((x0, y0, x1, y1), (xs // cnt, ys // cnt), cnt)


print("=== launch ===")
os.startfile(LNK)
h = None
for i in range(30):
    time.sleep(1)
    h = main_hwnd()
    if h:
        break
assert h
print("hw =", h)
time.sleep(1.5)
tid, st = attach_focus(h)
prev = os.path.join(OUT, "c1-00-start.png")
printwindow(h, prev)

print("=== tab calibration ===")
ADD_FOCUS_REGION = (660, 840)  # ＋音效库 按钮焦点矩形 x 范围（682..816 实测）
add_tab = None
for n in range(1, 13):
    key(h, VK_TAB)
    time.sleep(0.3)
    cur = os.path.join(OUT, "c1-tab-%02d.png" % n)
    printwindow(h, cur)
    dc = diff_center(prev, cur)
    prev = cur
    if dc:
        (x0, y0, x1, y1), (cx, cy), cnt = dc
        print("tab-%02d bbox=(%d,%d,%d,%d) center=(%d,%d) px=%d" % (n, x0, y0, x1, y1, cx, cy, cnt))
        if 640 <= cx <= 850 and cy < 70 and add_tab is None and cnt > 80:
            add_tab = n
            print("   >>> ＋音效库 button focused at tab", n)
    else:
        print("tab-%02d no change" % n)

if add_tab is None:
    print("ADD BUTTON NOT FOUND BY CALIBRATION — abort")
    sys.exit(2)

print("=== redo from clean: tab to +音效库 and Enter ===")
# 重新从干净状态开始，避免当前已在按钮上
user32.SendMessageW(h, WM_KEYDOWN, 0x1B, 0)
user32.SendMessageW(h, WM_KEYUP, 0x1B, 0)
time.sleep(0.3)
user32.SetFocus(h)
time.sleep(0.3)
for _ in range(add_tab - 1):
    key(h, VK_TAB)
    time.sleep(0.25)
key(h, VK_TAB)
time.sleep(0.4)
printwindow(h, os.path.join(OUT, "c1-addbtn-focused.png"))
key(h, VK_ENTER)
time.sleep(1.8)
d = find_dialog()
print("dialog:", d)
assert d, "对话框未打开"
printwindow(h, os.path.join(OUT, "c1-dialog.png"))
dr = rect(d)
print("dialog rect:", (dr.left, dr.top, dr.right, dr.bottom))
# 对话框截图
printwindow(d, os.path.join(OUT, "c1-dialog-only.png"))

print("=== type path + Enter ===")
dtid, dst = attach_focus(d)
key(d, VK_TAB)  # 浏览… → RootPath 文本框
time.sleep(0.3)
text(d, AUDIO_DIR)
time.sleep(0.8)
printwindow(d, os.path.join(OUT, "c1-dialog-filled.png"))
key(d, VK_ENTER)
time.sleep(3.0)
print("dialog closed:", find_dialog() is None)
print("libraries:", dbq("SELECT id,name,root_path FROM libraries"))
print("files:", dbq("SELECT COUNT(*) FROM audio_files"))

print("=== wait scan ===")
for i in range(90):
    n = dbq("SELECT COUNT(*) FROM audio_files")
    if n and n[0][0] > 0:
        print("scan done, files =", n[0][0], "after", i + 1, "s")
        break
    time.sleep(1)
time.sleep(2)
h = main_hwnd() or h
printwindow(h, os.path.join(OUT, "c1-scanned.png"))
print("C1_DONE")
