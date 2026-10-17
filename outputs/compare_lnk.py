# -*- coding: utf-8 -*-
"""解析参照 .lnk（1.0.0 安装器创建的真实快捷方式），与手工构造的对比。"""
import struct

REF = r"C:\Users\W E N\AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\PotPlayer 64 bit.lnk"
MINE = r"C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk"

def parse(path, tag):
    with open(path, "rb") as f:
        d = f.read()
    print("========== %s ==========" % tag)
    print("size=%d" % len(d))
    hs, = struct.unpack_from("<I", d, 0)
    clsid = d[4:20]
    flags, = struct.unpack_from("<I", d, 20)
    fattrs, = struct.unpack_from("<I", d, 24)
    ctime, atime, wtime = struct.unpack_from("<QQQ", d, 28)
    fsize, = struct.unpack_from("<I", d, 52)
    icon_idx, = struct.unpack_from("<I", d, 56)
    show_cmd, = struct.unpack_from("<I", d, 60)
    hotkey, = struct.unpack_from("<H", d, 64)
    print("header_size=%d clsid_ok=%s" % (hs, clsid == bytes.fromhex("0114020000000000C000000000000046")))
    print("flags=0x%08X" % flags)
    print("  HasTargetIDList=%s HasLinkInfo=%s HasName=%s HasRelPath=%s HasWorkDir=%s HasArgs=%s HasIconLoc=%s HasIconFile=%s IsUnicode=%s" % (
        bool(flags & 0x01), bool(flags & 0x02), bool(flags & 0x04), bool(flags & 0x08),
        bool(flags & 0x10), bool(flags & 0x20), bool(flags & 0x40), bool(flags & 0x80), bool(flags & 0x100) if flags & 0x100 else False))
    # 注意 IsUnicode 是 bit 7 (0x80)
    print("  IsUnicode(0x80)=%s" % bool(flags & 0x80))
    print("file_attrs=0x%X file_size=%d icon_idx=%d show_cmd=%d hotkey=0x%X" % (fattrs, fsize, icon_idx, show_cmd, hotkey))
    print("times: ctime=%d atime=%d wtime=%d" % (ctime, atime, wtime))
    print("header_hex=%s" % d[:76].hex())
    off = 76
    # LinkTargetIDList?
    if flags & 0x01:
        idl_size, = struct.unpack_from("<H", d, off)
        print("target_idlist_size=%d (含 2 字节长度前缀)" % idl_size)
        # dump item ids
        p = off + 2
        end = off + idl_size
        idx = 0
        while p + 2 <= end:
            isize, = struct.unpack_from("<H", d, p)
            if isize == 0:
                print("  item[%d]: TERMINAL" % idx)
                p += 2
                break
            item = d[p + 2:p + isize]
            print("  item[%d]: size=%d data=%s" % (idx, isize, item.hex()))
            p += isize
            idx += 1
        off += idl_size + 2
    if flags & 0x02:
        li_size, li_hdr, li_flags, vol_off, base_off, cnrl, suffix_off = struct.unpack_from("<IIIIIII", d, off)
        print("link_info: size=%d hdr_size=%d flags=0x%X vol_off=%d base_off=%d cnrl=%d suffix_off=%d" % (
            li_size, li_hdr, li_flags, vol_off, base_off, cnrl, suffix_off))
        if vol_off:
            voff = off + vol_off
            vsize, dtype, serial, loff = struct.unpack_from("<IIII", d, voff)
            label = d[voff + loff:].split(b"\x00")[0]
            print("volume_id: size=%d drive_type=%d serial=0x%X label_off=%d label=%r" % (vsize, dtype, serial, loff, label))
        if base_off:
            base = d[off + base_off:].split(b"\x00")[0]
            print("local_base_path=%r" % base)
        if suffix_off:
            suf = d[off + suffix_off:].split(b"\x00")[0]
            print("common_path_suffix=%r" % suf)
        off += li_size
    # StringData
    def rd(p, count_bytes=2):
        if count_bytes == 2:
            n, = struct.unpack_from("<H", d, p)
            s = d[p + 2:p + 2 + n - 1]
            return s, p + 2 + n
        else:
            n, = struct.unpack_from("<I", d, p)
            s = d[p + 4:p + 4 + n - 1]
            return s, p + 4 + n
    if flags & 0x04:
        s, off = rd(off); print("NAME_STRING=%r" % s)
    if flags & 0x08:
        s, off = rd(off); print("RELATIVE_PATH=%r" % s)
    if flags & 0x10:
        s, off = rd(off); print("WORKING_DIR=%r" % s)
    if flags & 0x20:
        s, off = rd(off); print("ARGUMENTS=%r" % s)
    if flags & 0x40:
        s, off = rd(off); print("ICON_LOCATION=%r" % s)
    print("tail_hex=%s" % d[off:off + 32].hex())
    print()

parse(REF, "参照：1.0.0 安装器创建")
parse(MINE, "手工构造")
