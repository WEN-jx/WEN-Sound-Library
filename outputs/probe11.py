# -*- coding: utf-8 -*-
"""probe11：一次性连续测试两条打开对话框的路径。
A. WM_NCHITTEST(HTCLIENT) 前置 + 鼠标点击
B. SetFocus + Tab×3 + Enter（键盘）
然后若成功即输入目录完成添加。"""
import ctypes, os, subprocess, time
from ctypes import wintypes

OUT = r"E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs"
PYENV = r"C:/Users/W E N/.workbuddy-ai/binaries/python/envs/default/Scripts/python.exe"
LNK = r"C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk"
TEST_DB = r"C:\Users\W E N\Desktop\WEN Sound Library Test\data\library.db"

user32 = ctypes.windll.user32
gdi32 = ctypes.windll.gdi32
kernel32 = ctypes.windll.kernel32
WM_MOUSEMOVE, WM_LBUTTONDOWN, WM_LBUTTONUP = 0x0200, 0x0201, 0x0202
WM_RBUTTONDOWN, WM_RBUTTONUP = 0x0204, 0x0205
WM_KEYDOWN, WM_KEYUP, WM_CHAR = 0x0100, 0x0101, 0x0102
WM_NCHITTEST = 0x0084
HTCLIENT = 1
PW_RENDERFULLCONTENT = 0x00000002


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


def mouse(h, rx, ry, right=False, dbl=False):
    r = rect(h)
    pt = wintypes.POINT(r.left + rx, r.top + ry)
    user32.ScreenToClient(h, ctypes.byref(pt))
    lp = (pt.y << 16) | (pt.x & 0xFFFF)
    wpl = (pt.y << 16) | (pt.x & 0xFFFF)
    # NCHITTEST 前置（屏幕坐标）
    sp = wintypes.POINT(r.left + rx, r.top + ry)
    spl = (sp.y << 16) | (sp.x & 0xFFFF)
    user32.SendMessageW(h, WM_NCHITTEST, 0, spl)
    time.sleep(0.02)
    if dbl:
        for _ in range(2):
            user32.SendMessageW(h, WM_LBUTTONDOWN, 1, lp)
            time.sleep(0.03)
            user32.SendMessageW(h, WM_LBUTTONUP, 0, lp)
            time.sleep(0.04)
        return
    if right:
        user32.SendMessageW(h, WM_RBUTTONDOWN, 0x0002, lp)
        time.sleep(0.05)
        user32.SendMessageW(h, WM_RBUTTONUP, 0, lp)
    else:
        user32.SendMessageW(h, WM_LBUTTONDOWN, 1, lp)
        time.sleep(0.05)
        user32.SendMessageW(h, WM_LBUTTONUP, 0, lp)
    time.sleep(0.4)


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
printwindow(h, os.path.join(OUT, "d11-01-start.png"))

print("=== A: NCHITTEST + click 710,51 ===")
mouse(h, 710, 51)
d = find_dialog()
print("dialog after NCHITTEST-click:", d)
printwindow(h, os.path.join(OUT, "d11-02-nchit.png"))
if d:
    print("A WORKS — mouse path OK")
    raise SystemExit(0)

print("=== B: Tab×3 + Enter ===")
key(h, 0x09, 3)
time.sleep(0.4)
printwindow(h, os.path.join(OUT, "d11-03-tab3.png"))
key(h, 0x0D)
time.sleep(1.5)
d = find_dialog()
print("dialog after Tab3+Enter:", d)
printwindow(h, os.path.join(OUT, "d11-04-tab3-enter.png"))
print("D11_DONE dialog:", d)
