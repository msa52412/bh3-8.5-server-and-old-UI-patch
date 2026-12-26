# -*- coding: utf-8 -*-
"""纯 ctypes 截屏（不依赖 Pillow），输出 24 位 BMP。

用法: python shot.py 输出路径 [窗口标题关键字]
不给标题关键字 = 抓整个虚拟屏幕。
"""
import ctypes
import ctypes.wintypes as wt
import sys

user32 = ctypes.windll.user32
gdi32 = ctypes.windll.gdi32

SRCCOPY = 0x00CC0020
DIB_RGB_COLORS = 0

BI_RGB = 0
HEADER_SIZE = 40


class BITMAPINFOHEADER(ctypes.Structure):
    _fields_ = [
        ("biSize", wt.DWORD),
        ("biWidth", wt.LONG),
        ("biHeight", wt.LONG),
        ("biPlanes", wt.WORD),
        ("biBitCount", wt.WORD),
        ("biCompression", wt.DWORD),
        ("biSizeImage", wt.DWORD),
        ("biXPelsPerMeter", wt.LONG),
        ("biYPelsPerMeter", wt.LONG),
        ("biClrUsed", wt.DWORD),
        ("biClrImportant", wt.DWORD),
    ]


class BITMAPINFO(ctypes.Structure):
    _fields_ = [("bmiHeader", BITMAPINFOHEADER), ("bmiColors", wt.DWORD * 3)]


def find_window(keyword):
    found = []

    @ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)
    def cb(hwnd, _):
        if not user32.IsWindowVisible(hwnd):
            return True
        n = user32.GetWindowTextLengthW(hwnd)
        if n <= 0:
            return True
        buf = ctypes.create_unicode_buffer(n + 1)
        user32.GetWindowTextW(hwnd, buf, n + 1)
        if keyword.lower() in buf.value.lower():
            found.append((hwnd, buf.value))
        return True

    user32.EnumWindows(cb, 0)
    return found[0][0] if found else None


def capture(path, keyword=None):
    if keyword:
        hwnd = find_window(keyword)
        if not hwnd:
            return "window not found: %s" % keyword
        rect = wt.RECT()
        user32.GetWindowRect(hwnd, ctypes.byref(rect))
        x, y = rect.left, rect.top
        w, h = rect.right - rect.left, rect.bottom - rect.top
        use_pw = True
    else:
        hwnd = None
        x = user32.GetSystemMetrics(76)   # SM_XVIRTUALSCREEN
        y = user32.GetSystemMetrics(77)
        w = user32.GetSystemMetrics(78)
        h = user32.GetSystemMetrics(79)
        use_pw = False
    if w <= 0 or h <= 0:
        return "bad rect %dx%d" % (w, h)

    hdc_screen = user32.GetDC(0)
    hdc_mem = gdi32.CreateCompatibleDC(hdc_screen)
    hbmp = gdi32.CreateCompatibleBitmap(hdc_screen, w, h)
    gdi32.SelectObject(hdc_mem, hbmp)
    if use_pw:
        # PW_RENDERFULLCONTENT：窗口被别的窗口挡住也能抓到（D3D 窗口需要这个标志）
        user32.PrintWindow(hwnd, hdc_mem, 2)
    else:
        gdi32.BitBlt(hdc_mem, 0, 0, w, h, hdc_screen, x, y, SRCCOPY)

    bi = BITMAPINFO()
    bi.bmiHeader.biSize = HEADER_SIZE
    bi.bmiHeader.biWidth = w
    bi.bmiHeader.biHeight = h           # 正数 = 自下而上（BMP 标准序）
    bi.bmiHeader.biPlanes = 1
    bi.bmiHeader.biBitCount = 24
    bi.bmiHeader.biCompression = BI_RGB

    stride = (w * 3 + 3) & ~3
    size = stride * h
    buf = ctypes.create_string_buffer(size)
    gdi32.GetDIBits(hdc_mem, hbmp, 0, h, buf, ctypes.byref(bi), DIB_RGB_COLORS)

    with open(path, "wb") as f:
        f.write(b"BM")
        f.write((54 + size).to_bytes(4, "little"))
        f.write(b"\0\0\0\0")
        f.write((54).to_bytes(4, "little"))
        f.write(HEADER_SIZE.to_bytes(4, "little"))
        f.write(w.to_bytes(4, "little", signed=True))
        f.write(h.to_bytes(4, "little", signed=True))
        f.write((1).to_bytes(2, "little"))
        f.write((24).to_bytes(2, "little"))
        f.write(BI_RGB.to_bytes(4, "little"))
        f.write(size.to_bytes(4, "little"))
        f.write((2835).to_bytes(4, "little"))
        f.write((2835).to_bytes(4, "little"))
        f.write((0).to_bytes(4, "little"))
        f.write((0).to_bytes(4, "little"))
        f.write(buf.raw)

    gdi32.DeleteObject(hbmp)
    gdi32.DeleteDC(hdc_mem)
    user32.ReleaseDC(0, hdc_screen)
    return "ok %dx%d" % (w, h)


if __name__ == "__main__":
    out = sys.argv[1]
    kw = sys.argv[2] if len(sys.argv) > 2 else None
    print(capture(out, kw))
