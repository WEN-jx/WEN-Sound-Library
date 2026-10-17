# -*- coding: utf-8 -*-
"""重建版 1.0.2 MSI 关键表核验（Property / Shortcut / Upgrade）。"""
import ctypes

msi = ctypes.WinDLL("msi.dll")
UINT = ctypes.c_uint
DWORD = ctypes.c_ulong
LPWSTR = ctypes.c_wchar_p
HANDLE = ctypes.c_void_p
PWCHAR = ctypes.POINTER(ctypes.c_wchar)

msi.MsiOpenDatabaseW.argtypes = [LPWSTR, LPWSTR, ctypes.POINTER(HANDLE)]
msi.MsiOpenDatabaseW.restype = UINT
msi.MsiDatabaseOpenViewW.argtypes = [HANDLE, LPWSTR, ctypes.POINTER(HANDLE)]
msi.MsiDatabaseOpenViewW.restype = UINT
msi.MsiViewExecute.argtypes = [HANDLE, HANDLE]
msi.MsiViewExecute.restype = UINT
msi.MsiViewFetch.argtypes = [HANDLE, ctypes.POINTER(HANDLE)]
msi.MsiViewFetch.restype = UINT
msi.MsiRecordGetStringW.argtypes = [HANDLE, UINT, PWCHAR, ctypes.POINTER(DWORD)]
msi.MsiRecordGetStringW.restype = UINT
msi.MsiCloseHandle.argtypes = [HANDLE]
msi.MsiCloseHandle.restype = UINT

BASE = r"E:\WorkBuddy Ai\2026-10-13-14-53-41\installer"


def get_str(hRec, i):
    buf = ctypes.create_unicode_buffer(1024)
    size = DWORD(1024)
    if msi.MsiRecordGetStringW(hRec, i, buf, ctypes.byref(size)) == 0:
        return buf.value
    return ""


def open_db(path):
    h = HANDLE()
    rc = msi.MsiOpenDatabaseW(path, None, ctypes.byref(h))
    return h if rc == 0 else None


def fetch_all(hDb, query):
    rows = []
    hV = HANDLE()
    if msi.MsiDatabaseOpenViewW(hDb, query, ctypes.byref(hV)) != 0:
        return rows
    msi.MsiViewExecute(hV, 0)
    while True:
        hR = HANDLE()
        if msi.MsiViewFetch(hV, ctypes.byref(hR)) != 0:
            break
        n = 1
        vals = []
        while True:
            try:
                vals.append(get_str(hR, n))
            except Exception:
                break
            n += 1
            if n > 12:
                break
        rows.append(vals)
        msi.MsiCloseHandle(hR)
    msi.MsiCloseHandle(hV)
    return rows


for ver in ("1.0.0", "1.0.2"):
    print("=== MSI %s : Property (关键项) ===" % ver)
    hDb = open_db(BASE + r"\WEN-Sound-Library-%s.msi" % ver)
    if not hDb:
        print("  open failed")
        continue
    for r in fetch_all(hDb, "SELECT * FROM `Property`"):
        if r and r[0] in ("ALLUSERS", "MSIINSTALLPERUSER", "ProductVersion",
                          "ProductCode", "UpgradeCode", "ProductName",
                          "Manufacturer", "ARPPRODUCTICON", "ApplicationFolderName",
                          "WIXUI_INSTALLDIR"):
            print("  %s = %s" % (r[0], r[1] if len(r) > 1 else ""))
    print()
    print("=== MSI %s : Upgrade 表 ===" % ver)
    for r in fetch_all(hDb, "SELECT * FROM `Upgrade`"):
        print("  | " + " | ".join(x for x in r if x))
    print()
    print("=== MSI %s : Shortcut 表 ===" % ver)
    for r in fetch_all(hDb, "SELECT * FROM `Shortcut`"):
        print("  | " + " | ".join(x for x in r if x))
    print()
    msi.MsiCloseHandle(hDb)
