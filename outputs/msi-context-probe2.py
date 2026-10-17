#!/usr/bin/env python3
r"""注册表结构复核 + MsiGetProductInfoEx 修复版上下文探测（只读，无 msilib 依赖）。"""
import ctypes
import winreg

HKLM = winreg.HKEY_LOCAL_MACHINE
HKCU = winreg.HKEY_CURRENT_USER
USER_SID = "S-1-5-21-2639584568-3529496401-3291523829-1034"
UD = r"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData"
OUT = r"E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\msi-context-probe2.txt"
lines = []


def key_exists(hive, path):
    try:
        winreg.OpenKey(hive, path)
        return "EXISTS"
    except FileNotFoundError:
        return "absent"
    except OSError as e:
        return f"error:{e.winerror}"


refs = {
    "WSL 1.0.0 {6A48E4F3...}": "3F4E84A62E258514DB1EAAF4596B6267",
    "WD_BLACK AN1500 (user MSI install)": "6BE41BAF3258CF44C36D6427EAF19F0C",
    "Steinberg SKI (user driver install)": "E0A62B403BD3A64C9BAC430CD6DC2F3A",
    "VC++ 2022 X64 Min (VS/Package Cache)": "0FC2A1394042AE54285F437553EAA609",
}
lines.append("=== registration location: S-1-5-18 vs userSid (HKLM UserData) ===")
for label, m in refs.items():
    s18 = key_exists(HKLM, f"{UD}\\S-1-5-18\\Products\\{m}")
    usid = key_exists(HKLM, f"{UD}\\{USER_SID}\\Products\\{m}")
    hkcu = key_exists(HKCU, f"SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Installer\\UserData\\{USER_SID}\\Products\\{m}")
    lines.append(f"{label}:")
    lines.append(f"  HKLM\\UserData\\S-1-5-18 : {s18}")
    lines.append(f"  HKLM\\UserData\\userSid  : {usid}")
    lines.append(f"  HKCU\\UserData\\userSid  : {hkcu}")
lines.append("")

lines.append("=== MsiGetProductInfoEx fixed probe (WSL product {6A48E4F3-...}) ===")
MSI = ctypes.windll.msi
try:
    f = MSI.MsiGetProductInfoExW
except AttributeError:
    f = MSI.MsiGetProductInfoEx

WSL = "{6A48E4F3-52E2-4158-BDE1-AA4F95B62676}"
for ctx, sid, label in [(4, None, "MACHINE(4)"), (3, USER_SID, "USER(3)")]:
    for prop in ("PackageName", "AssignmentType", "InstanceType", "Version", "ProductName", "LocalPackage"):
        buf = ctypes.create_unicode_buffer(512)
        size = ctypes.c_uint(512)
        rc = f(
            ctypes.c_wchar_p(WSL),
            ctypes.c_wchar_p(sid),
            ctypes.c_uint(ctx),
            ctypes.c_wchar_p(prop),
            buf,
            ctypes.byref(size),
        )
        val = buf.value if rc == 0 else "<none>"
        lines.append(f"  {label} {prop}: rc={rc} value={val}")

with open(OUT, "w", encoding="utf-8") as fh:
    fh.write("\n".join(lines) + "\n")
print("\n".join(lines))
