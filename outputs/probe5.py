# -*- coding: utf-8 -*-
"""查 no_active_wnd 属主 + 崩溃转储 + 事件日志。"""
import ctypes, os, subprocess
from ctypes import wintypes

user32 = ctypes.windll.user32
pid = wintypes.DWORD()
user32.GetWindowThreadProcessId(198426, ctypes.byref(pid))
print("no_active_wnd pid =", pid.value)
r = subprocess.run(["powershell", "-NoProfile", "-Command",
                    "Get-Process -Id %d | Select-Object Id,ProcessName,Path,StartTime | Format-List | Out-String" % pid.value],
                   capture_output=True, text=True)
print(r.stdout, r.stderr)

print("=== CrashDumps ===")
cd = os.path.join(os.environ["LOCALAPPDATA"], "CrashDumps")
if os.path.isdir(cd):
    for f in sorted(os.listdir(cd))[-10:]:
        print(" ", f, os.path.getsize(os.path.join(cd, f)))
else:
    print("  (none)")

print("=== WER ReportQueue/Archive (app) ===")
for base in ("ReportQueue", "ReportArchive"):
    p = os.path.join(os.environ["LOCALAPPDATA"], "Microsoft", "Windows", "WER", base)
    if os.path.isdir(p):
        hits = [f for f in os.listdir(p) if "WEN" in f.upper()]
        print(" ", base, hits[-8:] if hits else "(no WEN entries)")

print("=== Event log: app errors last 30 min ===")
r = subprocess.run(["powershell", "-NoProfile", "-Command",
                    "Get-WinEvent -FilterHashtable @{LogName='Application'; StartTime=(Get-Date).AddMinutes(-90)} -ErrorAction SilentlyContinue | "
                    "Where-Object { $_.Message -like '*WEN*' -or $_.Level -le 2 } | "
                    "Select-Object -First 8 TimeCreated, Id, ProviderName, @{n='Msg';e={$_.Message.Substring(0,[Math]::Min(200,$_.Message.Length))}} | Format-List | Out-String"],
                   capture_output=True, text=True)
print(r.stdout[:3000], r.stderr[:500])
