# -*- coding: utf-8 -*-
"""逐点击诊断：点击工具栏各 x 位置后，枚举应用进程所有窗口 + 截图 + 存活检查。
目的：1) 定位“＋ 音效库”按钮坐标；2) 判定应用死亡是否由点击引起。"""
import ctypes, os, subprocess, time
from ctypes import wintypes

OUT = r"E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs"
PS_SHOT = os.path.join(OUT, "screenshot.ps1")
LNK = r"C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk"

user32 = ctypes.windll.user32
kernel32 = ctypes.windll.kernel32
WM_MOUSEMOVE, WM_LBUTTONDOWN, WM_LBUTTONUP = 0x0200, 0x0201, 0x0202

PROC_QUERY = 0x0400
STILL_ACTIVE = 259


def app_pids():
    r = subprocess.run(["powershell", "-NoProfile", "-Command",
                        "(Get-Process -Name WENSoundLibrary.App -ErrorAction SilentlyContinue).Id -join ','"],
                       capture_output=True, text=True)
    s = r.stdout.strip()
    return [int(x) for x in s.split(",") if x.strip()] if s else []


def enum_proc_windows(pid):
    res = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def ep(h, l):
        wpid = wintypes.DWORD()
        user32.GetWindowThreadProcessId(h, ctypes.byref(wpid))
        if wpid.value == pid:
            b = ctypes.create_unicode_buffer(256)
            user32.GetWindowTextW(h, b, 256)
            c = ctypes.create_unicode_buffer(64)
            user32.GetClassNameW(h, c, 64)
            vis = user32.IsWindowVisible(h)
            r = wintypes.RECT()
            user32.GetWindowRect(h, ctypes.byref(r))
            res.append((h, b.value, c.value, bool(vis), (r.left, r.top, r.right, r.bottom)))
        return True

    user32.EnumWindows(ep, 0)
    return res


def main_hwnd():
    for h, t, c, v, rc in enum_proc_windows(-1) if False else []:
        pass
    r = subprocess.run(["powershell", "-NoProfile", "-Command",
                        "(Get-Process -Name WENSoundLibrary.App -ErrorAction SilentlyContinue | "
                        "Where-Object { $_.MainWindowTitle -eq 'WEN Sound Library' }).MainWindowHandle"],
                       capture_output=True, text=True)
    s = r.stdout.strip()
    return int(s) if s.isdigit() else None


def rect(hwnd):
    r = wintypes.RECT()
    user32.GetWindowRect(hwnd, ctypes.byref(r))
    return r


def click_rx(hwnd, rx, ry):
    r = rect(hwnd)
    pt = wintypes.POINT(r.left + rx, r.top + ry)
    user32.ScreenToClient(hwnd, ctypes.byref(pt))
    lp = (pt.y << 16) | (pt.x & 0xFFFF)
    user32.SendMessageW(hwnd, WM_MOUSEMOVE, 0, lp)
    time.sleep(0.04)
    user32.SendMessageW(hwnd, WM_LBUTTONDOWN, 1, lp)
    time.sleep(0.06)
    user32.SendMessageW(hwnd, WM_LBUTTONUP, 0, lp)
    time.sleep(0.35)


def shot(name):
    subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", PS_SHOT,
                    os.path.join(OUT, name)], capture_output=True)


print("=== launch ===")
os.startfile(LNK)
hw = None
for i in range(30):
    time.sleep(1)
    hw = main_hwnd()
    pids = app_pids()
    if hw:
        break
assert hw, "主窗口未找到"
pid = app_pids()[0]
print("hw =", hw, "pid =", pid)
r = rect(hw)
print("rect =", (r.left, r.top, r.right, r.bottom))
time.sleep(1.5)
shot("d1-initial.png")

print("=== click probes ===")
for rx in [660, 672, 685, 700, 715, 730, 745, 760, 800, 850, 900, 1045, 1115]:
    if not app_pids():
        print("!! app DEAD after previous click, last rx =", rx)
        break
    click_rx(hw, rx, 51)
    time.sleep(0.5)
    pids = app_pids()
    ws = enum_proc_windows(pid) if pids else []
    vis = [(t, c, rc) for h, t, c, v, rc in ws if v and t]
    print("rx=%-5d alive=%s windows=%s" % (rx, bool(pids), vis[:4]))
    shot("d-toolbar-x%03d.png" % rx)

print()
print("=== nav header probes ===")
for ry in (98, 110, 86):
    for rx in (130, 149, 170, 190):
        if not app_pids():
            print("!! app DEAD, last =", rx, ry)
            raise SystemExit(1)
        click_rx(hw, rx, ry)
        time.sleep(0.5)
        pids = app_pids()
        ws = enum_proc_windows(pid) if pids else []
        vis = [(t, c, rc) for h, t, c, v, rc in ws if v and t]
        print("nx=%-4d ny=%-4d alive=%s windows=%s" % (rx, ry, bool(pids), vis[:4]))
        shot("d-nav-x%03d-y%03d.png" % (rx, ry))

print("DIAG_DONE")
