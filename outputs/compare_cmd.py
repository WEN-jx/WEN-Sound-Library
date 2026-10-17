# -*- coding: utf-8 -*-
"""逐字段对比 无IDList 的真实 .lnk（Command Prompt）与手工构造的 .lnk。"""
import struct

REF = r"C:\Users\W E N\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\System Tools\Command Prompt.lnk"
MINE = r"C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk"

def dump(path, tag):
    with open(path, "rb") as f:
        d = f.read()
    print("========== %s ==========" % tag)
    print("size=%d" % len(d))
    hs, = struct.unpack_from("<I", d, 0)
    flags, = struct.unpack_from("<I", d, 20)
    print("header_size=%d flags=0x%08X" % (hs, flags))
    print("  HasLinkInfo=%s HasName=%s HasRelPath=%s HasWorkDir=%s HasArgs=%s HasIconLoc=%s IsUnicode=%s ForceNoLinkInfo=%s" % (
        bool(flags & 0x02), bool(flags & 0x04), bool(flags & 0x08),
        bool(flags & 0x10), bool(flags & 0x20), bool(flags & 0x40), bool(flags & 0x80), bool(flags & 0x100)))
    print("full_header_hex:")
    print(d[:76].hex())
    off = 76
    if flags & 0x02:
        li_size, li_hdr, li_flags, vol_off, base_off, cnrl, suffix_off = struct.unpack_from("<IIIIIII", d, off)
        print("link_info: size=%d hdr_size=%d flags=0x%X vol_off=%d base_off=%d cnrl=%d suffix_off=%d" % (
            li_size, li_hdr, li_flags, vol_off, base_off, cnrl, suffix_off))
        if vol_off:
            voff = off + vol_off
            vsize, dtype, serial, loff = struct.unpack_from("<IIII", d, voff)
            print("  volume_id: size=%d drive_type=%d serial=0x%08X label_off=%d" % (vsize, dtype, serial, loff))
            print("  volume_id_hex=%s" % d[voff:voff + vsize].hex())
        if base_off:
            base = d[off + base_off:].split(b"\x00")[0]
            print("  local_base_path=%r (len=%d)" % (base, len(base)))
            print("  base_hex=%s" % d[off + base_off:off + base_off + len(base) + 1].hex())
        if suffix_off:
            suf = d[off + suffix_off:off + li_size]
            print("  suffix_hex=%s" % suf.hex())
        print("  link_info_full_hex=%s" % d[off:off + li_size].hex())
        off += li_size
    # StringData
    if flags & 0x04:
        n, = struct.unpack_from("<H", d, off)
        s = d[off + 2:off + 2 + n * 2].decode("utf-16-le", "replace")
        print("NAME_STRING count=%d val=%r" % (n, s))
        off += 2 + n * 2
    if flags & 0x08:
        n, = struct.unpack_from("<H", d, off)
        s = d[off + 2:off + 2 + n * 2].decode("utf-16-le", "replace")
        print("RELATIVE_PATH count=%d val=%r" % (n, s))
        off += 2 + n * 2
    if flags & 0x10:
        n, = struct.unpack_from("<H", d, off)
        s = d[off + 2:off + 2 + n * 2].decode("utf-16-le", "replace")
        print("WORKING_DIR count=%d val=%r" % (n, s))
        off += 2 + n * 2
    if flags & 0x20:
        n, = struct.unpack_from("<H", d, off)
        s = d[off + 2:off + 2 + n * 2].decode("utf-16-le", "replace")
        print("ARGUMENTS count=%d val=%r" % (n, s))
        off += 2 + n * 2
    if flags & 0x40:
        n, = struct.unpack_from("<H", d, off)
        s = d[off + 2:off + 2 + n * 2].decode("utf-16-le", "replace")
        print("ICON_LOCATION count=%d val=%r" % (n, s))
        off += 2 + n * 2
    print("stringdata_end_off=%d remaining_hex=%s" % (off, d[off:].hex()))
    print()

dump(REF, "参照：Command Prompt.lnk（无IDList，可用）")
dump(MINE, "手工构造")
