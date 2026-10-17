# Read-only probe: MsiEnumRelatedProducts + MsiGetProductInfoEx + MSI table dump via ctypes
import ctypes
from ctypes import wintypes
import sys, io

msi = ctypes.WinDLL("msi.dll")

UINT = ctypes.c_uint
DWORD = ctypes.c_ulong
LPWSTR = ctypes.c_wchar_p
HANDLE = ctypes.c_void_p
PWCHAR = ctypes.POINTER(ctypes.c_wchar)

msi.MsiGetProductInfoExW.argtypes = [LPWSTR, LPWSTR, DWORD, LPWSTR, PWCHAR, ctypes.POINTER(DWORD)]
msi.MsiGetProductInfoExW.restype = UINT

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
msi.MsiRecordGetInteger.argtypes = [HANDLE, UINT]
msi.MsiRecordGetInteger.restype = ctypes.c_int
msi.MsiCloseHandle.argtypes = [HANDLE]
msi.MsiCloseHandle.restype = UINT
msi.MsiRecordGetFieldCount.argtypes = [HANDLE]
msi.MsiRecordGetFieldCount.restype = UINT

out = []
def log(s):
    out.append(str(s))

UPGRADE_CODE = "{80e407c2-d0af-48ae-b0e7-d38e69b819af}".upper()
PRODUCT_100 = "{6A48E4F3-52E2-4158-BDE1-AA4F95B62676}"
USER_SID = "S-1-5-21-2639584568-3529496401-3291523829-1034"

log("=== MsiEnumRelatedProducts* (trying available variants) ===")
for fname in ["MsiEnumRelatedProducts", "MsiEnumRelatedProductsW", "MsiEnumRelatedProductsEx", "MsiEnumRelatedProductsExW"]:
    try:
        fn = getattr(msi, fname)
        log("  %s: EXPORTED" % fname)
    except AttributeError:
        log("  %s: not found" % fname)
log("")

log("=== MsiGetProductInfoEx(1.0.0) by context ===")
props = ["PackageName", "ProductName", "VersionString", "LocalPackage", "AssignmentType", "InstanceType", "ProductID"]
for ctx, sid, label in [(4, None, "MACHINE(4)"), (1, USER_SID, "USERMANAGED(1)+sid"), (2, USER_SID, "USERUNMANAGED(2)+sid"), (3, USER_SID, "ANYUSER(3)+sid")]:
    for p in props:
        vbuf = ctypes.create_unicode_buffer(1024)
        size = DWORD(1024)
        rc = msi.MsiGetProductInfoExW(PRODUCT_100, sid, ctx, p, vbuf, ctypes.byref(size))
        val = vbuf.value if rc == 0 else "<none>"
        log("  %s %s: rc=%d %s" % (label, p, rc, val))
log("")

def dump_table(db_path, table, label):
    log("=== %s : %s ===" % (label, table))
    hDb = HANDLE()
    rc = msi.MsiOpenDatabaseW(db_path, None, ctypes.byref(hDb))
    if rc != 0:
        log("  open failed rc=%d" % rc)
        return
    hView = HANDLE()
    q = "SELECT * FROM `%s`" % table
    rc = msi.MsiDatabaseOpenViewW(hDb, q, ctypes.byref(hView))
    if rc != 0:
        log("  openview failed rc=%d (table missing?)" % rc)
        msi.MsiCloseHandle(hDb)
        return
    rc = msi.MsiViewExecute(hView, 0)
    if rc != 0:
        log("  execute failed rc=%d" % rc)
        msi.MsiCloseHandle(hView); msi.MsiCloseHandle(hDb)
        return
    n = 0
    while True:
        hRec = HANDLE()
        rc = msi.MsiViewFetch(hView, ctypes.byref(hRec))
        if rc != 0:
            break
        nfc = msi.MsiRecordGetFieldCount(hRec)
        vals = []
        for i in range(1, nfc + 1):
            # try string first
            vbuf = ctypes.create_unicode_buffer(1024)
            size = DWORD(1024)
            r2 = msi.MsiRecordGetStringW(hRec, i, vbuf, ctypes.byref(size))
            if r2 == 0:
                vals.append(vbuf.value)
            else:
                try:
                    iv = msi.MsiRecordGetInteger(hRec, i)
                    vals.append(str(iv))
                except Exception:
                    vals.append("<bin?>")
        log("  | " + " | ".join(vals))
        n += 1
        msi.MsiCloseHandle(hRec)
    log("  (%d rows)" % n)
    msi.MsiCloseHandle(hView)
    msi.MsiCloseHandle(hDb)
    log("")

base = r"E:\WorkBuddy Ai\2026-10-13-14-53-41\installer"
for path, ver in [(base + r"\WEN-Sound-Library-1.0.0.msi", "1.0.0"), (base + r"\WEN-Sound-Library-1.0.2.msi", "1.0.2")]:
    dump_table(path, "Upgrade", "MSI %s" % ver)
    dump_table(path, "Property", "MSI %s" % ver)

data = "\n".join(out)
with io.open(r"E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\msi-api-probe.txt", "w", encoding="utf-8") as f:
    f.write(data)
print("probe done")
