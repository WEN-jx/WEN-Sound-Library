# -*- coding: utf-8 -*-
"""定位并 dump 正式版快捷方式 WEN Sound Library.lnk 的 IDList 项。"""
import glob, os, struct

cands = []
for pat in [
    r"C:\Users\W E N\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\**\WEN Sound Library.lnk",
    r"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\**\WEN Sound Library.lnk",
    r"C:\Users\W E N\Desktop\WEN Sound Library.lnk",
]:
    cands += glob.glob(pat, recursive=True)
print("候选路径:", cands)

for path in cands:
    data = open(path, "rb").read()
    hdr, flags = struct.unpack_from("<II", data, 0)
    print(f"\n===== {path}")
    print(f"  size={len(data)} flags=0x{flags:X}")
    if hdr != 0x4C or not (flags & 0x01):
        print("  无 IDList，跳过")
        continue
    off = 76
    idlist_size = struct.unpack_from("<H", data, off)[0]
    idl = data[off+2 : off+2+idlist_size]
    assert idl[-2:] == b"\x00\x00"
    body = idl[:-2]
    pos, idx = 0, 0
    while pos < len(body):
        isize = struct.unpack_from("<H", body, pos)[0]
        item = body[pos:pos+isize]
        cls = item[2]
        info = ""
        if cls in (0x31, 0x32):
            # 粗取 ANSI 名（offset 14 起）
            n = item.find(b"\x00", 14)
            if n > 0:
                info = f" ansi={item[14:n]!r}"
        print(f"  item[{idx}] size={isize} class=0x{cls:02X}{info}")
        print(f"    raw: {item.hex()}")
        pos += isize
        idx += 1
    # LinkInfo LocalBasePath
    # 找 'C:' 后的可打印路径
    b = data.find(b"C:\\Users")
    if b >= 0:
        end = data.find(b"\x00\x00", b)
        print(f"  base: {data[b:end]!r}")
