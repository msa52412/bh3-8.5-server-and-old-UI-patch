#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""relaunch.py —— 只重启客户端（不动服务端/代理），并且带预注入。

为什么需要单独一个
------------------
代理不是系统级的：`mitmdump` 是普通 HTTP 代理，启动器靠**环境变量**
（http_proxy=127.0.0.1:8891）只把代理传给 BH3.exe 这一个子进程。
所以任何"手动再开一次客户端"都不会走代理——而调试时又必须频繁重启客户端。

它做三件事：
  1. 杀掉现有 BH3.exe；
  2. 用与启动器**完全相同**的环境变量 + CREATE_SUSPENDED 拉起；
  3. 在第一条指令之前注入 agent（等游戏跑起来再注入会被保护拦掉，err=5）。

用法：
    python live/relaunch.py            # 重启并注入
    python live/relaunch.py --no-kill  # 不杀（没有在跑的）
    python live/relaunch.py --no-inject
    python live/relaunch.py --wait 60  # 启动后等 agent 就绪的最长秒数
"""
import ctypes
import ctypes.wintypes as wt
import json
import os
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, os.path.join(KIT, "lib"))
import kitcfg


def find_root(start):
    """安装根目录：从工具包往上找，谁下面有 app/_launch/config.json 就是它。

    不要用 dirname 数层数——kit 现在在 app/client/toolkit，深度变了，
    写死两层会得到 app/，于是去找 app/app/client/BH3.exe（踩过）。
    """
    p = start
    for _ in range(6):
        if os.path.isfile(os.path.join(p, "app", "_launch", "config.json")):
            return p
        p = os.path.dirname(p)
    return None


ROOT = find_root(KIT)
CFG = os.path.join(ROOT, "app", "_launch", "config.json") if ROOT else ""


def say(msg):
    print(msg)
    sys.stdout.flush()


def load_cfg():
    try:
        with open(CFG, encoding="utf-8") as f:
            return json.load(f)
    except Exception:
        return {}


def proc_pids(name):
    out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq %s" % name, "/FO", "CSV", "/NH"],
                         capture_output=True, text=True,
                         encoding="mbcs", errors="replace").stdout
    pids = []
    for ln in out.splitlines():
        p = ln.strip().strip('"').split('","')
        if len(p) >= 2 and p[0].lower() == name.lower():
            try:
                pids.append(int(p[1]))
            except ValueError:
                pass
    return pids


def kill(name):
    pids = proc_pids(name)
    for pid in pids:
        subprocess.run(["taskkill", "/PID", str(pid), "/F"],
                       capture_output=True)
    if pids:
        say("已结束 %s（pid %s）" % (name, ",".join(map(str, pids))))
        time.sleep(1.0)
    return pids


def build_env(proxy_port, proxy_mode=None):
    """和 launch_all 的 proxy_scope=game 分支保持同一组变量。

    proxy_mode == "off"（直连方案）：不注入 http_proxy，并把父进程里
    可能残留的代理变量清掉——客户端靠 hosts 指到 127.0.0.1 直连 443。
    """
    env = dict(os.environ)
    if str(proxy_mode or "").lower() == "off":
        for n in ("http_proxy", "https_proxy", "all_proxy",
                  "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY",
                  "no_proxy", "NO_PROXY"):
            env.pop(n, None)
        return env
    addr = "http://127.0.0.1:%d" % proxy_port
    for n in ("http_proxy", "https_proxy", "all_proxy"):
        env[n] = addr
        env[n.upper()] = addr
    env["no_proxy"] = "127.0.0.1,localhost,192.168.*,10.*"
    env["NO_PROXY"] = env["no_proxy"]
    return env


def inject(pid, dll):
    """CREATE_SUSPENDED 阶段注入。返回 (ok, detail)。

    64 位返回值必须显式声明 restype——ctypes 默认 c_int 会把句柄截断，
    之前那个 bug 只在地址 > 4GB 时才暴露，而且表现为"句柄非 0 但用不了"。
    """
    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    k32.OpenProcess.restype = wt.HANDLE
    k32.OpenProcess.argtypes = [wt.DWORD, wt.BOOL, wt.DWORD]
    k32.VirtualAllocEx.restype = ctypes.c_void_p
    k32.VirtualAllocEx.argtypes = [wt.HANDLE, ctypes.c_void_p, ctypes.c_size_t,
                                   wt.DWORD, wt.DWORD]
    k32.WriteProcessMemory.argtypes = [wt.HANDLE, ctypes.c_void_p, ctypes.c_void_p,
                                       ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t)]
    k32.GetModuleHandleA.restype = wt.HMODULE
    k32.GetProcAddress.restype = ctypes.c_void_p
    k32.GetProcAddress.argtypes = [wt.HMODULE, ctypes.c_char_p]
    k32.CreateRemoteThread.restype = wt.HANDLE
    k32.CreateRemoteThread.argtypes = [wt.HANDLE, ctypes.c_void_p, ctypes.c_size_t,
                                       ctypes.c_void_p, ctypes.c_void_p, wt.DWORD,
                                       ctypes.POINTER(wt.DWORD)]

    h = k32.OpenProcess(0x1F0FFF, False, pid)
    if not h:
        return False, "OpenProcess err=%lu" % ctypes.get_last_error()
    path = os.path.abspath(dll).encode("mbcs") + b"\x00"
    buf = k32.VirtualAllocEx(h, None, len(path), 0x3000, 0x04)
    if not buf:
        err = ctypes.get_last_error()
        k32.CloseHandle(h)
        return False, "VirtualAllocEx err=%lu" % err
    n = ctypes.c_size_t(0)
    if not k32.WriteProcessMemory(h, buf, path, len(path), ctypes.byref(n)):
        err = ctypes.get_last_error()
        k32.CloseHandle(h)
        return False, "WriteProcessMemory err=%lu" % err
    load = k32.GetProcAddress(k32.GetModuleHandleA(b"kernel32"), b"LoadLibraryA")
    tid = wt.DWORD(0)
    th = k32.CreateRemoteThread(h, None, 0, load, buf, 0, ctypes.byref(tid))
    if not th:
        err = ctypes.get_last_error()
        k32.CloseHandle(h)
        return False, "CreateRemoteThread err=%lu" % err
    k32.WaitForSingleObject(th, 5000)
    code = wt.DWORD(0)
    k32.GetExitCodeThread(th, ctypes.byref(code))
    k32.CloseHandle(th)
    k32.CloseHandle(h)
    if not code.value:
        return False, "LoadLibrary 返回 0（ACE 可能已生效）"
    return True, "LoadLibrary 返回 0x%X" % code.value


def main():
    args = sys.argv[1:]
    do_kill = "--no-kill" not in args
    do_inject = "--no-inject" not in args
    wait = 60
    if "--wait" in args:
        wait = int(args[args.index("--wait") + 1])

    if not ROOT:
        say("!! 找不到安装根目录（往上 6 层都没有 app/_launch/config.json）")
        return 2
    cfg = load_cfg()
    cdir = cfg.get("client_dir") or os.path.join(ROOT, "app", "client")
    if not os.path.isabs(cdir):
        cdir = os.path.join(ROOT, cdir)
    proxy = cfg.get("ports", {}).get("proxy", 8891)
    exe = os.path.join(cdir, "BH3.exe")
    dll = kitcfg.DLL

    proxy_mode = cfg.get("proxy_mode", "auto")
    say("客户端目录 : %s" % cdir)
    if str(proxy_mode).lower() == "off":
        say("连接方式   : 直连（proxy_mode=off，hosts 指 127.0.0.1，不走代理）")
    else:
        say("代理        : 127.0.0.1:%s" % proxy)
    say("agent dll   : %s" % dll)
    if not os.path.isfile(exe):
        say("!! 找不到 %s" % exe)
        return 2
    if do_inject and not os.path.isfile(dll):
        say("!! 找不到 %s（先 python kit.py build）" % dll)
        return 2

    if do_kill:
        kill("BH3.exe")
        # 游戏在跑时 dll 被锁，重编只能出到 bh3rpc_new.dll；杀完进程再提上来。
        # 注意：taskkill 返回后进程未必立刻释放映射，直接 replace 会 WinError 5。
        # 这时不能当成"目录被 ACE 保护"（实验过：新建/改名都正常），重试即可。
        newdll = os.path.join(os.path.dirname(dll), "bh3rpc_new.dll")
        if os.path.isfile(newdll):
            last = None
            for i in range(20):
                try:
                    os.replace(newdll, dll)
                    say("已更新 agent：bh3rpc_new.dll -> bh3rpc.dll（第 %d 次尝试）" % (i + 1))
                    last = None
                    break
                except OSError as e:
                    last = e
                    time.sleep(0.25)
            if last is not None:
                say("!! 替换 dll 失败：%s（继续用旧 dll）" % last)

    env = build_env(proxy, cfg.get("proxy_mode", "auto"))
    flags = 0x4 if do_inject else 0        # CREATE_SUSPENDED
    t0 = time.time()
    p = subprocess.Popen([exe], cwd=cdir, env=env, creationflags=flags)
    say("已启动 pid=%d%s" % (p.pid, "（挂起）" if do_inject else ""))

    if do_inject:
        ok, detail = inject(p.pid, dll)
        say("注入：%s  %s" % ("成功" if ok else "失败", detail))
        # 无论成败都要恢复线程，否则游戏挂在挂起状态、表现为"点了没反应"
        try:
            ctypes.WinDLL("ntdll").NtResumeProcess(p._handle)
            say("已恢复运行")
        except Exception as e:
            say("!! 恢复失败：%s（进程可能卡在挂起）" % e)

    if do_inject:
        sys.path.insert(0, HERE)
        try:
            import bh3rpc as R
            a = R.Agent(dll, pid=p.pid)
            st, lines, _ = a.send("info", timeout=wait)
            say("agent %s，info：" % st)
            for l in lines[:4]:
                say("  " + l)
        except Exception as e:
            say("agent 未就绪：%s" % e)
            say("  多数是还没注入成功，或 dll 被旧的 %s 占着" % os.path.basename(dll))

    say("完成，用时 %.1fs" % (time.time() - t0))
    return 0


if __name__ == "__main__":
    sys.exit(main())
