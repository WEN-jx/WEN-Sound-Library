#!/usr/bin/env python3
r"""跨安装上下文升级取证 v2：winreg 结构核对 + msi.dll 上下文探测（只读）。

1. 注册表结构核对：per-machine 参照物（VC++ 2022）与 WSL 1.0.0 在
   HKLM\UserData\S-1-5-18 与 HKLM\UserData\<userSid> 下的登记情况。
2. MsiEnumRelatedProductsEx（machine vs user 上下文）与
   MsiGetProductInfoEx（machine vs user 上下文）只读探测 UpgradeCode 相关产品。
"""
import ctypes
import sys
import winreg

HKLM = winreg.HKEY_LOCAL_MACHINE
HKCU = winreg.HKEY_CURRENT_USER
USER_SID = "S-1-5-21-2639584568-3529496401-3291523829-1034"
UD = r"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData"
WSL_MANGLED = "3F4E84A62E258514DB1EAAF4596B6267"
VCPP_MANGLED = "0FC2A1394042AE54285F437553EAA609"
UPGRADE_CODE = "80e407c2-d0af-48ae-b0e7-d38e69b819af"
WSL_PRODUCT = "{6A48E4F3-52E2-4158-BDE1-AA4F95B62676}"

OUT = r"E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\msi-context-probe.txt"
lines = []


def key_exists(hive, path):
    try:
        winreg.OpenKey(hive, path)
        return "EXISTS"
    except FileNotFoundError:
        return "absent"
    except OSError as e:
        return f"error:{e.winerror}"


def dump_tree(hive, path, max_depth=3, prefix=""):
    try:
        k = winreg.OpenKey(hive, path)
    except OSError:
        return
    i = 0
    while True:
        try:
            name = winreg.EnumKey(k, i)
        except OSError:
            break
        lines.append(f"{prefix}{name}")
        if max_depth > 1:
            dump_tree(hive, f"{path}\\{name}", max_depth - 1, prefix + "  ")
        i += 1
    winreg.CloseKey(k)


def dump_values(hive, path):
    try:
        k = winreg.OpenKey(hive, path)
    except OSError as e:
        lines.append(f"  <open failed {e.winerror}>")
        return
    i = 0
    while True:
        try:
            name, val, _ = winreg.EnumValue(k, i)
        except OSError:
            break
        lines.append(f"  {name} = {val}")
        i += 1
    winreg.CloseKey(k)


# ---------- 1. registry structure ----------
lines.append("=== 1. UserData registration structure ===")
lines.append(f"WSL 1.0.0 mangled key: {WSL_MANGLED}")
for sid_label, sid in [("S-1-5-18", "S-1-5-18"), ("userSid", USER_SID)]:
    lines.append(
        f"  HKLM UserData {sid_label}: {key_exists(HKLM, f'{UD}\\{sid}\\Products\\{WSL_MANGLED}')}"
    )
lines.append(f"  HKCU UserData userSid: {key_exists(HKCU, f'SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Installer\\UserData\\{USER_SID}\\Products\\{WSL_MANGLED}')}")
lines.append(f"VC++ 2022 (per-machine ref) mangled: {VCPP_MANGLED}")
for sid_label, sid in [("S-1-5-18", "S-1-5-18"), ("userSid", USER_SID)]:
    lines.append(
        f"  HKLM UserData {sid_label}: {key_exists(HKLM, f'{UD}\\{sid}\\Products\\{VCPP_MANGLED}')}"
    )
lines.append("")
lines.append("WSL 1.0.0 registration tree under HKLM\\UserData\\userSid\\Products\\mangled:")
dump_tree(HKLM, f"{UD}\\{USER_SID}\\Products\\{WSL_MANGLED}", max_depth=3, prefix="  ")
lines.append("InstallProperties values:")
dump_values(HKLM, f"{UD}\\{USER_SID}\\Products\\{WSL_MANGLED}\\InstallProperties")
lines.append("")
lines.append("VC++ 2022 registration tree under HKLM\\UserData\\S-1-5-18\\Products\\mangled:")
dump_tree(HKLM, f"{UD}\\S-1-5-18\\Products\\{VCPP_MANGLED}", max_depth=3, prefix="  ")
lines.append("VC++ InstallProperties values:")
dump_values(HKLM, f"{UD}\\S-1-5-18\\Products\\{VCPP_MANGLED}\\InstallProperties")

# ---------- 2. MSI API context probes ----------
lines.append("")
lines.append("=== 2. MSI API cross-context probe (read-only) ===")
MSI = ctypes.windll.msi
ERROR_SUCCESS = 0

try:
    enum_ex = MSI.MsiEnumRelatedProductsExW
except AttributeError:
    try:
        enum_ex = MSI.MsiEnumRelatedProductsEx
    except AttributeError:
        enum_ex = None
        lines.append("MsiEnumRelatedProductsEx: NOT AVAILABLE in msi.dll")


def probe_enum_ex(upgrade, sid, context, label):
    if enum_ex is None:
        return
    buf = ctypes.create_unicode_buffer(64)
    lines.append(f"--- {label} ---")
    i = 0
    while i < 20:
        rc = enum_ex(
            ctypes.c_wchar_p(upgrade),
            ctypes.c_wchar_p(None),
            ctypes.c_uint(0),
            ctypes.c_wchar_p(sid),
            ctypes.c_uint(context),
            ctypes.c_uint(i),
            buf,
        )
        if rc == ERROR_SUCCESS:
            lines.append(f"  FOUND: {buf.value}")
            i += 1
        else:
            lines.append(f"  stop rc={rc} (259=no more items)")
            break


if enum_ex is not None:
    probe_enum_ex(UPGRADE_CODE, None, 4, "MACHINE context (dwContext=4)")
    probe_enum_ex(UPGRADE_CODE, USER_SID, 3, "USER context (dwContext=3)")

# MsiGetProductInfoEx: check product visibility per context
try:
    get_info_ex = MSI.MsiGetProductInfoExW
except AttributeError:
    get_info_ex = None

if get_info_ex is not None:
    lines.append("--- MsiGetProductInfoEx WSL product per context ---")
    for ctx, sid, label in [(4, None, "MACHINE"), (3, USER_SID, "USER")]:
        buf = ctypes.create_unicode_buffer(256)
        rc = get_info_ex(
            ctypes.c_wchar_p(WSL_PRODUCT),
            ctypes.c_wchar_p(sid),
            ctypes.c_uint(ctx),
            ctypes.c_wchar_p("PackageName"),
            buf,
        )
        lines.append(f"  {label}: rc={rc} value={buf.value if rc == ERROR_SUCCESS else '<n/a>'}")
else:
    lines.append("MsiGetProductInfoExW: NOT AVAILABLE")

with open(OUT, "w", encoding="utf-8") as f:
    f.write("\n".join(lines) + "\n")
print("\n".join(lines))
