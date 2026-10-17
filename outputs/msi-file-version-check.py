# Dump File table (version-relevant rows) from 1.0.2 MSI + check portable assembly versions
import ctypes, io, os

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
msi.MsiRecordGetInteger.argtypes = [HANDLE, UINT]
msi.MsiRecordGetInteger.restype = ctypes.c_int
msi.MsiCloseHandle.argtypes = [HANDLE]
msi.MsiCloseHandle.restype = UINT
msi.MsiRecordGetFieldCount.argtypes = [HANDLE]
msi.MsiRecordGetFieldCount.restype = UINT

out = []

def dump_where(db_path, table, label, contains=None):
    out.append("=== %s : %s ===" % (label, table))
    hDb = HANDLE()
    rc = msi.MsiOpenDatabaseW(db_path, None, ctypes.byref(hDb))
    if rc != 0:
        out.append("  open failed rc=%d" % rc); return
    hView = HANDLE()
    q = "SELECT * FROM `%s`" % table
    rc = msi.MsiDatabaseOpenViewW(hDb, q, ctypes.byref(hView))
    if rc != 0:
        out.append("  openview failed rc=%d" % rc); msi.MsiCloseHandle(hDb); return
    rc = msi.MsiViewExecute(hView, 0)
    if rc != 0:
        out.append("  execute failed rc=%d" % rc); msi.MsiCloseHandle(hView); msi.MsiCloseHandle(hDb); return
    n = 0
    shown = 0
    while True:
        hRec = HANDLE()
        if msi.MsiViewFetch(hView, ctypes.byref(hRec)) != 0:
            break
        nfc = msi.MsiRecordGetFieldCount(hRec)
        vals = []
        for i in range(1, nfc + 1):
            vbuf = ctypes.create_unicode_buffer(1024)
            size = DWORD(1024)
            if msi.MsiRecordGetStringW(hRec, i, vbuf, ctypes.byref(size)) == 0:
                vals.append(vbuf.value)
            else:
                try:
                    vals.append(str(msi.MsiRecordGetInteger(hRec, i)))
                except Exception:
                    vals.append("")
        n += 1
        if contains is None or any(contains in v for v in vals):
            out.append("  | " + " | ".join(vals))
            shown += 1
        msi.MsiCloseHandle(hRec)
    out.append("  (%d rows total, %d shown)" % (n, shown))
    msi.MsiCloseHandle(hView); msi.MsiCloseHandle(hDb)
    out.append("")

base = r"E:\WorkBuddy Ai\2026-10-13-14-53-41\installer"
msi102 = base + r"\WEN-Sound-Library-1.0.2.msi"
dump_where(msi102, "File", "MSI 1.0.2", contains="WENSoundLibrary.App")
dump_where(base + r"\WEN-Sound-Library-1.0.0.msi", "File", "MSI 1.0.0", contains="WENSoundLibrary.App")

for f in [r"E:\WorkBuddy Ai\2026-10-13-14-53-41\publish-sc\WENSoundLibrary.App.dll",
          r"E:\WorkBuddy Ai\2026-10-13-14-53-41\publish-sc\WENSoundLibrary.App.exe",
          r"E:\WorkBuddy Ai\2026-10-13-14-53-41\publish-sc\WENSoundLibrary.Core.dll"]:
    if os.path.exists(f):
        out.append("portable: %s  size=%d" % (os.path.basename(f), os.path.getsize(f)))
    else:
        out.append("portable: %s  MISSING" % os.path.basename(f))

with io.open(r"E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\msi-file-version-check.txt", "w", encoding="utf-8") as fh:
    fh.write("\n".join(out))
print("\n".join(out))
