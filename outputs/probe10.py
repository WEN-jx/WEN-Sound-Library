# -*- coding: utf-8 -*-
"""probe10：测试 WPF 失活窗口的鼠标消息恢复方案（不抢前台）。
A. WM_ACTIVATE(WA_ACTIVE) 后点击
B. WM_MOUSEACTIVATE + WM_ACTIVATE 后点击
C. SetActiveWindow 后点击
D. 兜底：Tab 键盘走查（截图验证焦点落点）
"""
import ctypes, os, subprocess, time
from ctypes import wintypes

OUT = r"E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs"
PYENV = r"C:/Users/W E N/.workbuddy-ai/binaries/python/envs/default/Scripts/python.exe"

user32 = ctypes.windll.user32
gdi32 = ctypes.windll.gdi32
kernel32 = ctypes.windll.kernel32
WM_MOUSEMOVE, WM_LBUTTONDOWN, WM_LBUTTONUP = 0x0200, 0x0201, 0x0202
WM_KEYDOWN, WM_KEYUP = 0x0100, 0x0101
WM_ACTIVATE, WM_MOUSEACTIVATE = 0x0006, 0x0021
WA_ACTIVE, MA_ACTIVATE = 1, 1
PW_RENDERFULLCONTENT = 0x00000002
HTCLIENT = 1


def app_pid():
    r = subprocess.run(["powershell", "-NoProfile", "-Command",
                        "(Get-Process -Name WENSoundLibrary.App -ErrorAction SilentlyContinue).Id"],
                       capture_output=True, text=True)
    s = r.stdout.strip()
    return int(s) if s.isdigit() else None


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


def detach(tid, st):
    if tid != st:
        user32.AttachThreadInput(st, tid, False)


def click_rx(h, rx, ry):
    r = rect(h)
    pt = wintypes.POINT(r.left + rx, r.top + ry)
    user32.ScreenToClient(h, ctypes.byref(pt))
    lp = (pt.y << 16) | (pt.x & 0xFFFF)
    user32.SendMessageW(h, WM_MOUSEMOVE, 0, lp)
    time.sleep(0.03)
    user32.SendMessageW(h, WM_LBUTTONDOWN, 1, lp)
    time.sleep(0.06)
    user32.SendMessageW(h, WM_LBUTTONUP, 0, lp)
    time.sleep(0.5)


def key_rx(h, vk):
    user32.SendMessageW(h, WM_KEYDOWN, vk, 0)
    time.sleep(0.03)
    user32.SendMessageW(h, WM_KEYUP, vk, 0)
    time.sleep(0.1)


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


LNK = r"C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk"

h = main_hwnd()
if not h:
    print("launching...")
    os.startfile(LNK)
    for i in range(30):
        time.sleep(1)
        h = main_hwnd()
        if h:
            break
assert h, "app not running"
print("hw =", h)
tid, st = attach_focus(h)

print("A: WM_ACTIVATE + click 710,51")
user32.SendMessageW(h, WM_ACTIVATE, WA_ACTIVE, 0)
time.sleep(0.2)
click_rx(h, 710, 51)
print("   dialog:", find_dialog())
printwindow(h, os.path.join(OUT, "d10-a-activate-click.png"))
if find_dialog():
    print("A WORKS")
    raise SystemExit(0)

print("B: WM_MOUSEACTIVATE + WM_ACTIVATE + click")
user32.SendMessageW(h, WM_MOUSEACTIVATE, h, (HTCLIENT << 16) | WM_LBUTTONDOWN)
time.sleep(0.15)
user32.SendMessageW(h, WM_ACTIVATE, WA_ACTIVE, 0)
time.sleep(0.15)
click_rx(h, 710, 51)
print("   dialog:", find_dialog())
printwindow(h, os.path.join(OUT, "d10-b-mouseactivate-click.png"))
if find_dialog():
    print("B WORKS")
    raise SystemExit(0)

print("C: SetActiveWindow + click")
user32.SetActiveWindow(h)
time.sleep(0.3)
click_rx(h, 710, 51)
print("   dialog:", find_dialog())
printwindow(h, os.path.join(OUT, "d10-c-setactive-click.png"))
if find_dialog():
    print("C WORKS")
    raise SystemExit(0)

print("D: Tab keyboard sweep")
user32.SendMessageW(h, WM_KEYDOWN, 0x09, 0)
time.sleep(0.2)
for n in range(1, 13):
    key_rx(h, 0x09)
    time.sleep(0.25)
    printwindow(h, os.path.join(OUT, "d10-tab-%02d.png" % n))
print("TAB_SWEEP_DONE")
