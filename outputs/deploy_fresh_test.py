# -*- coding: utf-8 -*-
r"""全新重建桌面测试版：清空测试目录 → 复制新发布产物 → 结构校验 → 冒烟启动。

注意（NTFS 大小写不敏感）：发布产物内含 Data/Migrations；应用运行期在
同一目录写 data/library.db（与 Data 在文件系统层是同一目录，属正常行为）。
"""
import ctypes, hashlib, os, shutil, subprocess, sys, time
from ctypes import wintypes

SRC = r"E:/WorkBuddy Ai/2026-10-13-14-53-41/outputs/publish-sc-manual"
DST = r"C:/Users/W E N/Desktop/WEN Sound Library Test"
LNK = r"C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk"
PYENV = r"C:/Users/W E N/.workbuddy-ai/binaries/python/envs/default/Scripts/python.exe"
OUT = os.path.dirname(os.path.abspath(__file__))


def md5(p):
    h = hashlib.md5()
    with open(p, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


print("== 1) 清空桌面测试目录（测试数据，用户真实库在 %LOCALAPPDATA% 不受影响） ==")
removed = 0
for name in os.listdir(DST):
    p = os.path.join(DST, name)
    if os.path.isdir(p):
        shutil.rmtree(p)
    else:
        os.remove(p)
    removed += 1
print("   removed entries:", removed, "| dir now empty:", os.listdir(DST) == [])

print("== 2) 复制新发布产物 ==")
copied = 0
for name in os.listdir(SRC):
    s = os.path.join(SRC, name)
    d = os.path.join(DST, name)
    if os.path.isdir(s):
        shutil.copytree(s, d)
    else:
        shutil.copy2(s, d)
    copied += 1
print("   copied entries:", copied, "| total in DST:", len(os.listdir(DST)))

print("== 3) 结构校验 ==")
exe = os.path.join(DST, "WENSoundLibrary.App.exe")
checks = {
    "exe_exists": os.path.exists(exe),
    "exe_size>10MB": os.path.getsize(exe) > 10 * 1024 * 1024,
    "coreclr_present": os.path.exists(os.path.join(DST, "coreclr.dll")),
    "migrations_present": os.path.isdir(os.path.join(DST, "Data", "Migrations")),
    "no_pdb": not any(n.endswith(".pdb") for n in os.listdir(DST)),
    "data_dir_absent": not os.path.exists(os.path.join(DST, "data", "library.db")),
}
for k, v in checks.items():
    print("   %-22s %s" % (k, "PASS" if v else "FAIL"))
print("   exe md5:", md5(exe)[:12], "size:", os.path.getsize(exe))

print("== 4) 快捷方式校验 ==")
user32 = ctypes.windll.user32
shell32 = ctypes.windll.shell32
r = subprocess.run(["powershell", "-NoProfile", "-Command",
                    "$s=New-Object -ComObject WScript.Shell; "
                    "$l=$s.CreateShortcut('%s'); $l.TargetPath + '|' + $l.Arguments" % LNK],
                   capture_output=True, text=True)
print("   link target:", r.stdout.strip())
target_ok = exe.lower() in r.stdout.lower()
print("   shortcut_points_to_new_exe:", "PASS" if target_ok else "FAIL")

print("== 5) 冒烟启动（经快捷方式，等同双击） ==")


def main_hwnd():
    res = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def ep(h, l):
        if user32.IsWindowVisible(h):
            b = ctypes.create_unicode_buffer(256)
            user32.GetWindowTextW(h, b, 256)
            if b.value.strip() == "WEN Sound Library":
                res.append(h)
        return True

    user32.EnumWindows(ep, 0)
    return res[0] if res else None


os.startfile(LNK)
hw = None
for i in range(30):
    time.sleep(1)
    hw = main_hwnd()
    if hw:
        break
print("   main window:", hw, "(30s 内出现)" if hw else "(未出现 FAIL)")
if hw:
    time.sleep(2)
    # PrintWindow 离屏截图（不抢前台）
    user32c = user32
    gdi32 = ctypes.windll.gdi32
    r = wintypes.RECT()
    user32.GetWindowRect(hw, ctypes.byref(r))
    w, ht = r.right - r.left, r.bottom - r.top
    hdc = user32.GetDC(0)
    mdc = gdi32.CreateCompatibleDC(hdc)
    hbm = gdi32.CreateCompatibleBitmap(hdc, w, ht)
    gdi32.SelectObject(mdc, hbm)
    ok = user32.PrintWindow(hw, mdc, 2)

    class BI(ctypes.Structure):
        _fields_ = [("biSize", wintypes.DWORD), ("biWidth", wintypes.LONG), ("biHeight", wintypes.LONG),
                    ("biPlanes", wintypes.WORD), ("biBitCount", wintypes.WORD), ("biCompression", wintypes.DWORD),
                    ("biSizeImage", wintypes.DWORD), ("biXPelsPerMeter", wintypes.LONG),
                    ("biYPelsPerMeter", wintypes.LONG), ("biClrUsed", wintypes.DWORD),
                    ("biClrImportant", wintypes.DWORD)]

    bi = BI()
    ctypes.memset(ctypes.byref(bi), 0, ctypes.sizeof(bi))
    bi.biSize = ctypes.sizeof(bi)
    bi.biWidth = w
    bi.biHeight = -ht
    bi.biPlanes = 1
    bi.biBitCount = 32
    buf = (ctypes.c_char * (w * 4 * ht))()
    gdi32.GetDIBits(mdc, hbm, 0, ht, buf, ctypes.byref(bi), 0)
    raw = os.path.join(OUT, "_smoke_raw.bin")
    with open(raw, "wb") as f:
        f.write(buf.raw)
    png = os.path.join(OUT, "smoke-manualtest.png")
    subprocess.run([PYENV, "-c",
                    "from PIL import Image;import sys;im=Image.frombytes('RGBA',(%d,%d),open(sys.argv[2],'rb').read()).convert('RGB');im.save(sys.argv[1])"
                    % (w, ht), png, raw], capture_output=True)
    gdi32.DeleteObject(hbm)
    gdi32.DeleteDC(mdc)
    user32.ReleaseDC(0, hdc)
    print("   screenshot:", png, "OK" if os.path.exists(png) else "FAIL")

    # 优雅关闭（WM_CLOSE）
    user32.SendMessageW(hw, 0x0010, 0, 0)
    time.sleep(3)
    alive = subprocess.run(["powershell", "-NoProfile", "-Command",
                            "if (Get-Process -Name WENSoundLibrary.App -ErrorAction SilentlyContinue) {'yes'} else {'no'}"],
                           capture_output=True, text=True).stdout.strip()
    print("   after WM_CLOSE, app alive:", alive)
    # 首启后应已建库
    db = os.path.join(DST, "data", "library.db")
    print("   library.db created on first run:", os.path.exists(db))
    if os.path.exists(db):
        print("   db size:", os.path.getsize(db))

print()
print("FRESH_TEST_DEPLOY_DONE")
