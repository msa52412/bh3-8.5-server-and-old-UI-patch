# -*- coding: utf-8 -*-
"""GM 面板「困兽关卡(125903)」热 hook 入口。

做什么：
  --arm     在运行中的客户端进程内安装「困兽入口」热补丁（不改静态文件，重启客户端即全部失效）：
            1) LevelPreparePageContext.InitTeam 0x7840CC0 hook：页面初始化时把 ctx+0x278 换成 125903
            2) RequestStageBegin 0x78658D0 hook：点开始时兜底替换 ctx+0x278 为 125903
            3) ApplyStageEffectSetting 0x7C873C0 -> ret（跳过缺失旧配置）
            4) SetNeedAdjustCameraVelocity 0x4695470 -> ret
            5) SetupTeamBuff 0x4EAAAE0 -> ret
            开启后，进入「任意普通关卡进图准备页」（若当前已在准备页，请退回再重进一次）并点开始，
            即会被替换成困兽 125903 入场。
  --disarm  恢复上述站点原始字节（关闭困兽入口，普通关恢复正常）。
  --status  只读：显示本局是否已开启、pid、125903 对象地址。

依赖：客户端启动时已被预注入 bh3rpc.dll（一键启动-客户端.vbs / relaunch.py 都会预注入）。
"""
import argparse
import ctypes
import ctypes.wintypes as wt
import os
import struct
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))          # app\tools
APP = os.path.dirname(HERE)                                # app
CLIENT = os.path.join(APP, "client")
STATE = os.path.join(CLIENT, "actsouls_gm_state.txt")
DLL = os.path.join(HERE, "bin", "bh3rpc.dll")

sys.path.insert(0, os.path.join(HERE, "live"))
sys.path.insert(0, os.path.join(HERE, "lib"))

for stream in (sys.stdout, sys.stderr):
    try:
        stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

# 补丁目标（RVA 相对 UserAssembly 基址；RVA 固定，base 每次进程可变）
RET_PATCHES = [
    ("ApplyStageEffectSetting", 0x7C873C0, bytes.fromhex("415741")),
    ("SetNeedAdjustCameraVelocity", 0x4695470, bytes.fromhex("564883")),
    ("SetupTeamBuff", 0x4EAAAE0, bytes.fromhex("415741")),
]
INITTEAM_RVA = 0x7840CC0
INITTEAM_ORIG19 = bytes.fromhex("5541574156415541545657534881eca8000000")
INITTEAM_ORIG14 = INITTEAM_ORIG19[:14]
# 早期测试残留入口（非必需）；disarm 顺手恢复
PAGE_SETUP_RVA = 0x7841830
PAGE_SETUP_ORIG14 = bytes.fromhex("5541565657534881ec8000000048")
RSB_RVA = 0x78658D0
RSB_ORIG14 = bytes.fromhex("415741564154565755534883ec40")
KCTX = 0x50000D34970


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


def get_agent(pid):
    from bh3rpc import Agent
    try:
        return Agent(dll=DLL, pid=pid)
    except SystemExit as e:
        print("无法连接 bh3rpc：%s" % e)
        return None
    except Exception as e:
        print("无法连接 bh3rpc：%s" % e)
        return None


def read_state():
    try:
        txt = open(STATE, "r", encoding="ascii", errors="replace").read().strip()
    except OSError:
        return {}
    out = {}
    for tok in txt.split():
        if "=" in tok:
            k, v = tok.split("=", 1)
            out[k] = v
    return out


def write_state(d):
    try:
        with open(STATE, "w", encoding="ascii") as f:
            f.write(" ".join("%s=%s" % (k, v) for k, v in d.items()) + "\n")
    except OSError:
        pass


def get_base(a):
    st, lines, _ = a.send("info", timeout=6)
    for l in lines:
        if l.startswith("UserAssembly="):
            return int(l.split("=")[1].split()[0], 16)
    return 0


def is_hooked(cur):
    return cur[:2] == b"\xff\x25" or cur[:1] == b"\xe9"


def disarm(a, base):
    """恢复原始字节（幂等；只恢复当前确实被 hook/改过的站点）。"""
    for name, rva, orig3 in RET_PATCHES:
        va = base + rva
        try:
            cur = a.read(va, 8)
        except Exception:
            continue
        if cur[:3] == b"\x31\xc0\xc3":
            a.write(va, orig3, force=True)
            print("restored %s @ %#x" % (name, va))
    for name, rva, orig14 in [
        ("InitTeam", INITTEAM_RVA, INITTEAM_ORIG14),
        ("PageSetup", PAGE_SETUP_RVA, PAGE_SETUP_ORIG14),
        ("RequestStageBegin", RSB_RVA, RSB_ORIG14),
    ]:
        va = base + rva
        try:
            cur = a.read(va, 16)
        except Exception:
            continue
        if is_hooked(cur):
            a.write(va, orig14, force=True)
            print("restored %s @ %#x" % (name, va))


