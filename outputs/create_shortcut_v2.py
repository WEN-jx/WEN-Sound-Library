# -*- coding: utf-8 -*-
"""构造混合版快捷方式：IDList 取自正式版（可启动）快捷方式并改造，LinkInfo/StringData 沿用已验证结构。

正式版 IDList: item0(58B 根) item1(130B 委托,内嵌AppData) item2(80B Local)
               item3(90B Programs) item4(108B WEN Sound Library) item5(124B exe)
目标 IDList:   item0(58B) item1(130B, AppData->Desktop) item4'(118B, 名+Test) item5(124B)

改造依据（均已取证）:
- item1: "AppData" 与 "Desktop" 均 7 字符，ANSI/UTF-16 名域等长 -> 纯字节替换
- item4: 8.3 短名 WENSOU~1 与目标目录短名一致(GetShortPathNameW 实证) -> ANSI 名不动，
         UTF-16 名 "WEN Sound Library"->"WEN Sound Library Test"(+10B)，size/field1 +10
- item5: 文件名完全相同 -> 原样复用
"""
import os
import struct

OFFICIAL = r"C:\Users\W E N\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\WEN Sound Library\WEN Sound Library.lnk"
TARGET = r"C:\Users\W E N\Desktop\WEN Sound Library Test\WENSoundLibrary.App.exe"
ARGS = '--data-root="C:\\Users\\W E N\\Desktop\\WEN Sound Library Test"'
WORKDIR = r"C:\Users\W E N\Desktop\WEN Sound Library Test"
LNK = r"C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk"

# ================= 1. 提取正式版 IDList =================
data = open(OFFICIAL, "rb").read()
flags0 = struct.unpack_from("<I", data, 20)[0]
assert flags0 & 0x01
idlist_size = struct.unpack_from("<H", data, 76)[0]
idl = bytearray(data[78 : 78 + idlist_size])
assert idl[-2:] == b"\x00\x00", "IDList 终止符"
items = []
pos = 0
while pos < len(idl) - 2:
    isize = struct.unpack_from("<H", idl, pos)[0]
    items.append(bytes(idl[pos : pos + isize]))
    pos += isize
assert len(items) == 6, len(items)
assert [len(i) for i in items] == [58, 130, 80, 90, 108, 124], [len(i) for i in items]

# ================= 2. 改造 item1: AppData -> Desktop =================
it1 = bytearray(items[1])
assert it1[2] == 0x74
u16_appdata = "AppData".encode("utf-16-le")
assert it1.count(b"AppData") == 1, it1.count(b"AppData")
assert it1.count(u16_appdata) == 1, it1.count(u16_appdata)
# 校验两处位置与长度
a1 = it1.find(b"AppData")
a2 = it1.find(u16_appdata)
assert a2 > a1
it1 = it1.replace(b"AppData", b"Desktop")
it1 = it1.replace(u16_appdata, "Desktop".encode("utf-16-le"))
assert it1.find(b"Desktop") == a1 and len(it1) == 130
print(f"item1 改造完成: {len(it1)}B (AppData->Desktop x2)")

# ================= 3. 改造 item4: 名 + Test =================
it4 = bytearray(items[4])
assert it4[2] == 0x31
old_u16 = "WEN Sound Library".encode("utf-16-le") + b"\x00\x00"
new_u16 = "WEN Sound Library Test".encode("utf-16-le") + b"\x00\x00"
assert it4.count(old_u16) == 1
# 校验 ANSI 短名不变
assert b"WENSOU~1\x00\x00" in it4
n_pos = it4.find(old_u16)
# field1: ANSI 域(offset14起,10B)后 = offset 24
f1_pos = 24
f1_old = struct.unpack_from("<H", it4, f1_pos)[0]
size_old = struct.unpack_from("<H", it4, 0)[0]
delta = len(new_u16) - len(old_u16)          # +10
f1_new = f1_old + delta
size_new = size_old + delta
it4 = it4[:n_pos] + new_u16 + it4[n_pos + len(old_u16):]
struct.pack_into("<H", it4, f1_pos, f1_new)
struct.pack_into("<H", it4, 0, size_new)
assert len(it4) == size_new == 118, (len(it4), size_new)
assert struct.unpack_from("<H", it4, f1_pos)[0] == f1_new
# 回读校验：UTF-16 名可解出且 ANSI 短名仍在
u16_text = it4[n_pos:-2].decode("utf-16-le").rstrip("\x00")
assert u16_text == "WEN Sound Library Test", repr(u16_text)
assert b"WENSOU~1\x00\x00" in it4
print(f"item4 改造完成: {len(it4)}B (名+Test, size {size_old}->{size_new}, field1 {f1_old}->{f1_new})")

