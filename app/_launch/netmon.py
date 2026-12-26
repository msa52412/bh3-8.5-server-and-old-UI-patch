# -*- coding: utf-8 -*-
"""netmon.py — 监控 BH3.exe 的外网连接与资源缓存增长。

回答三个问题：
  1. 客户端还在往外连谁？（IP / 端口 / 是否走本地代理 8891）
  2. 本地缓存还在长吗？（Data\\data 的文件数与字节数）
  3. 代理有没有参与？（mitmproxy.log 新增的 local / remote / cdn / miss 计数）

用法:
    python app/_launch/netmon.py               # 默认 600 秒，5 秒采样
    python app/_launch/netmon.py -d 1800 -i 3
"""
from __future__ import annotations

import argparse
import os
import re
import subprocess
import time
from collections import Counter

DATA = os.path.expandvars(
    r"%USERPROFILE%\AppData\LocalLow\miHoYo\Honkai Impact 3rd\Data\data")
MITM = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "logs", "mitmproxy.log")
MITM = os.path.normpath(MITM)

KNOWN = {
    "23.60.": "海外CDN(AWS-GA)",
    "106.55.22.75": "镜像 3rd.ilulu.ink",
    "192.168.0.103": "本机服务端",
    "127.0.0.1": "本地代理/服务",
}


def classify(ip: str) -> str:
    for k, v in KNOWN.items():
        if ip.startswith(k):
            return v
    if ip.startswith("192.168.") or ip.startswith("10."):
        return "局域网"
    return "外网"


def bh3_pid() -> int | None:
    try:
        out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq BH3.exe", "/NH"],
                             capture_output=True, text=True, errors="replace", timeout=10).stdout
    except Exception:
        return None
    m = re.search(r"BH3\.exe\s+(\d+)", out)
    return int(m.group(1)) if m else None


def conns(pid: int):
    try:
        out = subprocess.run(["netstat", "-ano", "-p", "tcp"], capture_output=True,
                             text=True, errors="replace", timeout=15).stdout
    except Exception:
        return []
    rows = []
    for line in out.splitlines():
        p = line.split()
        if len(p) < 5 or p[-1] != str(pid):
            continue
        if p[3] != "ESTABLISHED" and p[3] != "SYN_SENT":
            continue
        remote = p[2]
        ip, _, port = remote.rpartition(":")
        rows.append((ip.strip("[]"), port, p[3]))
    return rows


def data_state():
    n = sz = 0
    try:
        for f in os.listdir(DATA):
            if f.endswith(".unity3d"):
                n += 1
                try:
                    sz += os.path.getsize(os.path.join(DATA, f))
                except OSError:
                    pass
    except OSError:
        pass
    return n, sz


def mitm_tail():
    """返回 (文件行数, 最近一行的 stats 字符串)"""
    try:
        with open(MITM, "rb") as f:
            f.seek(0, os.SEEK_END)
            size = f.tell()
            f.seek(max(0, size - 20000))
            tail = f.read().decode("utf-8", "replace")
    except OSError:
        return 0, ""
    lines = tail.splitlines()
    stats = ""
    for line in reversed(lines):
        if "stats local=" in line:
            stats = line.strip()
            break
    return len(lines), stats


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("-d", "--duration", type=int, default=600)
    ap.add_argument("-i", "--interval", type=int, default=5)
    args = ap.parse_args()

    t0 = time.time()
    n0, sz0 = data_state()
    print("开始监控 %ds；初始缓存 %d 个 / %.1f MB" % (args.duration, n0, sz0 / 1e6), flush=True)
    print("%-8s %-6s %-46s %s" % ("耗时", "连接数", "对端（按类型汇总）", "缓存"), flush=True)

    seen_lines = mitm_tail()[0]
    last_print = 0.0
    while time.time() - t0 < args.duration:
        pid = bh3_pid()
        if not pid:
            print("[%5.0fs] BH3.exe 未运行，等待…" % (time.time() - t0), flush=True)
            time.sleep(args.interval)
            continue
        cs = conns(pid)
        by_ip = Counter(ip for ip, port, st in cs)
        groups = Counter()
        for ip, c in by_ip.items():
            groups[classify(ip)] += c
        desc = ", ".join("%s×%d" % (k, v) for k, v in groups.most_common()) or "无"
        n, sz = data_state()
        el = time.time() - t0
        if el - last_print >= 15:
            print("[%5.0fs] %-6d %-46s %d 个 / %.1f MB" % (el, len(cs), desc, n, sz / 1e6), flush=True)
            last_print = el
        time.sleep(args.interval)

    n1, sz1 = data_state()
    lines, stats = mitm_tail()
    print("-" * 78)
    print("结束：缓存 %d → %d 个，%.1f → %.1f MB（增长 %.1f MB）" %
          (n0, n1, sz0 / 1e6, sz1 / 1e6, (sz1 - sz0) / 1e6))
    print("代理日志新增约 %d 行；%s" % (max(0, lines - seen_lines), stats or "暂无 stats 行"))


if __name__ == "__main__":
    main()