def scan_target(a):
    """扫描受管堆找到 125903 的 LevelDataItem 对象。"""
    a.send("regions", timeout=15)
    regs = []
    rp = os.path.join(os.path.dirname(DLL), "_rpc", "regions.tsv")
    for l in open(rp, encoding="utf-8", errors="replace"):
        q = l.strip().split("\t")
        if len(q) >= 3 and q[0].startswith("0x"):
            try:
                v = int(q[0], 16); s = int(q[1], 16)
            except Exception:
                continue
            if 0x70000000000 <= v < 0x80000000000 and 0x1000 <= s <= 0x4000000:
                regs.append((v, s))
    pat = struct.pack("<I", 125903)
    items = []
    for v, s in regs:
        st, lines, _ = a.send("find", pat.hex(), 5000, hex(v), hex(s), timeout=15)
        for l in lines:
            if l.startswith("hit="):
                try:
                    h = int(l.split("=")[1], 16)
                except Exception:
                    continue
                if h < 0x10000 or (h - 0xE4) % 8:
                    continue
                b = h - 0xE4
                try:
                    d = a.read(b, 0x140)
                except Exception:
                    continue
                if len(d) < 0x118:
                    continue
                k = struct.unpack_from("<Q", d, 0)[0]
                sid = struct.unpack_from("<I", d, 0xE4)[0]
                typ = struct.unpack_from("<I", d, 0x110)[0]
                if 0x50000000000 <= k < 0x600000000000 and sid == 125903 and typ == 22:
                    items.append(b)
    return items


def install_stub(a, site_va, code):
    cva = a.alloc(0x200)
    a.write(cva, bytes(code))
    a.send("protect", hex(cva), "4096", "rwx")
    st, ls, _ = a.send("hook", hex(site_va), hex(cva))
    return cva, st, ls


def arm(a, base):
    disarm(a, base)
    for name, rva, _orig in RET_PATCHES:
        va = base + rva
        st, ls = a.write(va, b"\x31\xc0\xc3", force=True)
        print("patch %s @ %#x -> %s %s" % (name, va, st, ls[:1]))
    items = scan_target(a)
    if not items:
        print("未找到 125903 的 LevelDataItem：请确认客户端已完整进入主界面后重试。")
        return False
    target = items[0]
    print("125903 LevelDataItem @ %#x" % target)

    # InitTeam 入口 hook（页面初始化阶段替换 ctx+0x278）
    va = base + INITTEAM_RVA
    cur = a.read(va, 24)
    if is_hooked(cur):
        print("InitTeam 已被其它 hook 占用：%s" % cur[:14].hex())
    elif cur[:19] != INITTEAM_ORIG19:
        print("InitTeam 序言不匹配：%s" % cur[:19].hex())
        return False
    else:
        c = bytearray()
        c += b"\x49\xBB" + struct.pack("<Q", KCTX)
        c += b"\x4C\x39\x19"
        c += b"\x75\x11"
        c += b"\x48\xB8" + struct.pack("<Q", target)
        c += b"\x48\x89\x81\x78\x02\x00\x00"
        c += INITTEAM_ORIG19
        c += b"\x48\xB8" + struct.pack("<Q", va + 19)
        c += b"\xFF\xE0"
        cva, st, ls = install_stub(a, va, c)
        print("hook InitTeam @ %#x -> stub %#x (%s)" % (va, cva, st))

    # RequestStageBegin 入口 hook
    va = base + RSB_RVA
    cur = a.read(va, 24)
    if is_hooked(cur):
        print("RequestStageBegin 已被其它 hook 占用：%s" % cur[:14].hex())
    elif cur[:14] != RSB_ORIG14:
        print("RequestStageBegin 序言不匹配：%s" % cur[:14].hex())
        return False
    else:
        c = bytearray()
        c += b"\x48\xB8" + struct.pack("<Q", target)
        c += b"\x48\x89\x81\x78\x02\x00\x00"
        c += RSB_ORIG14
        c += b"\x48\xB8" + struct.pack("<Q", va + 14)
        c += b"\xFF\xE0"
        cva, st, ls = install_stub(a, va, c)
        print("hook RequestStageBegin @ %#x -> stub %#x (%s)" % (va, cva, st))

    write_state({"armed": 1, "pid": a.pid, "base": hex(base), "target": hex(target), "ts": int(time.time())})
    return True


def main():
    ap = argparse.ArgumentParser(description="GM 困兽关卡(125903) 热 hook 入口")
    g = ap.add_mutually_exclusive_group()
    g.add_argument("--arm", action="store_true", help="安装困兽入口热补丁")
    g.add_argument("--disarm", action="store_true", help="恢复原始行为（关闭入口）")
    g.add_argument("--status", action="store_true", help="查看状态")
    args = ap.parse_args()

    pid = bh3_pid()
    if not pid:
        print("未检测到 BH3.exe 在运行：请先启动客户端进入主界面。")
        return 2

    if args.status:
        stt = read_state()
        alive = (str(pid) == stt.get("pid"))
        print("BH3.exe pid=%d；状态文件：%s" % (pid, stt or "无"))
        if alive and stt.get("armed") == "1":
            print("本局已开启困兽入口（target=%s）。进入任意普通关卡准备页点开始即可进困兽。" % stt.get("target"))
        else:
            print("本局未开启困兽入口（或在重启客户端后失效，需要重新点「开启」）。")
        return 0

    a = get_agent(pid)
    if a is None:
        return 3
    base = get_base(a)
    if not base:
        print("读取 UserAssembly 基址失败（bh3rpc 未就绪）。")
        return 3

    if args.disarm:
        disarm(a, base)
        stt = read_state()
        stt["armed"] = 0
        write_state(stt)
        print("已关闭困兽入口：后续普通关卡恢复原关卡。")
        return 0

    if args.arm:
        ok = arm(a, base)
        if not ok:
            return 4
        write_ok = True
        print("已开启困兽入口热补丁！（关卡入口挂载在主线 1-1）")
        print("使用方式：进入「主线 1-1 的进图准备页」（若当前已停在主线1-1准备页，请退回再重进一次）→ 点「开始」→ 进入困兽(125903)。")
        print("关闭方式：重新运行本脚本 --disarm，或重启客户端。")
        return 0

    ap.print_help()
    return 0


if __name__ == "__main__":
    sys.exit(main())
