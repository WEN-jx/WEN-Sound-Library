# Decisive: MsiEnumRelatedProductsW — the exact API FindRelatedProducts uses
import ctypes
from ctypes import wintypes
import io

msi = ctypes.WinDLL("msi.dll")
UINT = ctypes.c_uint
DWORD = ctypes.c_ulong
LPWSTR = ctypes.c_wchar_p
PWCHAR = ctypes.POINTER(ctypes.c_wchar)

msi.MsiEnumRelatedProductsW.argtypes = [LPWSTR, DWORD, DWORD, PWCHAR]
msi.MsiEnumRelatedProductsW.restype = UINT

out = []
UPGRADE_CODE = "{80e407c2-d0af-48ae-b0e7-d38e69b819af}".upper()

out.append("=== MsiEnumRelatedProductsW(UpgradeCode=%s) — current process context (user) ===" % UPGRADE_CODE)
idx = 0
found = []
while True:
    buf = ctypes.create_unicode_buffer(39)
    rc = msi.MsiEnumRelatedProductsW(UPGRADE_CODE, 0, idx, buf)
    if rc == 0:
        found.append(buf.value)
        out.append("  [%d] %s" % (idx, buf.value))
        idx += 1
    elif rc == 259:
        break
    else:
        out.append("  stop rc=%d" % rc)
        break
if not found:
    out.append("  (none)")
out.append("")
out.append("RESULT: %d related product(s) found" % len(found))
if "{6A48E4F3-52E2-4158-BDE1-AA4F95B62676}" in [x.upper() for x in found]:
    out.append("VERDICT: 1.0.0 ProductCode {6A48E4F3-52E2-4158-BDE1-AA4F95B62676} IS enumerable in current user context")
    out.append("=> per-user 1.0.2 MajorUpgrade/FindRelatedProducts WILL detect and upgrade 1.0.0")
else:
    out.append("VERDICT: 1.0.0 NOT found — cross-context problem would exist")

data = "\n".join(out)
with io.open(r"E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\msi-related-products.txt", "w", encoding="utf-8") as f:
    f.write(data)
print(data)
