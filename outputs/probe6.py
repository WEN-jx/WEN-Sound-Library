# -*- coding: utf-8 -*-
"""查前台窗口与游戏进程 CPU 占用。"""
import ctypes, subprocess
from ctypes import wintypes

user32 = ctypes.windll.user32
fg = user32.GetForegroundWindow()
b = ctypes.create_unicode_buffer(256)
user32.GetWindowTextW(fg, b, 256)
pid = wintypes.DWORD()
user32.GetWindowThreadProcessId(fg, ctypes.byref(pid))
print("foreground:", fg, repr(b.value), "pid", pid.value)
r = subprocess.run(["powershell", "-NoProfile", "-Command",
                    "Get-Process -Id %d | Select-Object Id,ProcessName,CPU,WS | Format-List | Out-String" % pid.value],
                   capture_output=True, text=True)
print(r.stdout)
r = subprocess.run(["powershell", "-NoProfile", "-Command",
                    "Get-Process | Sort-Object CPU -Descending | Select-Object -First 6 Id,ProcessName,CPU | Format-Table -AutoSize | Out-String"],
                   capture_output=True, text=True)
print(r.stdout)
