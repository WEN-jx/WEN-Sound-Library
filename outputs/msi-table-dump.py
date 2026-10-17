#!/usr/bin/env python3
r"""MSI 表提取 + 注册表结构复核 + 修复版上下文探测（全部只读）。

A. 注册表复核（使用经验证的 mangled key 算法：G1-G3 字节反转 + 全体字节 nibble 交换）：
   - WSL 1.0.0 在 HKLM/HKCU Classes\Installer\Products 下的登记
   - 参照物（WD_BLACK AN1500 / Steinberg SKI，均为用户提权安装的 per-machine 产品）
     在 HKLM\UserData\S-1-5-18 与 HKLM\UserData\<userSid> 下的登记位置
B. MsiGetProductInfoEx 修复版探测（带 pcchValueBuf），machine vs user 上下文
C. msilib 提取 1.0.0 / 1.0.2 实际 MSI 表：
   Property / Upgrade / Directory / Shortcut / Component / File(WEN) / Feature /
   FeatureComponents / Media + SummaryInformation
"""
import ctypes
import sys
import winreg

import msilib

HKLM = winreg.HKEY_LOCAL_MACHINE
HKCU = winreg.HKEY_CURRENT_USER
USER_SID = "S-1-5-21-2639584568-3529496401-3291523829-1034"
UD = r"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData"
CLASSES = r"SOFTWARE\Classes\Installer\Products"
OUT = r"E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\msi-table-dump.txt"
lines = []


def key_exists(hive, path):
    try:
        winreg.OpenKey(hive, path)
        return "EXISTS"
    except FileNotFoundError:
        return "absent"
    except OSError as e:
        return f"error:{e.winerror}"


# ---------------- A. registration re-check ----------------
lines.append("=== A. Registration re-check (correct mangled keys) ===")
wsl_m = "3F4E84A62E258514DB1EAAF4596B6267"
lines.append(f"WSL 1.0.0 ({wsl_m}):")
lines.append(f"  HKLM Classes\\Installer\\Products : {key_exists(HKLM, f'{CLASSES}\\{wsl_m}')}")
lines.append(f"  HKCU Classes\\Installer\\Products : {key_exists(HKCU, f'SOFTWARE\\Classes\\Installer\\Products\\{wsl_m}')}")
lines.append(f"  HKLM UserData S-1-5-18           : {key_exists(HKLM, f'{UD}\\S-1-5-18\\Products\\{wsl_m}')}")
lines.append(f"  HKLM UserData userSid            : {key_exists(HKLM, f'{UD}\\{USER_SID}\\Products\\{wsl_m}')}")

# WD_BLACK AN1500 {AF1BE4B6-5823-44FC-8C6D-462DEA1F9FC0} -> mangled
wd_m = "6BE41BAF3258CF44C36D6427EAF19F0C"
lines.append(f"WD_BLACK AN1500 ({wd_m}) [user-installed per-machine ref]:")
lines.append(f"  HKLM UserData S-1-5-18 : {key_exists(HKLM, f'{UD}\\S-1-5-18\\Products\\{wd_m}')}")
lines.append(f"  HKLM UserData userSid  : {key_exists(HKLM, f'{UD}\\{USER_SID}\\Products\\{wd_m}')}")

# Steinberg SKI {04B26A0E-3DB3-4C6A-B9AC-34C06DCDF2A3} -> mangled
st_m = "E0A62B403BD3A64C9BAC430CD6DC2F3A"
lines.append(f"Steinberg SKI ({st_m}) [user-installed per-machine ref]:")
lines.append(f"  HKLM UserData S-1-5-18 : {key_exists(HKLM, f'{UD}\\S-1-5-18\\Products\\{st_m}')}")
lines.append(f"  HKLM UserData userSid  : {key_exists(HKLM, f'{UD}\\{USER_SID}\\Products\\{st_m}')}")
lines.append("")

# ---------------- B. fixed MsiGetProductInfoEx ----------------
lines.append("=== B. MsiGetProductInfoEx fixed probe (product {6A48E4F3-...}) ===")
MSI = ctypes.windll.msi
try:
    get_info_ex = MSI.MsiGetProductInfoExW
except AttributeError:
    get_info_ex = MSI.MsiGetProductInfoEx

