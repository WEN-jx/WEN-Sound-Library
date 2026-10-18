# -*- coding: utf-8 -*-
"""交互探针：验证点击/文本输入机制 + 定位“＋ 音效库”按钮。"""
import ctypes, os, subprocess, time
from ctypes import wintypes

OUT = r"E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs"
PS_SHOT = os.path.join(OUT, "screenshot.ps1")

user32 = ctypes.windll.user32
WM_KEYDOWN, WM_KEYUP, WM_CHAR = 0x0100, 0x0101, 0x0102
WM_MOUSEMOVE, WM_LBUTTONDOWN, WM_LBUTTONUP = 0x0200, 0x0201, 0x0202


def find_windows(t):
    res = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def ep(h, l):
        if user32.IsWindowVisible(h):
            b = ctypes.create_unicode_buffer(256)
            user32.GetWindowTextW(h, b, 256)
            if t.lower() in b.value.lower():
                res.append((h, b.value))
        return True

    user32.EnumWindows(ep, 0)
    return res


hw = [h for h, t in find_windows("WEN Sound Library") if t.strip() == "WEN Sound Library"][0]
r = wintypes.RECT()
user32.GetWindowRect(hw, ctypes.byref(r))
print("hwnd", hw, "rect", (r.left, r.top, r.right, r.bottom))


def click_rx(rx, ry):
    pt = wintypes.POINT(r.left + rx, r.top + ry)
    user32.ScreenToClient(hw, ctypes.byref(pt))
    lp = (pt.y << 16) | (pt.x & 0xFFFF)
    user32.SendMessageW(hw, WM_MOUSEMOVE, 0, lp)
    time.sleep(0.05)
    user32.SendMessageW(hw, WM_LBUTTONDOWN, 1, lp)
    time.sleep(0.06)
    user32.SendMessageW(hw, WM_LBUTTONUP, 0, lp)
    time.sleep(0.3)


def shot(name):
    subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", PS_SHOT,
                    os.path.join(OUT, name)], capture_output=True)
    print("shot", name, os.path.exists(os.path.join(OUT, name)))


# 1) 点击搜索框（x_rel ~380, y_rel 51），输入 test
print("A: click searchbox")
click_rx(380, 51)
shot("p1-searchbox-click.png")
for ch in "test":
    user32.SendMessageW(hw, WM_CHAR, ord(ch), 0)
    time.sleep(0.05)
shot("p2-searchbox-text.png")
# 清空（选中删除）：Ctrl+A 不可靠，连发 Backspace + 点 ✕
for _ in range(8):
    user32.SendMessageW(hw, WM_KEYDOWN, 0x08, 0)
    user32.SendMessageW(hw, WM_KEYUP, 0x08, 0)
    time.sleep(0.03)
time.sleep(0.4)
shot("p3-searchbox-cleared.png")

# 2) 逐点探测工具栏按钮（截图核对）
for i, rx in enumerate([640, 660, 672, 685, 700, 715, 730, 745, 760, 800, 900]):
    click_rx(rx, 51)
    shot("p4-toolbar-x%d.png" % rx)
    # Esc 关闭可能弹出的下拉
    user32.SendMessageW(hw, WM_KEYDOWN, 0x1B, 0)
    user32.SendMessageW(hw, WM_KEYUP, 0x1B, 0)
    time.sleep(0.2)

print("PROBE_DONE")
