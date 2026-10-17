# -*- coding: utf-8 -*-
"""dump Chrome.lnk 的 Shell Item 原始字节，作为构造模板。"""
import struct

CHROME = r"C:\Users\W E N\AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\Google Chrome.lnk"

data = open(CHROME, "rb").read()
hdr = struct.unpack_from("<I", data, 0)[0]
assert hdr == 0x4C, hex(hdr)
flags = struct.unpack_from("<I", data, 20)[0]
print(f"flags=0x{flags:08X} size={len(data)}")
off = 76
if flags & 0x01:
    idlist_size = struct.unpack_from("<H", data, off)[0]
    print(f"IDList total (excl. size field): {idlist_size}")
    idl = data[off+2 : off+2+idlist_size]
    assert idl[-2:] == b"\x00\x00", "IDList 终止符"
    body = idl[:-2]
    pos = 0
    idx = 0
    while pos < len(body):
        isize = struct.unpack_from("<H", body, pos)[0]
        item = body[pos : pos+isize]
        cls = item[2]
        ansi = item[12:].split(b"\x00")[0]
        print(f"item[{idx}] size={isize} class=0x{cls:02X} off_in_idlist={pos}")
        print("  raw: " + item.hex())
        print(f"  ansi_head={ansi!r} (len={len(ansi)})")
        pos += isize
        idx += 1
