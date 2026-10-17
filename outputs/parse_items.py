# -*- coding: utf-8 -*-
"""精确切分 Shell Item 段落，定位可替换的名字段锚点。"""
import struct

CHROME = r"C:\Users\W E N\AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\Google Chrome.lnk"

data = open(CHROME, "rb").read()
flags = struct.unpack_from("<I", data, 20)[0]
off = 76
idlist_size = struct.unpack_from("<H", data, off)[0]
idl = data[off+2 : off+2+idlist_size][:-2]  # 去掉终止符

pos = 0
items = []
while pos < len(idl):
    isize = struct.unpack_from("<H", idl, pos)[0]
    items.append(idl[pos:pos+isize])
    pos += isize

def parse_dir_file_item(item):
    """切分 0x31/0x32 项的段落。返回 dict。"""
    segs = {}
    segs["size"] = item[0:2]
    segs["class"] = item[2:3]
    segs["pad"] = item[3:4]
    segs["fixed8"] = item[4:12]      # 8 字节
    segs["fieldA"] = item[12:14]     # 2 字节（值 16/16/48）
    # ANSI 名域起点：试探 offset 14，若为 05 05 则顺延
    p = 14
    if item[14:16] == b"\x05\x05":
        segs["extra05"] = item[14:16]
        p = 16
    else:
        segs["extra05"] = b""
    # ANSI 名 + null + 补偶
    name_start = p
    n = item.index(b"\x00", p)
    ansi = item[p:n]
    padlen = (n - p + 1) % 2
    ansi_end = n + 1 + padlen
    segs["ansi_name"] = item[name_start:ansi_end]
    # field1 / f2 / f3 / beef
    segs["field1"] = item[ansi_end:ansi_end+2]
    segs["f2"] = item[ansi_end+2:ansi_end+4]
    segs["f3"] = item[ansi_end+4:ansi_end+6]
    segs["beef"] = item[ansi_end+6:ansi_end+8]
    q = ansi_end + 8
    segs["opaque16"] = item[q:q+16]
    segs["zeros12"] = item[q+16:q+28]
    segs["id4"] = item[q+28:q+32]
    segs["utf16_name"] = item[q+32:-2]   # 到 trailing 前
    segs["trailing"] = item[-2:]
    return segs, ansi

for i, it in enumerate(items):
    cls = it[2]
    if cls not in (0x31, 0x32):
        print(f"item[{i}] class=0x{cls:02X} size={len(it)} -> 原样复用")
        continue
    segs, ansi = parse_dir_file_item(it)
    total = sum(len(v) for v in segs.values())
    print(f"item[{i}] class=0x{cls:02X} size={len(it)} (段合计={total})")
    print(f"  fieldA={segs['fieldA'].hex()} extra05={segs['extra05'].hex()} "
          f"ansi={ansi!r}({len(ansi)}) ansi域={len(segs['ansi_name'])}B")
    print(f"  field1={struct.unpack('<H', segs['field1'])[0]} "
          f"f2={struct.unpack('<H', segs['f2'])[0]} "
          f"f3={struct.unpack('<H', segs['f3'])[0]} "
          f"beef={segs['beef'].hex()} trailing={struct.unpack('<H', segs['trailing'])[0]}")
    u = segs["utf16_name"].decode("utf-16-le").rstrip("\x00")
    print(f"  utf16={u!r} 域={len(segs['utf16_name'])}B  id4={segs['id4'].hex()}")
