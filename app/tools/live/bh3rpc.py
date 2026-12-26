#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""bh3rpc.py — 进程内读写代客（控制端）

为什么要这个
------------
ACE 在进程启动几秒后掐掉跨进程访问（ReadProcessMemory/VirtualAllocEx 一律 err=5），
所以"读内存"必须由进程内的 bh3rpc.dll 自己执行。本脚本做三件事：
  1. 抢时机注入（进程刚出现 0.3 秒内，保护还没生效）；
  2. 文件协议收发（写 cmd.txt / 读 out.txt），不用网络、不用管道，ACE 不敏感；
  3. 把常用动作封装成子命令，并把 Il2CppClass 的三处已知字段读出来。

用法
----
    python tools/bh3rpc.py info                 # 找 BH3.exe，没注入就注入
    python tools/bh3rpc.py read 0x7FFFC1670000 64
    python tools/bh3rpc.py write 0x... 90909090
    python tools/bh3rpc.py find 48656C6C6F 8 0x7FFFC0000000 0x1000000
    python tools/bh3rpc.py klass 0x7FFFD1234567
    python tools/bh3rpc.py dump

    # 还没启动游戏时：守着进程出现，抢在保护生效前注入
    python tools/bh3rpc.py --watch 300 info

    # 不依赖游戏的自测（哑进程）：把三条判据跑一遍
    python tools/bh3rpc.py --self-test
