# -*- coding: utf-8 -*-
"""往指定进程的控制台输入缓冲区塞一行命令。

KianaBH 的 GM 指令只从「它自己的控制台」读键盘（Console.ReadKey），
没有 HTTP/文件入口。这里用 WriteConsoleInputW 直接把按键事件写进那个
控制台的输入队列，等价于有人手打了一行然后回车。

用法：
    python console_send.py <pid> "valk add -1 l80 s5 @100001" ["下一条" ...]
"""

import ctypes
import sys
import time
from ctypes import wintypes

k32 = ctypes.WinDLL("kernel32", use_last_error=True)

ATTACH_PARENT_PROCESS = -1
KEY_EVENT = 0x0001
VK_RETURN = 0x0D


class CHAR_UNION(ctypes.Union):
    _fields_ = [("UnicodeChar", wintypes.WCHAR), ("AsciiChar", ctypes.c_char)]


class KEY_EVENT_RECORD(ctypes.Structure):
    _fields_ = [
        ("bKeyDown", wintypes.BOOL),
        ("wRepeatCount", wintypes.WORD),
        ("wVirtualKeyCode", wintypes.WORD),
        ("wVirtualScanCode", wintypes.WORD),
        ("uChar", CHAR_UNION),
        ("dwControlKeyState", wintypes.DWORD),
    ]


class EVENT_UNION(ctypes.Union):
    _fields_ = [("KeyEvent", KEY_EVENT_RECORD)]


class INPUT_RECORD(ctypes.Structure):
    _fields_ = [("EventType", wintypes.WORD), ("Event", EVENT_UNION)]


def _rec(ch, vk=0, down=True):
    r = INPUT_RECORD()
    r.EventType = KEY_EVENT
    k = r.Event.KeyEvent
    k.bKeyDown = down
    k.wRepeatCount = 1
    k.wVirtualKeyCode = vk
    k.wVirtualScanCode = 0
    k.uChar.UnicodeChar = ch
    k.dwControlKeyState = 0
    return r


def _conin():
    """打开「当前已附加的控制台」的输入缓冲。GetStdHandle 在 AttachConsole 后
    可能还是旧的无效句柄（ERROR_INVALID_HANDLE），所以直接开 CONIN$。"""
    k32.CreateFileW.restype = wintypes.HANDLE
    h = k32.CreateFileW("CONIN$", 0xC0000000, 3, None, 3, 0, None)
    if h in (None, wintypes.HANDLE(-1).value, -1):
        raise OSError(ctypes.get_last_error(), "open CONIN$ failed")
    return h


def send_line(text, handle=None):
    recs = []
    for ch in text:
        recs.append(_rec(ch, 0, True))
        recs.append(_rec(ch, 0, False))
    recs.append(_rec("\r", VK_RETURN, True))
    recs.append(_rec("\r", VK_RETURN, False))
    arr = (INPUT_RECORD * len(recs))(*recs)
    written = wintypes.DWORD(0)
    h = handle if handle is not None else _conin()
    ok = k32.WriteConsoleInputW(h, arr, len(recs), ctypes.byref(written))
    if not ok:
        raise OSError(ctypes.get_last_error(), "WriteConsoleInputW failed")
    return written.value


def main():
    if len(sys.argv) < 3:
        print("usage: console_send.py <pid> <cmd> [cmd ...]")
        return 2
    pid = int(sys.argv[1])
    cmds = sys.argv[2:]

    k32.FreeConsole()
    if not k32.AttachConsole(pid):
        print("AttachConsole(%d) failed: %s" % (pid, ctypes.get_last_error()))
        return 1
    try:
        h = _conin()
        for c in cmds:
            n = send_line(c, h)
            print("sent (%d events): %s" % (n, c))
            time.sleep(0.8)
        k32.CloseHandle(h)
    finally:
        k32.FreeConsole()
    return 0


if __name__ == "__main__":
    sys.exit(main())
