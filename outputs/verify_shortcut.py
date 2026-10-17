# -*- coding: utf-8 -*-
"""解析 .lnk 二进制，核验快捷方式的全部关键字段。"""
import struct

LNK = r"C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk"

with open(LNK, "rb") as f:
    data = f.read()

print("size=%d" % len(data))

# Header
header_size, = struct.unpack_from("<I", data, 0)
clsid = data[4:20]
link_flags, = struct.unpack_from("<I", data, 20)
file_attrs, = struct.unpack_from("<I", data, 24)
file_size, = struct.unpack_from("<I", data, 52)
icon_index, = struct.unpack_from("<I", data, 56)
show_cmd, = struct.unpack_from("<I", data, 60)

print("header_size=%d (期望 76)" % header_size)
print("clsid_ok=%s" % (clsid == bytes.fromhex("0114020000000000C000000000000046")))
print("link_flags=0x%08X" % link_flags)
print("  HasLinkInfo=%s HasWorkingDir=%s HasArguments=%s" % (
    bool(link_flags & 0x02), bool(link_flags & 0x10), bool(link_flags & 0x20)))
print("file_attrs=0x%X file_size=%d icon_index=%d show_cmd=%d" % (file_attrs, file_size, icon_index, show_cmd))

# LinkInfo
off = 76
li_size, li_hdr_size, li_flags, vol_off, base_off, cnrl_off, suffix_off = struct.unpack_from("<IIIIIII", data, off)
print("link_info: size=%d flags=0x%X vol_off=%d base_off=%d suffix_off=%d" % (li_size, li_flags, vol_off, base_off, suffix_off))

# VolumeID
voff = off + vol_off
vid_size, drive_type, serial, label_off = struct.unpack_from("<IIII", data, voff)
label = data[voff + label_off:].split(b"\x00")[0].decode("ascii", "replace")
print("volume_id: size=%d drive_type=%d serial=%d label_off=%d label=%r" % (vid_size, drive_type, serial, label_off, label))

# LocalBasePath
base_path = data[off + base_off:].split(b"\x00")[0].decode("ascii")
print("LOCAL_BASE_PATH=%s" % base_path)

# StringData
so = off + li_size
working_dir = None
args = None
# Unicode 快捷方式：StringData 为 UTF-16LE；count 为字符数（不含 null），无终止符
def read_string(p):
    n, = struct.unpack_from("<H", data, p)
    s = data[p + 2:p + 2 + n * 2].decode("utf-16-le")
    return s, p + 2 + n * 2

s1, p1 = read_string(so)
working_dir = s1
s2, p2 = read_string(p1)
args = s2
print("WORKING_DIR=%s" % working_dir)
print("ARGUMENTS=%s" % args)

# TerminalBlock
term = data[p2:p2 + 4]
print("terminal_block_ok=%s" % (term == b"\x00\x00\x00\x00"))
print("trailing_bytes_ok=%s" % (p2 + 4 == len(data)))

# 期望值比对
exp_target = r"C:\Users\W E N\Desktop\WEN Sound Library Test\WENSoundLibrary.App.exe"
exp_workdir = r"C:\Users\W E N\Desktop\WEN Sound Library Test"
exp_args = '--data-root="C:\\Users\\W E N\\Desktop\\WEN Sound Library Test"'
print("---")
print("target_ok=%s" % (base_path == exp_target))
print("workdir_ok=%s" % (working_dir == exp_workdir))
print("args_ok=%s" % (args == exp_args))
print("no_old_version_ref=%s" % ("1.0.0" not in base_path and "VisualStudio" not in base_path.lower() and "bin" not in base_path.lower()))
