# -*- coding: utf-8 -*-
"""枚举所有可见窗口 + 进程状态。"""
import ctypes, subprocess
from ctypes import wintypes

user32 = ctypes.windll.user32
rows = []


@ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
def ep(h, l):
    if user32.IsWindowVisible(h):
        b = ctypes.create_unicode_buffer(256)
        user32.GetWindowTextW(h, b, 256)
        c = ctypes.create_unicode_buffer(64)
        user32.GetClassNameW(h, c, 64)
        t = b.value.strip()
        if t:
            r = wintypes.RECT()
            user32.GetWindowRect(h, ctypes.byref(r))
            rows.append((h, t, c.value, (r.left, r.top, r.right, r.bottom)))
    return True


user32.EnumWindows(ep, 0)
print("=== visible windows (%d) ===" % len(rows))
for h, t, c, rc in rows:
    print("hwnd=%-10d %-40r class=%-20r rect=%s" % (h, t[:40], c[:20], rc))

print()
print(subprocess.run(["powershell", "-NoProfile", "-Command",
                      "Get-Process | Where-Object { $_.ProcessName -like '*WEN*' -or $_.MainWindowTitle -like '*Sound*' } | "
                      "Select-Object Id, ProcessName, MainWindowTitle | Format-Table -AutoSize | Out-String"],
                     capture_output=True, text=True).stdout)
