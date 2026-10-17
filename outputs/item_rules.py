# -*- coding: utf-8 -*-
"""程序化验证 shell item 构造规则：用全部样本确定 field1 与 trailing 的确切语义。"""
import struct

SAMPLES = []

def load_items(path):
    d = open(path, "rb").read()
    flags, = struct.unpack_from("<I", d, 20)
    if not (flags & 0x01):
        return []
    off = 76
    idl_size, = struct.unpack_from("<H", d, off)
    p = off + 2
    end = off + 2 + idl_size
    items = []
    while p + 2 <= end:
        isize, = struct.unpack_from("<H", d, p)
        if isize == 0:
            break
        items.append(d[p:p + isize])
        p += isize
    return items

CHROME = load_items(r"C:\Users\W E N\AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\Google Chrome.lnk")
ANTIG = load_items(r"C:\Users\W E N\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Antigravity.lnk")

def analyze(items, names):
    for item, nm in zip(items, names):
        data = item[2:]  # 去 size 前缀
        size = len(data)
        cls = data[0]
        if cls not in (0x31, 0x32):
            print("  [skip non-file item] %s class=0x%02X" % (nm, cls))
            continue
        # ANSI 名：12 字节头后，找双 null
        i = 12
        j = data.index(b"\x00\x00", i)
        ansi = data[i:j]
        name_field = j + 2 - i  # 含双 null
        # field1 位置
        f1_pos = 12 + name_field
        f1, = struct.unpack_from("<H", data, f1_pos)
        f2, = struct.unpack_from("<H", data, f1_pos + 2)
        f3, = struct.unpack_from("<H", data, f1_pos + 4)
        beef = data[f1_pos + 6:f1_pos + 8]
        # 尾部 2 字节
        trailing, = struct.unpack_from("<H", data, size - 2)
        # UTF-16 名：倒数第 4 字节起往前找... 直接取尾部前
        # UTF-16 名结尾 = size - 2（trailing 前），起点未知，用双 null 定位
        # 简化：trailing 前的 UTF-16 名以 00 00 结尾
        # 计算：item_end - f1_pos
        remain_calc = size - f1_pos
        # 尾部公式候选
        c_ansi16 = len(ansi) + 16
        c_utf16_8 = None
        # UTF-16 名长度：从 ID（尾部前）往回数不可靠，用总长反推：
        # 尾部位置 size-2，UTF-16 名+null 在其前，长度 = (size-2) - utf16_start
        # utf16_start = f1_pos + 6 + 8 + 16 + 12 + 4  （BEEF后 8+16+12+4 = 40）
        u_start = f1_pos + 6 + 40
        u_len_bytes = (size - 2) - u_start
        c_utf16_8 = u_len_bytes + 8
        print("  %-22s cls=0x%02X ansi=%-14r(%d) f1=%-3d f2=%d f3=%d beef=%s" % (
            nm, cls, ansi, len(ansi), f1, f2, f3, beef.hex()))
        print("      size=%d f1_pos=%d  size-f1_pos=%d  match_f1=%s" % (
            size, f1_pos, remain_calc, f1 == remain_calc))
        print("      trailing=%d  ansi+16=%d(%s)  utf16bytes+8=%d(%s)  u_start=%d u_len=%d" % (
            trailing, c_ansi16, trailing == c_ansi16, c_utf16_8, trailing == c_utf16_8, u_start, u_len_bytes))

print("===== Chrome 样本 =====")
analyze(CHROME, ["Computer(skip)", "C:(skip)", "Program Files", "Google", "Chrome", "Application", "chrome.exe"])
print()
print("===== Antigravity 样本 =====")
analyze(ANTIG, ["item0(skip)", "item1(skip)", "Local", "Programs", "Antigravity", "Antigravity.exe"])
