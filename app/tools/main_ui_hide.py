# -*- coding: utf-8 -*-
"""主界面一键隐藏全部 2D UI（保留飘舞樱花特效与人物模型）—— 线程安全版。

实现方式：
  本脚本不直接调用任何 Unity API，只往客户端目录写一个命令文件
  `app/client/main_ui_hide.cmd`；由客户端内已加载的 bh3patch.dll（M 组 [mainui]）
  在 Unity 主线程的 `BaseMonoCanvas.Update` hook 里轮询到该文件后，扫描受管堆找到
  MainPageContext(klass 0x50000D30EC0) 与 PlayerStatusWidgetContext(klass 0x50000D525B8)
  两个实例的视图根 GameObject，并调用 GameObject.SetActive(false) 隐藏它们。
  因此不会出现"在 bh3rpc 工作线程调 Unity API"导致的偶发崩溃。

命令文件约定（bh3patch.c M 组）：
  - 内容以 s/S 开头 = 恢复显示（show，仅供本地调试 / 手动恢复用，GM 页面不提供该入口）
  - 其它（如 hide）= 隐藏
  - bh3patch 处理完成后删除文件；若主界面尚未加载完成则继续重试，15 秒后放弃。

用法：
    python main_ui_hide.py --hide     # 隐藏（GM 页面 hook 调用的就是这条）
    python main_ui_hide.py --show     # 恢复（本地手动用，GM 页面不注册）
"""
import argparse
import ctypes
import ctypes.wintypes as wt
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))          # app\tools
APP = os.path.dirname(HERE)                                # app
CLIENT = os.path.join(APP, "client")                       # app\client（bh3patch.dll 所在目录）
CMD = os.path.join(CLIENT, "main_ui_hide.cmd")
LOG = os.path.join(CLIENT, "bh3patch.log")

for stream in (sys.stdout, sys.stderr):
    try:
        stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass


def bh3_running():
    """用 Toolhelp 判断 BH3.exe 是否在运行。"""
    try:
        k32 = ctypes.windll.kernel32
        k32.CreateToolhelp32Snapshot.restype = wt.HANDLE
        k32.CreateToolhelp32Snapshot.argtypes = [wt.DWORD, wt.DWORD]
        class PROCESSENTRY32W(ctypes.Structure):
            _fields_ = [
                ("dwSize", wt.DWORD), ("cntUsage", wt.DWORD), ("th32ProcessID", wt.DWORD),
                ("th32DefaultHeapID", ctypes.POINTER(ctypes.c_ulong)), ("th32ModuleID", wt.DWORD),
                ("cntThreads", wt.DWORD), ("th32ParentProcessID", wt.DWORD),
                ("pcPriClassBase", ctypes.c_long), ("dwFlags", wt.DWORD),
                ("szExeFile", ctypes.c_wchar * 260),
            ]
        snap = k32.CreateToolhelp32Snapshot(0x2, 0)
        if snap == wt.HANDLE(-1).value or not snap:
            return None
        try:
            pe = PROCESSENTRY32W()
            pe.dwSize = ctypes.sizeof(PROCESSENTRY32W)
            if k32.Process32FirstW(snap, ctypes.byref(pe)):
                while True:
                    if pe.szExeFile.lower() == "bh3.exe":
                        return pe.th32ProcessID
                    if not k32.Process32NextW(snap, ctypes.byref(pe)):
                        break
        finally:
            k32.CloseHandle(snap)
    except Exception:
        return None
    return None


def read_log_tail_from(off):
    try:
        with open(LOG, "rb") as f:
            f.seek(off)
            data = f.read()
        txt = data.decode("utf-8", "replace")
        return [l for l in txt.splitlines() if "[mainui]" in l]
    except OSError:
        return []


def main():
    ap = argparse.ArgumentParser(description="主界面一键隐藏全部 2D UI（线程安全：经 bh3patch 主线程执行）")
    g = ap.add_mutually_exclusive_group()
    g.add_argument("--hide", action="store_true", help="隐藏主界面全部 UI（默认）")
    g.add_argument("--show", action="store_true", help="恢复显示（本地调试用）")
    args = ap.parse_args()
    hide = not args.show

    pid = bh3_running()
    if not pid:
        print("未检测到 BH3.exe 在运行：请先启动游戏并进入主界面，再点此按钮。")
        return 2
    if not os.path.isdir(CLIENT):
        print("找不到客户端目录：%s" % CLIENT)
        return 2

    # 记录日志当前末尾，便于只取本次命令产生的行
    log_off = os.path.getsize(LOG) if os.path.exists(LOG) else 0

    try:
        if os.path.exists(CMD):
            os.remove(CMD)
        tmp = CMD + ".tmp"
        with open(tmp, "w", encoding="ascii") as f:
            f.write("hide\n" if hide else "show\n")
        os.replace(tmp, CMD)
    except OSError as e:
        print("写命令文件失败：%s（%s）" % (CMD, e))
        return 3

    action = "隐藏" if hide else "恢复"
    print("已向客户端(pid=%d) 发送主线程%s UI 命令，等待 bh3patch 处理…" % (pid, action))

    t0 = time.time()
    consumed = False
    while time.time() - t0 < 8.0:
        if not os.path.exists(CMD):
            consumed = True
            break
        time.sleep(0.1)

    lines = read_log_tail_from(log_off)
    for l in lines:
        print("  " + l.strip())

    if not consumed:
        try:
            if os.path.exists(CMD):
                os.remove(CMD)
        except OSError:
            pass
        # 补一次当前日志提示
        if not lines:
            print("命令 8 秒内未被处理：请确认客户端已加载新版 bh3patch.dll（bh3patch.log 应有 "
                  "\"[mainui] install hook CanvasUpdate=1\"），且 bh3patch.ini 有 [mainui] enabled=1。")
        else:
            print("命令文件已处理但 8 秒内未完成（可能主界面尚未就绪）。")
        return 4

    print("完成：主线程已处理%s UI 命令。" % action)
    return 0


if __name__ == "__main__":
    sys.exit(main())
