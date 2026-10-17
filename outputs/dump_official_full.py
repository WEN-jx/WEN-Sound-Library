# -*- coding: utf-8 -*-
"""完整解析正式版快捷方式的 LinkInfo + StringData + item[1] 内嵌结构。"""
import struct

PATH = r"C:\Users\W E N\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\WEN Sound Library\WEN Sound Library.lnk"
data = open(PATH, "rb").read()
hdr, flags = struct.unpack_from("<II", data, 0)
print(f"size={len(data)} flags=0x{flags:X}")

# ---- LinkInfo ----
off = 76
if flags & 0x01:
    idlist_size = struct.unpack_from("<H", data, off)[0]
    print(f"IDList: size={idlist_size} at off={off+2}")
    off += 2 + idlist_size

li_off = off
li_size, li_hdrsize, liflags = struct.unpack_from("<III", data, off)
print(f"\nLinkInfo: size={li_size} hdrsize={li_hdrsize} flags=0x{liflags:X} at {li_off}")
p = li_off + li_hdrsize
if liflags & 0x01:  # VolumeID
    vid_off = struct.unpack_from("<I", data, li_off + 16)[0]
    vid = data[li_off + vid_off: li_off + vid_off + struct.unpack_from("<I", data, li_off + vid_off)[0]]
    print(f"  VolumeID at +{vid_off}: {vid.hex()}")
if liflags & 0x02:  # LocalBasePath
    lbp_off = struct.unpack_from("<I", data, li_off + 20)[0]
    s = data[li_off + lbp_off:]
    end = s.find(b"\x00")
    print(f"  LocalBasePath at +{lbp_off}: {s[:end]!r} (len={end})")
if liflags & 0x04:  # CommonNetworkRelativeLink
    print("  (has CommonNetworkRelativeLink)")
off = li_off + li_size

# ---- StringData ----
names = {0x04: "NAME", 0x08: "REL_PATH", 0x10: "WORKDIR", 0x20: "ARGS", 0x40: "ICONLOC"}
p = off
while p < len(data):
    if data[p:p+4] == b"\x00\x00\x00\x00":
        print(f"\nTerminalBlock at {p}")
        break
    ssize = struct.unpack_from("<H", data, p)[0]
    if ssize == 0:
        break
    # 字符串块: size(2) + [ID(1, 仅某些块)] + 字符串
    print(f"\nStringBlock at {p}: size={ssize}")
    q = p + 2
    while q < p + ssize:
        # MS-SHLLINK: StringData 结构 = size(2) + string(变长, 含 null)
        # 但带 ID 的块(NAME/REL_PATH/WORKDIR/ARGS/ICONLOC) = size(2)+ID(1)+string
        # 从 flags 推断。这里整体 dump 字节
        print(f"    raw: {data[q:p+ssize].hex()}")
        try:
            txt = data[q+1:p+ssize].decode("utf-16-le")
            print(f"    as utf16(跳过首字节): {txt!r}")
        except Exception:
            pass
        break
    p += ssize

# ---- item[1] 内嵌结构 ----
print("\n===== item[1] 内嵌结构分析 =====")
idl = data[78 : 78 + idlist_size]
# 跳过 item[0](58B)
it0 = idl[0:58]
it1 = idl[58 : 58 + 130]
print(f"item[1] raw: {it1.hex()}")
print(f"  'CFS' 位置: {it1.find(b'CFS')}")
print(f"  'AppData' 位置: {it1.find(b'AppData')}")
# 委托项布局: size(2)+class(1)+... 内嵌 0x31 子项
# 找内嵌 0x31 项起始: 'AppData' ANSI 前有结构头
ad = it1.find(b"AppData")
print(f"  AppData ANSI 前 24B: {it1[ad-24:ad].hex()}")
u16 = it1.find(b"A\x00p\x00p\x00")
print(f"  AppData UTF-16 位置: {u16}")
print(f"  UTF-16 后 4B: {it1[u16+14:u16+18].hex()}")
print(f"  item[1] 末尾 8B: {it1[-8:].hex()}")
