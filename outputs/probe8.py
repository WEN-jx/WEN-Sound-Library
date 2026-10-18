# -*- coding: utf-8 -*-
"""probe8：非干扰输入路径验证。
- AttachThreadInput + SetFocus：内部聚焦（不改变前台窗口）
- PrintWindow(PW_RENDERFULLCONTENT)：离屏截取被遮挡窗口
- 验证合成鼠标点击是否在内部聚焦后恢复响应
"""
import ctypes, os, subprocess, time
from ctypes import wintypes

OUT = r"E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs"
PS_SHOT = os.path.join(OUT, "screenshot.ps1")
LNK = r"C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk"
PYENV = r"C:/Users/W E N/.workbuddy-ai/binaries/python/envs/default/Scripts/python.exe"

user32 = ctypes.windll.user32
gdi32 = ctypes.windll.gdi32
kernel32 = ctypes.windll.kernel32
WM_MOUSEMOVE, WM_LBUTTONDOWN, WM_LBUTTONUP = 0x0200, 0x0201, 0x0202
WM_KEYDOWN, WM_KEYUP = 0x0100, 0x0101
PW_CLIENTONLY = 0x00000001
PW_RENDERFULLCONTENT = 0x00000002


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


def rect(h):
    r = wintypes.RECT()
    user32.GetWindowRect(h, ctypes.byref(r))
    return r


def focus_window(h):
    tid = user32.GetWindowThreadProcessId(h, None)
    self_tid = kernel32.GetCurrentThreadId()
    if tid != self_tid:
        user32.AttachThreadInput(self_tid, tid, True)
    user32.SetFocus(h)
    if tid != self_tid:
        user32.AttachThreadInput(self_tid, tid, False)
    fg = user32.GetForegroundWindow()
    return tid, fg


def click_rx(h, rx, ry):
    r = rect(h)
    pt = wintypes.POINT(r.left + rx, r.top + ry)
    user32.ScreenToClient(h, ctypes.byref(pt))
    lp = (pt.y << 16) | (pt.x & 0xFFFF)
    user32.SendMessageW(h, WM_MOUSEMOVE, 0, lp)
    time.sleep(0.03)
    user32.SendMessageW(h, WM_LBUTTONDOWN, 1, lp)
    time.sleep(0.05)
    user32.SendMessageW(h, WM_LBUTTONUP, 0, lp)
    time.sleep(0.4)


def key_rx(h, vk):
    user32.SendMessageW(h, WM_KEYDOWN, vk, 0)
    time.sleep(0.03)
    user32.SendMessageW(h, WM_KEYUP, vk, 0)
    time.sleep(0.1)


def printwindow(h, path):
    r = rect(h)
    w, ht = r.right - r.left, r.bottom - r.top
    hdc_screen = user32.GetDC(0)
    hdc_mem = gdi32.CreateCompatibleDC(hdc_screen)
    hbm = gdi32.CreateCompatibleBitmap(hdc_screen, w, ht)
    gdi32.SelectObject(hdc_mem, hbm)
    ok = user32.PrintWindow(h, hdc_mem, PW_RENDERFULLCONTENT)
    if not ok:
        ok = user32.PrintWindow(h, hdc_mem, 0)
    print("  PrintWindow ok =", bool(ok), "size", w, "x", ht)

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
    bi.biCompression = 0
    stride = w * 4
    buf = (ctypes.c_char * (stride * ht))()
    got = gdi32.GetDIBits(hdc_mem, hbm, 0, ht, buf, ctypes.byref(bi), 0)
    print("  GetDIBits rows =", got)

    code = ("from PIL import Image;import sys;"
            "im=Image.frombytes('RGBA',(%d,%d),open(sys.argv[2],'rb').read()).convert('RGB');"
            "im.save(sys.argv[1])" % (w, ht))
    raw = os.path.join(OUT, "_raw.bin")
    with open(raw, "wb") as f:
        f.write(buf.raw)
    r2 = subprocess.run([PYENV, "-c", code, path, raw], capture_output=True, text=True)
    if r2.returncode != 0:
        print("  PIL convert fail:", r2.stderr[:200])
    gdi32.DeleteObject(hbm)
    gdi32.DeleteDC(hdc_mem)
    user32.ReleaseDC(0, hdc_screen)
    print("  saved", path, os.path.exists(path))


print("=== launch ===")
os.startfile(LNK)
h = None
for i in range(30):
    time.sleep(1)
    h = main_hwnd()
    if h:
        break
assert h, "no window"
pid = app_pid()
print("hw =", h, "pid =", pid, "rect =", rect(h))
time.sleep(1.5)
printwindow(h, os.path.join(OUT, "d8-01-initial.png"))

print("=== attach+focus ===")
tid, fg = focus_window(h)
print("attached tid =", tid, "foreground stays =", fg, "unchanged:", fg != h)

print("=== click probes with internal focus ===")
for rx in (672, 685, 700, 715, 730):
    click_rx(h, rx, 51)
    time.sleep(0.6)
    r = subprocess.run(["powershell", "-NoProfile", "-Command",
                        "@(Get-Process -Name WENSoundLibrary.App -ErrorAction SilentlyContinue | "
                        "ForEach-Object { $_.MainWindowTitle }) -join '|'"],
                       capture_output=True, text=True)
    print("rx=%-4d titles=%s" % (rx, r.stdout.strip()))
    printwindow(h, os.path.join(OUT, "d8-toolbar-x%03d.png" % rx))

print("=== keyboard probe: '/' ===")
key_rx(h, 0xBF)
printwindow(h, os.path.join(OUT, "d8-02-slash.png"))
print("D8_DONE")
