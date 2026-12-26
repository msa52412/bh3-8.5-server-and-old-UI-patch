# -*- coding: utf-8 -*-
"""GM 页面「刻晴 M43 剑气」的线程安全入口（配合 bh3patch.dll K 组 [keqing] patch=1）。

与 app/tools/main_ui_hide.py 同思路：
  - 不在外部进程 OpenProcess/ReadProcessMemory（ACE 保护生效后一律 err=5，原
    keqing_m43_kit.py 就是因为这个失效）；
  - 只往客户端目录写命令文件 app/client/keqing_m43.cmd；
  - 由客户端内 bh3patch.dll 的主线程 200ms 定时器轮询处理：在进程内扫受管堆
    找到 WeaponData 24244 行（slot [1160,2211,2212], prop1 Param1=21.764193），
    把 84 字节改成 kit "wave"（slot1=1159 剑气，slot2/3 清空），写状态文件并写
    bh3patch.log 的 [keqing] 行；主线程内完成，不需要外部读写内存。

用法（gm_hooks.json 的 _keqing-m43-wave / _keqing-m43-status 调的就是这个）：
    python keqing_m43_gm.py --wave     # 开启剑气（需先在客户端打开刻晴 M43 武器详情界面）
    python keqing_m43_gm.py --status   # 只读状态（读 bh3patch 写的状态文件，不扫内存）
"""
import argparse
import ctypes
import ctypes.wintypes as wt
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))          # app\tools
APP = os.path.dirname(HERE)                                # app
CLIENT = os.path.join(APP, "client")                       # app\client（bh3patch.dll 所在）
CMD = os.path.join(CLIENT, "keqing_m43.cmd")
STATE = os.path.join(CLIENT, "keqing_m43_state.txt")
LOG = os.path.join(CLIENT, "bh3patch.log")

for stream in (sys.stdout, sys.stderr):
    try:
        stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass


def bh3_pid():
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


def read_state():
    try:
        txt = open(STATE, "r", encoding="ascii", errors="replace").read().strip()
    except OSError:
        return None
    out = {}
    for tok in txt.split():
        if "=" in tok:
            k, v = tok.split("=", 1)
            out[k] = v
    try:
        return {"pid": int(out.get("pid", "0")), "row": out.get("row", "?"),
                "slot1": int(out.get("slot1", "-1"))}
    except ValueError:
        return None


def log_tail_from(off):
    try:
        with open(LOG, "rb") as f:
            f.seek(off)
            data = f.read()
        txt = data.decode("utf-8", "replace")
        return [l for l in txt.splitlines() if "[keqing]" in l]
    except OSError:
        return []


def do_status():
    pid = bh3_pid()
    if not pid:
        print("未知：BH3.exe 没在运行")
        return 0
    st = read_state()
    if not st or st["pid"] != pid:
        print("未开启：本局还没有打过补丁")
        return 0
    if st["slot1"] == 1159:
        print("已开启：slot1=1159（剑气）  row=%s" % st["row"])
    elif st["slot1"] == 1160:
        print("未开启：slot1=1160（原样）  row=%s" % st["row"])
    else:
        print("未知：slot1=%d 认不出来  row=%s" % (st["slot1"], st["row"]))
    return 0


def do_wave():
    pid = bh3_pid()
    if not pid:
        print("[FAIL] 没有正在运行的 BH3.exe")
        print("       先启动客户端、登录进主界面，打开武器详情界面（刻晴的 M43/24244），再点这个按钮。")
        return 2
    log_off = os.path.getsize(LOG) if os.path.exists(LOG) else 0
    try:
        if os.path.exists(CMD):
            os.remove(CMD)
        tmp = CMD + ".tmp"
        with open(tmp, "w", encoding="ascii") as f:
            f.write("wave\n")
        os.replace(tmp, CMD)
    except OSError as e:
        print("[FAIL] 写命令文件失败：%s（%s）" % (CMD, e))
        return 3

    print("已向客户端(pid=%d) 发送主线程刻晴 M43 剑气命令，等待 bh3patch 处理…" % pid)
    t0 = time.time()
    consumed = False
    while time.time() - t0 < 10.0:
        if not os.path.exists(CMD):
            consumed = True
            break
        time.sleep(0.1)
    lines = log_tail_from(log_off)
    for l in lines:
        print("  " + l.strip())
    if not consumed:
        try:
            if os.path.exists(CMD):
                os.remove(CMD)
        except OSError:
            pass
        if not lines:
            print("[FAIL] 命令 10 秒内未被处理：确认客户端已加载新版 bh3patch.dll"
                  "（bh3patch.log 应有 \"[keqing] ...\" 或 config: keqing[... patch=1]）。")
        else:
            print("[FAIL] 武器表未就绪：请先在客户端打开刻晴 M43 的武器详情界面，再点一次。")
        return 4

    st = read_state()
    if st and st["pid"] == pid and st["slot1"] == 1159:
        print("[ OK ] 已写入 84 字节：slot1 1160 -> 1159（剑气），slot2/3 清空；row=%s" % st["row"])
        print("       进战斗普攻确认剑气；面板没刷新就把刀卸下再装上。关游戏即还原。")
        return 0
    if any("已经是 wave" in l for l in lines):
        print("[ OK ] 已经是这个状态（slot1=1159），不用重复写。")
        return 0
    print("[FAIL] 命令被处理但未确认写入成功，请看上方日志。")
    return 5


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--wave", action="store_true", help="开启刻晴 M43 剑气（写命令文件由 bh3patch 主线程执行）")
    ap.add_argument("--status", action="store_true", help="只读状态")
    a = ap.parse_args()
    if a.status:
        return do_status()
    return do_wave()


if __name__ == "__main__":
    sys.exit(main())
