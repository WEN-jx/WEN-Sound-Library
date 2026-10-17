# Last registration path check: Classes\Installer\Products (per-machine vs per-user registration)
import winreg

def reg_exists(hive, path):
    try:
        k = winreg.OpenKey(hive, path)
        winreg.CloseKey(k)
        return True
    except FileNotFoundError:
        return False
    except OSError:
        return None

def reg_values(hive, path, names):
    out = {}
    try:
        k = winreg.OpenKey(hive, path)
        for n in names:
            try:
                v, _ = winreg.QueryValueEx(k, n)
                out[n] = v
            except FileNotFoundError:
                pass
        winreg.CloseKey(k)
    except OSError:
        pass
    return out

lines = []
MANG = "3F4E84A62E258514DB1EAAF4596B6267"

lines.append("=== HKLM\\SOFTWARE\\Classes\\Installer\\Products\\%s (per-machine product registration) ===" % MANG)
if reg_exists(winreg.HKEY_LOCAL_MACHINE, r"SOFTWARE\Classes\Installer\Products\%s" % MANG):
    vals = reg_values(winreg.HKEY_LOCAL_MACHINE, r"SOFTWARE\Classes\Installer\Products\%s" % MANG, ["ProductName", "PackageName", "Clients"])
    lines.append("  EXISTS : %s" % vals)
else:
    lines.append("  absent")

lines.append("")
lines.append("=== HKCU\\SOFTWARE\\Classes\\Installer\\Products\\%s (per-user product registration) ===" % MANG)
if reg_exists(winreg.HKEY_CURRENT_USER, r"SOFTWARE\Classes\Installer\Products\%s" % MANG):
    vals = reg_values(winreg.HKEY_CURRENT_USER, r"SOFTWARE\Classes\Installer\Products\%s" % MANG, ["ProductName", "PackageName"])
    lines.append("  EXISTS : %s" % vals)
    try:
        k = winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"SOFTWARE\Classes\Installer\Products\%s" % MANG)
        i = 0
        while True:
            try:
                sub = winreg.EnumKey(k, i)
                lines.append("    subkey: %s" % sub)
                i += 1
            except OSError:
                break
        winreg.CloseKey(k)
    except OSError:
        pass
else:
    lines.append("  absent")

lines.append("")
lines.append("=== HKCU\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Installer\\UserData\\* ===")
try:
    k = winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData")
    i = 0
    n = 0
    while True:
        try:
            sub = winreg.EnumKey(k, i)
            lines.append("  %s" % sub)
            n += 1
            i += 1
        except OSError:
            break
    winreg.CloseKey(k)
    if n == 0:
        lines.append("  (empty)")
except FileNotFoundError:
    lines.append("  (absent)")

lines.append("")
lines.append("=== reference: VC++ 2022 X64 Min mangled 0FC2A1394042AE54285F437553EAA609 in HKLM Classes ===")
if reg_exists(winreg.HKEY_LOCAL_MACHINE, r"SOFTWARE\Classes\Installer\Products\0FC2A1394042AE54285F437553EAA609"):
    lines.append("  EXISTS (per-machine reference product registered in HKLM Classes)")
else:
    lines.append("  absent (info)")

with open(r"E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\classes-installer-check.txt", "w", encoding="utf-8") as f:
    f.write("\n".join(lines))
print("\n".join(lines))
