# -*- coding: utf-8 -*-
"""查 8.3 短名 + 搜索路径接近目标的真实快捷方式模板。"""
import ctypes, glob, os, struct

kernel32 = ctypes.windll.kernel32

def short_name(path):
    buf = ctypes.create_unicode_buffer(260)
    rc = kernel32.GetShortPathNameW(path, buf, 260)
    if rc == 0:
        return None
    return buf.value

TESTDIR = r"C:\Users\W E N\Desktop\WEN Sound Library Test"
EXE = os.path.join(TESTDIR, "WENSoundLibrary.App.exe")

print("=== 8.3 短名 ===")
for p in [TESTDIR, EXE, r"C:\Users\W E N\Desktop", r"C:\Users\W E N"]:
    print(f"  {p} -> {short_name(p)}")

print()
print("=== 桌面/快速启动区真实快捷方式 ===")
patterns = [
    r"C:\Users\W E N\Desktop\*.lnk",
    r"C:\Users\Public\Desktop\*.lnk",
    r"C:\Users\W E N\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\**\*.lnk",
]
for pat in patterns:
    for f in sorted(glob.glob(pat, recursive=True)):
        try:
            data = open(f, "rb").read()
            if len(data) < 76 or struct.unpack_from("<I", data, 0)[0] != 0x4C:
                continue
            flags = struct.unpack_from("<I", data, 20)[0]
            # 提取 LinkInfo 的 LocalBasePath（粗解析：找 'C:' 开头字符串）
            base = data.find(b"C:")
            snippet = None
            if base >= 0:
                end = data.find(b"\x00\x00", base)
                snippet = data[base:end][:80]
            print(f"  {os.path.basename(f)}  flags=0x{flags:X} size={len(data)}")
            print(f"     base~{snippet!r}")
        except Exception as e:
            print(f"  {f}: {e}")