# ================= 4. 拼装新 IDList =================
new_items = bytes(items[0]) + bytes(it1) + bytes(it4) + bytes(items[5])
new_idlist = struct.pack("<H", len(new_items) + 2) + new_items + b"\x00\x00"
print(f"新 IDList: {len(new_idlist)}B (原 {idlist_size}B)")

# ================= 5. Header (flags 加 HasTargetIDList) =================
F_HAS_TARGET_IDLIST = 0x00000001
F_HAS_LINK_INFO = 0x00000002
F_HAS_WORKING_DIR = 0x00000010
F_HAS_ARGUMENTS = 0x00000020
F_IS_UNICODE = 0x00000080
LINK_FLAGS = (F_HAS_TARGET_IDLIST | F_HAS_LINK_INFO
              | F_HAS_WORKING_DIR | F_HAS_ARGUMENTS | F_IS_UNICODE)

header = struct.pack("<I", 0x0000004C)
header += bytes.fromhex("0114020000000000C000000000000046")
header += struct.pack("<I", LINK_FLAGS)
header += struct.pack("<I", 0x00000020)
header += struct.pack("<Q", 0)
header += struct.pack("<Q", 0)
header += struct.pack("<Q", 0)
header += struct.pack("<I", os.path.getsize(TARGET))
header += struct.pack("<I", 0)
header += struct.pack("<I", 1)
header += struct.pack("<H", 0)
header += struct.pack("<H", 0)
header += struct.pack("<I", 0)
header += struct.pack("<I", 0)
assert len(header) == 76

# ================= 6. LinkInfo（沿用已验证简单结构）=================
base_b = TARGET.encode("ascii") + b"\x00"
suffix_b = b"\x00"
volume_id = struct.pack("<I", 17) + struct.pack("<I", 3) + struct.pack("<I", 0) \
    + struct.pack("<I", 16) + b"\x00"
LI_HEADER_SIZE = 28
vol_off = LI_HEADER_SIZE
base_off = vol_off + len(volume_id)
suffix_off = base_off + len(base_b)
li_size = suffix_off + len(suffix_b)
link_info = (struct.pack("<I", li_size) + struct.pack("<I", LI_HEADER_SIZE)
             + struct.pack("<I", 0x01) + struct.pack("<I", vol_off)
             + struct.pack("<I", base_off) + struct.pack("<I", 0)
             + struct.pack("<I", suffix_off) + volume_id + base_b + suffix_b)
assert len(link_info) == li_size

# ================= 7. StringData =================
def string_data_u16(s: str) -> bytes:
    return struct.pack("<H", len(s)) + s.encode("utf-16-le")

string_block = string_data_u16(WORKDIR) + string_data_u16(ARGS)
terminal = b"\x00\x00\x00\x00"

data_out = header + new_idlist + link_info + string_block + terminal
with open(LNK, "wb") as f:
    f.write(data_out)

print(f"\nlnk_bytes={len(data_out)}")
print(f"lnk_path={LNK}")
print(f"target={TARGET}")
print(f"args={ARGS}")
print(f"workdir={WORKDIR}")
print(f"flags=0x{LINK_FLAGS:X}")

# ================= 8. 回读自校验 =================
rb = open(LNK, "rb").read()
ok = rb == data_out
ok &= rb[0:4] == struct.pack("<I", 76)
ok &= rb[4:20] == bytes.fromhex("0114020000000000C000000000000046")
ok &= struct.unpack_from("<I", rb, 20)[0] == LINK_FLAGS
# IDList 段校验
off = 76
isz = struct.unpack_from("<H", rb, off)[0]
assert off + 2 + isz <= len(rb)
assert rb[off + 2 + isz - 2 : off + 2 + isz] == b"\x00\x00", "IDList 终止符"
body = rb[off + 2 : off + 2 + isz - 2]
p, cnt = 0, 0
while p < len(body):
    s = struct.unpack_from("<H", body, p)[0]
    cnt += 1
    p += s
assert p == len(body), (p, len(body))
assert cnt == 4, cnt
print(f"readback_ok={ok} idlist_items={cnt}")