WSL_PRODUCT = "{6A48E4F3-52E2-4158-BDE1-AA4F95B62676}"
for ctx, sid, label in [(4, None, "MACHINE"), (3, USER_SID, "USER")]:
    for prop in ("PackageName", "AssignmentType", "InstanceType", "Version", "ProductName"):
        buf = ctypes.create_unicode_buffer(512)
        size = ctypes.c_uint(512)
        rc = get_info_ex(
            ctypes.c_wchar_p(WSL_PRODUCT),
            ctypes.c_wchar_p(sid),
            ctypes.c_uint(ctx),
            ctypes.c_wchar_p(prop),
            buf,
            ctypes.byref(size),
        )
        val = buf.value if rc == 0 else f"<rc={rc}>"
        lines.append(f"  {label} {prop}: rc={rc} value={val}")
lines.append("")

# ---------------- C. MSI table dumps ----------------
def dump_msi(path, label):
    lines.append(f"=== C. MSI tables: {label} ({path}) ===")
    try:
        db = msilib.OpenDatabase(path, msilib.MSIDBOPEN_READONLY)
    except Exception as e:
        lines.append(f"  OPEN FAILED: {e}")
        return
    try:
        si = db.GetSummaryInformation(0)
        for pid, name in [(2, "Title"), (3, "Subject"), (4, "Author"), (5, "Keywords"),
                          (6, "Comments"), (7, "Template"), (8, "LastSavedBy"), (9, "RevisionNumber")]:
            try:
                lines.append(f"  SI {name}: {si.GetProperty(pid)}")
            except Exception:
                pass
    except Exception as e:
        lines.append(f"  SI FAILED: {e}")

    def q(sql, label, filt=None):
        lines.append(f"  -- {label}")
        try:
            view = db.OpenView(sql)
            view.Execute(None)
            rec = view.Fetch()
            n = 0
            while rec:
                nf = rec.FieldCount
                vals = []
                for i in range(1, nf + 1):
                    try:
                        v = rec.GetString(i)
                    except Exception:
                        try:
                            v = str(rec.GetInteger(i))
                        except Exception:
                            v = "?"
                    vals.append(v)
                row = " | ".join(vals)
                if filt is None or filt(vals):
                    lines.append(f"    {row}")
                rec = view.Fetch()
                n += 1
            view.Close()
            lines.append(f"    ({n} rows total)")
        except Exception as e:
            lines.append(f"    QUERY FAILED: {e}")

    q("SELECT `Property`,`Value` FROM `Property`", "Property table")
    q("SELECT `UpgradeCode`,`VersionMin`,`VersionMax`,`Language`,`Attributes`,`Remove`,`ActionProperty` FROM `Upgrade`", "Upgrade table")
    q("SELECT `Directory`,`Directory_Parent`,`DefaultDir` FROM `Directory`", "Directory table")
    q("SELECT `Shortcut`,`Directory_`,`Name`,`Component_`,`Target`,`Arguments`,`Description`,`WKDir` FROM `Shortcut`", "Shortcut table")
    q("SELECT `Component`,`ComponentId`,`Directory_`,`Attributes`,`Condition`,`KeyPath` FROM `Component`", "Component table")
    q("SELECT `File`,`Component_`,`FileName`,`FileSize`,`Version`,`Language`,`Attributes`,`Sequence` FROM `File`",
      "File table (WEN assemblies only)", filt=lambda v: "WEN" in v[2] or "WENSound" in v[2])
    q("SELECT `Feature`,`Feature_Parent`,`Title`,`Description`,`Display`,`Level`,`Directory_`,`Attributes` FROM `Feature`", "Feature table")
    q("SELECT `Feature_`,`Component_` FROM `FeatureComponents`", "FeatureComponents table")
    q("SELECT `DiskId`,`LastSequence`,`DiskPrompt`,`Cabinet`,`VolumeLabel`,`Source` FROM `Media`", "Media table")
    lines.append("")


dump_msi(r"E:\WorkBuddy Ai\2026-10-13-14-53-41\installer\WEN-Sound-Library-1.0.0.msi", "1.0.0")
dump_msi(r"E:\WorkBuddy Ai\2026-10-13-14-53-41\installer\WEN-Sound-Library-1.0.2.msi", "1.0.2 (current per-user build)")

with open(OUT, "w", encoding="utf-8") as f:
    f.write("\n".join(lines) + "\n")
print("written", OUT)
