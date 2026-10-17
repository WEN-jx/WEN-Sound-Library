# -*- coding: utf-8 -*-
"""构造 MS-SHLLINK (.lnk) 快捷方式——沙箱内 COM 被拦截，手工生成标准 Shell Link 二进制。

结构：ShellLinkHeader(76B) + LinkInfo(含 VolumeID + LocalBasePath) + StringData(WORKING_DIR + ARGUMENTS) + TerminalBlock。
StringData 格式与本机 Windows 创建的参照 .lnk 实测一致：IsUnicode、UTF-16LE、
CountCharacters 为字符数（不含 null）、无 null 终止符。
LinkInfo 内字符串为 ANSI（规范：LinkInfo 字符串恒为系统代码页，与 IsUnicode 无关）。
"""
import os
import struct

TARGET = r"C:\Users\W E N\Desktop\WEN Sound Library Test\WENSoundLibrary.App.exe"
ARGS = '--data-root="C:\\Users\\W E N\\Desktop\\WEN Sound Library Test"'
WORKDIR = r"C:\Users\W E N\Desktop\WEN Sound Library Test"
LNK = r"C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk"

# LinkFlags
F_HAS_LINK_INFO = 0x00000002
F_HAS_WORKING_DIR = 0x00000010
F_HAS_ARGUMENTS = 0x00000020
F_IS_UNICODE = 0x00000080
LINK_FLAGS = F_HAS_LINK_INFO | F_HAS_WORKING_DIR | F_HAS_ARGUMENTS | F_IS_UNICODE

# ---- ShellLinkHeader（76 字节）----
header = struct.pack("<I", 0x0000004C)                                    # HeaderSize
header += bytes.fromhex("0114020000000000C000000000000046")               # LinkCLSID
header += struct.pack("<I", LINK_FLAGS)                                   # LinkFlags
header += struct.pack("<I", 0x00000020)                                   # FileAttributes = FILE_ATTRIBUTE_ARCHIVE
header += struct.pack("<Q", 0)                                            # CreationTime
header += struct.pack("<Q", 0)                                            # AccessTime
header += struct.pack("<Q", 0)                                            # WriteTime
header += struct.pack("<I", os.path.getsize(TARGET))                      # FileSize
header += struct.pack("<I", 0)                                            # IconIndex
header += struct.pack("<I", 1)                                            # ShowCommand = SW_SHOWNORMAL
header += struct.pack("<H", 0)                                            # HotKey
header += struct.pack("<H", 0)                                            # Reserved1
header += struct.pack("<I", 0)                                            # Reserved2
header += struct.pack("<I", 0)                                            # Reserved3
assert len(header) == 76, len(header)

# ---- LinkInfo ----
base_b = TARGET.encode("ascii") + b"\x00"
suffix_b = b"\x00"                     # 空 CommonPathSuffix

# VolumeID：16 字节固定头 + 空卷标（1 个 null）
volume_id = struct.pack("<I", 17)      # VolumeIDSize
volume_id += struct.pack("<I", 3)      # DriveType = DRIVE_FIXED
volume_id += struct.pack("<I", 0)      # DriveSerialNumber
volume_id += struct.pack("<I", 16)     # VolumeLabelOffset = 0x10（紧随固定头）
volume_id += b"\x00"                   # 空卷标（null 结尾）

LI_HEADER_SIZE = 28
vol_off = LI_HEADER_SIZE
base_off = vol_off + len(volume_id)
suffix_off = base_off + len(base_b)
li_size = suffix_off + len(suffix_b)

link_info = struct.pack("<I", li_size)
link_info += struct.pack("<I", LI_HEADER_SIZE)
link_info += struct.pack("<I", 0x01)   # LinkInfoFlags = VolumeIDAndLocalBasePath
link_info += struct.pack("<I", vol_off)
link_info += struct.pack("<I", base_off)
link_info += struct.pack("<I", 0)      # CommonNetworkRelativeLinkOffset = 无
link_info += struct.pack("<I", suffix_off)
link_info += volume_id
link_info += base_b
link_info += suffix_b
assert len(link_info) == li_size

# ---- StringData（按标志顺序：WORKING_DIR → ARGUMENTS）----
# 格式与本机 Windows 创建的参照 .lnk 完全一致：
# CountCharacters = 字符数（不含 null），UTF-16LE 编码，无 null 终止符（由 count 界定长度）。
def string_data_u16(s: str) -> bytes:
    b = s.encode("utf-16-le")
    return struct.pack("<H", len(s)) + b

string_block = string_data_u16(WORKDIR) + string_data_u16(ARGS)

# ---- TerminalBlock（4 个 0x00）----
terminal = b"\x00\x00\x00\x00"

data = header + link_info + string_block + terminal
with open(LNK, "wb") as f:
    f.write(data)

print("lnk_bytes=%d" % len(data))
print("lnk_path=%s" % LNK)
print("target=%s" % TARGET)
print("args=%s" % ARGS)
print("workdir=%s" % WORKDIR)

# ---- 回读自校验 ----
with open(LNK, "rb") as f:
    rb = f.read()
ok = True
ok &= rb[0:4] == struct.pack("<I", 76)
ok &= rb[4:20] == bytes.fromhex("0114020000000000C000000000000046")
ok &= rb == data
print("readback_ok=%s" % ok)