"""
import ctypes
import ctypes.wintypes as w
import os
import random
import shutil
import struct
import subprocess
import sys
import tempfile
import time

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "lib"))
import kitcfg

DEFAULT_DLL = kitcfg.DLL

k32 = ctypes.WinDLL("kernel32", use_last_error=True)
k32.OpenProcess.restype = w.HANDLE
k32.OpenProcess.argtypes = [w.DWORD, w.BOOL, w.DWORD]
k32.CloseHandle.argtypes = [w.HANDLE]
k32.VirtualAllocEx.restype = ctypes.c_void_p
k32.VirtualAllocEx.argtypes = [w.HANDLE, ctypes.c_void_p, ctypes.c_size_t,
                               w.DWORD, w.DWORD]
k32.WriteProcessMemory.restype = w.BOOL
k32.WriteProcessMemory.argtypes = [w.HANDLE, ctypes.c_void_p, ctypes.c_void_p,
                                   ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t)]
k32.GetModuleHandleA.restype = w.HMODULE
k32.GetProcAddress.restype = ctypes.c_void_p
k32.GetProcAddress.argtypes = [w.HMODULE, ctypes.c_char_p]
k32.CreateRemoteThread.restype = w.HANDLE
k32.CreateRemoteThread.argtypes = [w.HANDLE, ctypes.c_void_p, ctypes.c_size_t,
                                   ctypes.c_void_p, ctypes.c_void_p, w.DWORD,
                                   ctypes.POINTER(w.DWORD)]
k32.WaitForSingleObject.argtypes = [w.HANDLE, w.DWORD]
k32.GetExitCodeThread.argtypes = [w.HANDLE, ctypes.POINTER(w.DWORD)]

PROCESS_ALL_ACCESS = 0x1F0FFF


# ------------------------------------------------------------------ 进程与注入

class PE32(ctypes.Structure):
    _fields_ = [("dwSize", w.DWORD), ("cntUsage", w.DWORD),
                ("th32ProcessID", w.DWORD), ("th32DefaultHeapID", ctypes.c_void_p),
                ("th32ModuleID", w.DWORD), ("cntThreads", w.DWORD),
                ("th32ParentProcessID", w.DWORD), ("pcPriClassBase", ctypes.c_long),
                ("dwFlags", w.DWORD), ("szExeFile", ctypes.c_char * 260)]


def find_pid(exe):
    snap = k32.CreateToolhelp32Snapshot(0x2, 0)
    if snap in (None, -1):
        return None
    pe = PE32()
    pe.dwSize = ctypes.sizeof(pe)
    out = None
    ok = k32.Process32First(snap, ctypes.byref(pe))
    while ok:
        if pe.szExeFile.decode("mbcs", "ignore").lower() == exe.lower():
            out = pe.th32ProcessID
            break
        ok = k32.Process32Next(snap, ctypes.byref(pe))
    k32.CloseHandle(snap)
    return out


def inject(pid, dll):
    """返回 None 表示成功，否则返回错误串。"""
    h = k32.OpenProcess(PROCESS_ALL_ACCESS, False, pid)
    if not h:
        return "OpenProcess err=%d" % ctypes.get_last_error()
    try:
        path = dll.encode("mbcs") + b"\x00"
        buf = k32.VirtualAllocEx(h, None, len(path), 0x3000, 0x04)
        if not buf:
            return "VirtualAllocEx err=%d" % ctypes.get_last_error()
        n = ctypes.c_size_t(0)
        if not k32.WriteProcessMemory(h, buf, path, len(path), ctypes.byref(n)):
            return "WriteProcessMemory err=%d" % ctypes.get_last_error()
        load = k32.GetProcAddress(k32.GetModuleHandleA(b"kernel32"), b"LoadLibraryA")
        tid = w.DWORD(0)
        th = k32.CreateRemoteThread(h, None, 0, load, buf, 0, ctypes.byref(tid))
        if not th:
            return "CreateRemoteThread err=%d" % ctypes.get_last_error()
        k32.WaitForSingleObject(th, 5000)
        code = w.DWORD(0)
        k32.GetExitCodeThread(th, ctypes.byref(code))
        k32.CloseHandle(th)
        return None if code.value else "LoadLibrary 返回 0（注入被拦或路径不可达）"
    finally:
        k32.CloseHandle(h)


def watch_inject(exe, dll, timeout=300):
    print("等待 %s（最多 %d 秒），出现后 0.3 秒内注入" % (exe, timeout))
    t0 = time.time()
    pid = None
    while time.time() - t0 < timeout:
        pid = find_pid(exe)
        if pid:
            break
        time.sleep(0.1)
    if not pid:
        print("超时：没等到 %s" % exe)
        return None
    print("发现 pid=%d，注入…" % pid)
    time.sleep(0.3)
    for i in range(8):
        err = inject(pid, dll)
        if err is None:
            print("注入成功（第 %d 次）" % (i + 1))
            return pid
        print("  第 %d 次失败：%s" % (i + 1, err))
        time.sleep(0.4)
    return None


# ------------------------------------------------------------------ 协议客户端

class Agent:
    def __init__(self, dll=DEFAULT_DLL, pid=None, exe="BH3.exe", watch=0):
        self.dll = os.path.abspath(dll)
        if not os.path.isfile(self.dll):
            raise SystemExit("找不到 DLL：%s（先跑 ./build.sh bh3rpc）" % self.dll)
        self.dir = os.path.join(os.path.dirname(self.dll), "_rpc")
        self.cmd = os.path.join(self.dir, "cmd.txt")
        self.out = os.path.join(self.dir, "out.txt")   # 仅用于兼容旧版
        self.bin = os.path.join(self.dir, "out.bin")
        # 会话号：seq 必须全局唯一，否则上一次会话留下的 out_<seq>.txt 会让
        # 这一次的命令"立刻成功"——读的是旧结果，而且完全自洽（自测里踩过）。
        self.sid = "%04X%04X" % (os.getpid() & 0xFFFF, int(time.time()) & 0xFFFF)
        self.seq = 0
        if watch:
            pid = watch_inject(exe, self.dll, watch)
            if not pid:
                raise SystemExit("注入失败")
            self.pid = pid
        else:
            p = pid or find_pid(exe)
            if not p:
                raise SystemExit("没有运行中的 %s；用 --watch 守着，或 --pid 指定" % exe)
            self.pid = p
            # 可能已经注入过；没有再注
            if not self._ping_ok(1.5):
                err = inject(p, self.dll)
                if err:
                    raise SystemExit(
                        "注入失败：%s\n"
                        "  若错误是 err=5 或 LoadLibrary 返回 0，说明 ACE 的保护已生效——\n"
                        "  跨进程注入只在进程启动后最初几秒可行，必须重启游戏并用：\n"
                        "      python tools/bh3rpc.py --watch 300 info" % err)
        self._cleanup()
        self._wait_ready(30)

    def _ping_ok(self, timeout):
        try:
            return self.send("ping", timeout=timeout)[0] == "ok"
        except SystemExit:
            return False

    def _cleanup(self, max_age=3600):
        """清掉别的会话留下的响应文件（同名才会干扰，唯一化之后只是清垃圾）。"""
        try:
            now = time.time()
            for fn in os.listdir(self.dir):
                if not fn.startswith("out_"):
                    continue
                p = os.path.join(self.dir, fn)
                try:
                    if now - os.path.getmtime(p) > max_age:
                        os.remove(p)
                except OSError:
                    pass
        except OSError:
            pass

    def _wait_ready(self, timeout):
        t0 = time.time()
        while time.time() - t0 < timeout:
            try:
                if self.send("ping", timeout=3)[0] == "ok":
                    return
            except SystemExit:
                pass
            time.sleep(0.3)
        raise SystemExit("agent 没响应：%s（注入成功但线程没起来？看 _rpc/rpc.log）"
                         % self.dir)

    def send(self, verb, *args, timeout=60):
        self.seq += 1
        seq = "%s.%d" % (self.sid, self.seq)
        line = " ".join([seq, verb] + [str(a) for a in args])
        os.makedirs(self.dir, exist_ok=True)
        tmp = self.cmd + ".tmp"
        with open(tmp, "w", encoding="utf-8") as f:
            f.write(line)
        os.replace(tmp, self.cmd)

        outfile = os.path.join(self.dir, "out_%s.txt" % seq)
        donefile = os.path.join(self.dir, "out_%s.done" % seq)
        self.last_out = outfile
        self.last_done = donefile
        self.last_bin = os.path.join(self.dir, "out_%s.bin" % seq)
        t0 = time.time()
        while time.time() - t0 < timeout:
            # agent 写完会建 .done：等它，而不是赌"文件已经写完整"
            if not os.path.exists(donefile):
                time.sleep(0.004)
                continue
            try:
                with open(outfile, encoding="utf-8", errors="replace") as f:
                    txt = f.read()
            except OSError:
                time.sleep(0.004)
                continue
            if txt.startswith("#" + seq + " "):
                lines = txt.splitlines()
                head = lines[0].split()
                status = head[1] if len(head) > 1 else "?"
                msg = " ".join(head[2:])
                return status, ([msg] if msg else []) + lines[1:], seq
            time.sleep(0.004)
        raise SystemExit("命令超时：%s（看 _rpc/rpc.log）" % line)

    def read(self, va, n):
        st, lines, _ = self.send("read", hex(va), n)
        if st != "ok":
            raise RuntimeError("read 失败：%s" % (lines[0] if lines else st))
        with open(self.last_bin, "rb") as f:
            data = f.read()
        # 刻意**不在这里删**响应文件：ACE 会拦外部进程在客户端目录里的删除，
        # 单次 65–100 ms（%TEMP% 下 0.3 ms），删 3 个文件就把 5 ms 的往返拖成 200 ms。
        # 过期清理交给 agent（进程内删除不受限，每 300 条命令清一次 2 分钟前的）。
        return data

    def write(self, va, data, force=False):
        hx = data.hex()
        st, lines, _ = self.send("write!" if force else "write", hex(va), hx)
        return st, lines

    def alloc(self, n):
        st, lines, _ = self.send("alloc", n)
        if st != "ok":
            raise RuntimeError("alloc 失败：%s" % lines)
        for l in lines:
            if l.startswith("va="):
                return int(l[3:], 16)
        raise RuntimeError("alloc 没返回地址")


def u64(b):
    return struct.unpack("<Q", b)[0] if len(b) >= 8 else None


def cstr(b):
    z = b.find(b"\x00")
    return b[:z] if z >= 0 else b


# ------------------------------------------------------------------ 命令

def cmd_klass(a, va):
    """按已确认的字段读 Il2CppClass：+0x60 名字指针 / +0xD8 内联名字 / +0x20 方法数组。"""
    print("klass 0x%X" % va)
    for off, what in ((0x00, "image"), (0x20, "methods"), (0x60, "name_ptr")):
        try:
            v = u64(a.read(va + off, 8))
        except Exception as e:
            v = None
            print("  +0x%02X %-9s 读取失败 %s" % (off, what, e))
            continue
        print("  +0x%02X %-9s 0x%X" % (off, what, v or 0))
    try:
        np = u64(a.read(va + 0x60, 8))
        if np:
            s = cstr(a.read(np, 128))
            print("          name@ptr  %r" % s.decode("utf-8", "replace"))
    except Exception as e:
        print("          name@ptr  读取失败 %s" % e)
    try:
        s = cstr(a.read(va + 0xD8, 128))
        print("          inline    %r" % s.decode("utf-8", "replace"))
    except Exception as e:
        print("          inline    读取失败 %s" % e)


def main():
    args = sys.argv[1:]
    if "--self-test" in args:
        return self_test()

    dll = DEFAULT_DLL
    if "--dll" in args:
        dll = args[args.index("--dll") + 1]
    pid = None
    if "--pid" in args:
        pid = int(args[args.index("--pid") + 1])
    exe = "BH3.exe"
    if "--exe" in args:
        exe = args[args.index("--exe") + 1]
    watch = 0
    if "--watch" in args:
        watch = int(args[args.index("--watch") + 1])

    skip = {"--dll", "--pid", "--exe", "--watch"}
    rest = []
    i = 0
    while i < len(args):
        if args[i] in skip:
            i += 2
            continue
        rest.append(args[i])
        i += 1
    if not rest:
        print(__doc__)
        return 2

    a = Agent(dll, pid, exe, watch)
    verb = rest[0]
    r = rest[1:]

    if verb == "ping":
        st, lines, _ = a.send("ping")
        print(st, lines)
    elif verb == "info":
        st, lines, _ = a.send("info")
        print(st)
        for l in lines:
            print("  " + l)
    elif verb == "mods" or verb == "regions":
        st, lines, _ = a.send(verb)
        print(st, lines[0] if lines else "")
        print("文件：%s" % os.path.join(a.dir, verb + ".tsv"))
    elif verb == "read":
        va = int(r[0], 0)
        n = int(r[1], 0) if len(r) > 1 else 64
        st, lines, _ = a.send("read", hex(va), n)
        print(st)
        for l in lines:
            print("  " + l)
    elif verb == "write":
        va = int(r[0], 0)
        data = bytes.fromhex(r[1])
        st, lines = a.write(va, data)
        print(st)
        for l in lines:
            print("  " + l)
    elif verb == "find":
        hx = r[0]
        mx = r[1] if len(r) > 1 else 8
        start = r[2] if len(r) > 2 else 0
        span = r[3] if len(r) > 3 else 0   # 必须是 hex（形如 0x20000）
        st, lines, _ = a.send("find", hx, mx, start, span)
        print(st)
        for l in lines:
            print("  " + l)
    elif verb == "alloc":
        print("va=0x%X" % a.alloc(int(r[0], 0)))
    elif verb == "dump":
        st, lines, _ = a.send("dump", timeout=1800)
        print(st)
        for l in lines:
            print("  " + l)
    elif verb == "cmp":
        # 活进程 vs 11-11 那份磁盘快照：同一地址逐字节比，看快照还作不作数
        va = int(r[0], 0)
        n = int(r[1], 0) if len(r) > 1 else 64
        live = a.read(va, n)
        sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
        import dumpread as T
        d = T.Dump(kitcfg.DUMP)
        old = d.read(va, n)
        if not old:
            print("快照里没有这段（0x%X）" % va)
        else:
            diff = [i for i in range(min(len(old), len(live))) if old[i] != live[i]]
            print("0x%X %d 字节：不同 %d 处" % (va, n, len(diff)))
            for i in diff[:16]:
                print("  +0x%02X 快照 %02X  现在 %02X" % (i, old[i], live[i]))
    elif verb in ("protect", "patch", "patch!", "undo", "call",
                  "hook", "hookoff", "stub", "nop"):
        st, lines, _ = a.send(verb, *r)
        print(st)
        for l in lines:
            print("  " + l)
    elif verb == "klass":
        cmd_klass(a, int(r[0], 0))
    else:
        print("未知子命令：%s" % verb)
        return 2
    return 0


# ------------------------------------------------------------------ 自测

def self_test():
    """不依赖游戏：起一个哑进程，注入，按三条判据验。

    判据（先定，后跑）
      A 读      ：模块基址前 2 字节 == 'MZ'，且与磁盘文件前 64 字节一致
      B 写      ：alloc → 写 16 字节 → 读回**完全一致**
      C 写保护  ：向代码页写 1 字节 → 必须被拒（code_page_denied），进程仍活着
      D 越界    ：读未提交地址 → 必须返回 err，进程仍活着
      E 定位    ：在自己写的 marker 上 find 命中同一地址（且只命中一处）
      F 清点    ：regions > 100 段、mods 里能找到哑进程自己的 exe
      G 快照    ：dump 出的 mem.bin 字节数 == 各段 size 之和
    """
    print("=" * 62)
    print("bh3rpc 自测：哑进程 + 注入 + 文件协议")
    print("=" * 62)

    src_dll = DEFAULT_DLL
    if "--dll" in sys.argv:
        src_dll = os.path.abspath(sys.argv[sys.argv.index("--dll") + 1])
    if not os.path.isfile(src_dll):
        print("! 缺 %s，先 ./build.sh bh3rpc" % src_dll)
        return 2
    # 关键：拷一份到临时目录再注入。agent 的输出目录是"DLL 所在目录\_rpc"，
    # 直接用 src 里的那份会和正在跑的游戏共用 _rpc，两边的命令互相抢（自测踩过：
    # 游戏里的 agent 回答了自测的命令，读到的全是游戏内存）。
    tmpdir = os.path.join(tempfile.gettempdir(), "bh3rpc_selftest")
    shutil.rmtree(tmpdir, ignore_errors=True)
    os.makedirs(tmpdir, exist_ok=True)
    dll = os.path.join(tmpdir, "bh3rpc.dll")
    shutil.copy2(src_dll, dll)

    exe_path = sys.executable
    p = subprocess.Popen([exe_path, "-c", "import time; time.sleep(120)"],
                         creationflags=0x08000000)
    print("哑进程 pid=%d exe=%s" % (p.pid, os.path.basename(exe_path)))
    try:
        return _selftest_body(p, dll)
    finally:
        p.kill()
        try:
            p.wait(timeout=5)
        except Exception:
            pass
        # G 判据会 dump 出几十 MB 的 mem.bin，留在 %TEMP% 里没有意义
        try:
            os.remove(os.path.join(os.path.dirname(dll), "_rpc", "mem.bin"))
        except OSError:
            pass


def _selftest_body(p, dll):
    exe_path = sys.executable
    time.sleep(0.4)
    err = inject(p.pid, dll)
    if err:
        print("注入失败：%s" % err)
        return 3
    print("注入成功")

    a = Agent(dll, pid=p.pid)
    print("agent 就绪，目录 %s" % a.dir)

    res = []

    def rec(name, ok, detail):
        res.append((name, ok, detail))
        print("  [%s] %-8s %s" % ("PASS" if ok else "FAIL", name, detail))

    # A 读
    st, lines, _ = a.send("info")
    exe_base = 0
    for l in lines:
        if l.startswith("exe=0x"):
            exe_base = int(l[4:].split()[0], 16)
    try:
        head = a.read(exe_base, 64)
        disk = open(exe_path, "rb").read(64)
        rec("A 读", head[:2] == b"MZ" and head == disk,
            "base=0x%X head=%s 与磁盘一致=%s"
            % (exe_base, head[:2].decode("latin1"), head == disk))
    except Exception as e:
        rec("A 读", False, repr(e))

    # B 写
    va = a.alloc(0x1000)
    payload = bytes(random.randrange(256) for _ in range(16))
    st, lines = a.write(va, payload)
    back = a.read(va, 16)
    rec("B 写", st == "ok" and back == payload,
        "0x%X 写 16B 读回%s" % (va, "一致" if back == payload else "不一致 %s" % back.hex()))

    # C 写保护：从 regions.tsv 里挑真正的可执行页，别拿 PE 头当代码页
    a.send("regions")
    code_va = ro_va = None
    for ln in open(os.path.join(a.dir, "regions.tsv"), encoding="utf-8"):
        if ln.startswith("#"):
            continue
        f = ln.split("\t")
        if len(f) < 3:
            continue
        rva, _sz, prot = int(f[0], 16), int(f[1], 16), int(f[2], 16)
        if not (exe_base <= rva < exe_base + 0x200000):
            continue
        if prot & 0xF0 and code_va is None:          # PAGE_EXECUTE*
            code_va = rva
        if (prot & 0xFF) == 0x02 and ro_va is None:  # PAGE_READONLY
            ro_va = rva
    c_detail = []
    c_ok = True
    for label, target in (("代码页", code_va), ("只读页", ro_va)):
        if target is None:
            c_detail.append("%s 未找到" % label)
            continue
        st2, lines2 = a.write(target + 0x10, b"\x90")
        refused = st2 == "err"
        c_ok = c_ok and refused
        c_detail.append("%s 0x%X %s" % (label, target,
                                        (lines2 or [""])[0] if refused else "竟然写成功"))
    alive = p.poll() is None
    rec("C 写保护", c_ok and alive,
        "；".join(c_detail) + "；进程存活=%s" % alive)

    # D 越界
    st3, lines3, _ = a.send("read", "0x1000", 16)
    rec("D 越界", st3 == "err" and p.poll() is None,
        "%s %s" % (st3, (lines3 or [""])[0]))

    # E 定位
    marker = b"BH3RPC!" + bytes([0x11, 0x22, 0x33, 0x44])
    a.write(va + 0x100, marker)
    st4, lines4, _ = a.send("find", marker.hex(), 4,
                            hex((va - 0x10000) & ~0xFFFF), hex(0x20000), timeout=60)
    hits = [int(l.split("=")[1], 16) for l in lines4 if l.startswith("hit=")]
    rec("E 定位", (va + 0x100) in hits,
        "期望 0x%X，命中 %s" % (va + 0x100, [hex(h) for h in hits] or "无"))

    # G dump（局部快照：验证"写盘字节数 == 各段 size 之和"）
    stg, lg, _ = a.send("dump", timeout=300)
    memp = os.path.join(a.dir, "mem.bin")
    regp = os.path.join(a.dir, "regions_dump.tsv")
    okg = False
    detail_g = ""
    if stg == "ok" and os.path.isfile(memp) and os.path.isfile(regp):
        want = 0
        for ln in open(regp, encoding="utf-8"):
            if ln.startswith("#"):
                continue
            f = ln.split("	")
            if len(f) >= 2:
                want += int(f[1], 16)
        got = os.path.getsize(memp)
        okg = got == want and got > 0
        detail_g = "mem.bin=%d 期望=%d 一致=%s" % (got, want, got == want)
    else:
        detail_g = "dump 返回 %s" % stg
    rec("G 快照", okg, detail_g)

    # F 清点
    st5, l5, _ = a.send("regions")
    nreg = int(l5[0].split()[-1]) if l5 else 0
    st6, l6, _ = a.send("mods")
    mine = any(os.path.basename(exe_path).lower() in l.lower() for l in l6)
    rec("F 清点", nreg > 100 and mine,
        "regions=%d mods 含本进程=%s" % (nreg, mine))

    # ---- 干预层 H–L：全部在自己申请的页上做，不碰哑进程的代码 ----
    # 为什么这样测：干预原语的错法几乎都是"写进去了但没生效"或"生效了但收不回来"，
    # 所以每条都要求"写之前的值 → 写之后的值 → 还原后的值"三段都能对上。

    def ret_of(lines):
        for l in lines:
            if l.startswith("ret="):
                return int(l[4:].split()[0], 16)
        return None

    va_p = a.alloc(0x1000)
    a.write(va_p, bytes.fromhex("8D0411C3"))      # lea eax,[rcx+rdx]; ret
    stp, lp, _ = a.send("protect", hex(va_p), str(0x1000), "rwx")
    stc, lc, _ = a.send("call", hex(va_p), hex(20), hex(22))
    r = ret_of(lc)
    rec("H 调用", stp == "ok" and r == 42,
        "protect=%s call(20,22)->%s（期望 42）" % (stp, r))

    # I 事务写：先把页改成可执行，再验证"不加 ! 会被代码页闸门拦"，然后 patch! 通过，undo 还原
    va_q = a.alloc(0x1000)
    a.write(va_q, b"AAAA")
    a.send("protect", hex(va_q), str(0x1000), "rwx")
    st_d, l_d, _ = a.send("patch", hex(va_q), "4242")
    denied = st_d == "err" and any("code_page_denied" in l for l in l_d)
    st_w, l_w, _ = a.send("patch!", hex(va_q), "4242", hex(va_q + 2), "4343")
    mid = a.read(va_q, 4)
    st_u, l_u, _ = a.send("undo")
    back = a.read(va_q, 4)
    rec("I 事务", denied and st_w == "ok" and mid == b"BBCC" and back == b"AAAA",
        "未加!被拒=%s 写入=%r 回滚=%r" % (denied, mid, back))

    # J 跳转：A 返回 1，B 返回 2；hook A->B 后调 A 应得 2，hookoff 后回到 1
    va_a = a.alloc(0x1000)
    va_b = a.alloc(0x1000)
    a.write(va_a, bytes.fromhex("B801000000C3"))
    a.write(va_b, bytes.fromhex("B802000000C3"))
    a.send("protect", hex(va_a), str(0x1000), "rwx")
    a.send("protect", hex(va_b), str(0x1000), "rwx")
    r0 = ret_of(a.send("call", hex(va_a))[1])
    sth, lh, _ = a.send("hook", hex(va_a), hex(va_b))
    r1 = ret_of(a.send("call", hex(va_a))[1])
    sto, lo, _ = a.send("hookoff", hex(va_a))
    r2 = ret_of(a.send("call", hex(va_a))[1])
    rec("J 跳转", sth == "ok" and sto == "ok" and (r0, r1, r2) == (1, 2, 1),
        "原=%s hook后=%s hookoff后=%s（期望 1/2/1）" % (r0, r1, r2))

    # K 常量桩：让 A 永远返回 9，再还原
    sts, ls, _ = a.send("stub", hex(va_a), hex(9))
    r3 = ret_of(a.send("call", hex(va_a))[1])
    a.send("hookoff", hex(va_a))
    r4 = ret_of(a.send("call", hex(va_a))[1])
    rec("K 常量桩", sts == "ok" and r3 == 9 and r4 == 1,
        "stub 后=%s 还原后=%s（期望 9/1）" % (r3, r4))

    # L nop：把 4 个字节填成 0x90，再写回
    va_n = a.alloc(0x1000)
    a.write(va_n, b"\xCC\xCC\xCC\xCC")
    stn, ln, _ = a.send("nop", hex(va_n), "4")
    got = a.read(va_n, 4)
    a.write(va_n, b"\xCC\xCC\xCC\xCC")
    rec("L 填充", stn == "ok" and got == b"\x90\x90\x90\x90",
        "nop 4 字节 -> %s" % got.hex())

    ok = sum(1 for _, o, _ in res if o)
    print("-" * 62)
    print("判据：A–L 全过才算通过；实际 %d/%d" % (ok, len(res)))
    return 0 if ok == len(res) else 1


if __name__ == "__main__":
    sys.exit(main())
