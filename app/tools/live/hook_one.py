#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""hook_one.py —— 按 RVA 挂/摘**单个**只读观测钩子。

为什么按 RVA 而不是 VA
----------------------
进程每次重启 ASLR 都会换基址（上一轮 0x7FFC9F440000，下一轮就不是），
而 IDB 里的 RVA 永远稳定。所以命令行只收 RVA，基址现读。

也刻意**不支持批量**：p209 一次挂 20 个站点崩在第 9 个，事后根本分不清是哪个
站点写坏了。一次一个，命中一个再加下一个，是这台机器上唯一可靠的节奏。

用法：
    python live/hook_one.py 0x3865B20 setupview      # 挂
    python live/hook_one.py --stat                   # 看所有站点命中情况
    python live/hook_one.py --off 0x3865B20          # 摘掉某个 RVA

输出：
    ok hooklog        挂上了
    序言不认识 ...    说明该地址不是标准函数入口（可能 Hook 到了数据/桩中间）
"""
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "lib"))
import bh3rpc as R


def read_base(a):
    txt, lines, _ = a.send("info", timeout=30)
    for ln in lines:
        m = re.match(r"UserAssembly=(0x[0-9A-Fa-f]+)", ln.strip())
        if m:
            return int(m.group(1), 16)
    raise SystemExit("info 里没找到 UserAssembly 基址：\n" + txt)


def main():
    args = [x for x in sys.argv[1:] if x]
    if not args:
        print(__doc__)
        return 2

    a = R.Agent()
    base = read_base(a)
    print("pid=%d  UserAssembly=0x%X" % (a.pid, base))

    if args[0] in ("--stat", "-s"):
        st, lines, _ = a.send("hookstat", timeout=30)
        for ln in lines:
            print("  " + ln)
        return 0

    if args[0] in ("--off", "-x"):
        if len(args) < 2:
            print("用法: hook_one.py --off <rva>")
            return 2
        rva = int(args[1], 16)
        st, lines, _ = a.send("hookoff", hex(base + rva), timeout=30)
        print("  ".join([st] + lines))
        return 0

    rva = int(args[0], 16)
    tag = args[1] if len(args) > 1 else ("r%X" % rva)
    va = base + rva
    print("挂 0x%X (RVA 0x%X) tag=%s" % (va, rva, tag))
    st, lines, _ = a.send("hooklog", hex(va), tag, timeout=60)
    print("  ".join([st] + lines))
    return 0 if st == "ok" else 1


if __name__ == "__main__":
    sys.exit(main())
