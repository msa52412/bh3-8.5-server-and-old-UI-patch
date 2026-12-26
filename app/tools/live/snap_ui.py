#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""snap_ui.py —— 界面级快照与差集（只读）

用途
----
"点进某个界面时加载了什么"——不挂 hook、不改内存，只把当前进程里的
UI 资源名字捞出来存成集合，前后两次取差集。

    python live/snap_ui.py take before      # 进界面前
    python live/snap_ui.py take after       # 进界面后
    python live/snap_ui.py diff before after

为什么用字符串集合而不是"函数调用序列"
--------------------------------------
函数级 trace 需要调试器单步，ACE 环境下不可行；而界面加载一定会把
预制体名/子件名/资源路径变成字符串，所以**差集能反映加载行为**，
且完全只读。已知局限：字符串可能因缓存而残留（关掉界面后仍在），
所以比对方向是"进入前 → 进入后"的新增项，而不是"关闭后消失项"。

扫描窗口
--------
只找两类前缀（UTF-16）：
    UI/            ui_mgr 里的界面路径
    Assets/AsbRes/UI/   资源包里的完整路径
"""
import collections
import io
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(KIT, "lib"))
import bh3rpc as R

OUT = os.path.join(KIT, "work", "subui")


def u16(s):
    return "".join("%02X00" % ord(c) for c in s)


def grab(va, back=300, fwd=300):
    """从命中地址向两侧扩成一条完整 UTF-16 串。"""
    try:
        win = a.read(va - back, back + fwd)
    except Exception:
        return None
    if len(win) < back + fwd:
        return None
    st = back
    while st >= 2:
        ch = win[st - 2] | (win[st - 1] << 8)
        if ch == 0:
            break
        if ch < 0x20 or ch == 0x7f:
            return None
        st -= 2
    chars, j = [], st
    while j + 1 < len(win):
        ch = win[j] | (win[j + 1] << 8)
        if ch == 0:
            break
        if ch < 0x20 or ch == 0x7f or 0xD800 <= ch <= 0xDFFF:
            return None          # 代理区字符说明这段不是文本，跨进了别的结构
        chars.append(chr(ch))
        j += 2
    s = "".join(chars)
    return s if 6 <= len(s) <= 200 else None


def collect(prefix, maxhits=4000):
    hits = find_all(u16(prefix))
    got = collections.Counter()
    for va in hits:
        if va < 0x10000000:          # agent 自己的搜索缓冲
            continue
        s = grab(va)
        if s and (s.startswith(prefix) or prefix in s):
            got[s] += 1
    return got


def find_all(hx, pages=80):
    """分页扫全量。

    agent 里 MAX_HITS=64，一次 find 最多回 64 个命中；直接扫"UI/"只能拿到
    几十条，看着像"界面没几个"。这里按 start=上批末地址+1 续扫，
    直到某批不足 64 个（说明扫完了）。
    """
    out, start = [], 0
    for _ in range(pages):
        st, lines, _ = a.send("find", hx, 64, hex(start) if start else 0, 0,
                              timeout=180)
        hs = [int(l.split("=")[1], 16) for l in lines if l.startswith("hit=")]
        if not hs:
            break
        out.extend(hs)
        if len(hs) < 64:
            break
        start = hs[-1] + 1
    return out


def grab8(va, back=260, fwd=260):
    """ASCII 版本：从命中处扩成 NUL 结尾的 C 字符串。"""
    try:
        win = a.read(va - back, back + fwd)
    except Exception:
        return None
    if len(win) < back + fwd:
        return None
    st = back
    while st > 0 and win[st - 1] != 0:
        st -= 1
    en = back
    while en < len(win) and win[en] != 0:
        en += 1
    try:
        s = win[st:en].decode("ascii")
    except UnicodeDecodeError:
        return None
    return s if 6 <= len(s) <= 200 else None


def collect_ascii(prefix, maxhits=4000):
    """资源路径在包里是 ASCII（UTF-16 只有运行时拼出来的少量串），
    所以两类都要扫——只扫 UTF-16 会只捞到几十条，看着像"没有界面"。"""
    hx = "".join("%02X" % ord(c) for c in prefix)
    hits = find_all(hx)
    got = collections.Counter()
    for va in hits:
        if va < 0x10000000:
            continue
        s = grab8(va)
        if s and s.startswith(prefix):
            got[s] += 1
    return got


def take(tag):
    os.makedirs(OUT, exist_ok=True)
    allc = collections.Counter()
    for pre in ("UI/", "Assets/AsbRes/UI/"):
        allc.update(collect(pre))
        allc.update(collect_ascii(pre))
    p = os.path.join(OUT, "ui_%s.tsv" % tag)
    with io.open(p, "w", encoding="utf-8", newline="\n") as f:
        f.write("# count\tpath\n")
        for s, n in sorted(allc.items()):
            f.write("%d\t%s\n" % (n, s))
    print("快照 %s：%d 条 -> %s" % (tag, len(allc), p))
    return p


def diff(a_tag, b_tag):
    def load(tag):
        d = {}
        p = os.path.join(OUT, "ui_%s.tsv" % tag)
        for ln in io.open(p, encoding="utf-8"):
            if ln.startswith("#"):
                continue
            n, s = ln.rstrip("\n").split("\t", 1)
            d[s] = int(n)
        return d
    A, B = load(a_tag), load(b_tag)
    new = sorted(set(B) - set(A))
    gone = sorted(set(A) - set(B))
    print("新增 %d 条（进入界面时加载的）：" % len(new))
    for s in new:
        print("  + %s" % s)
    print("消失 %d 条：" % len(gone))
    for s in gone[:40]:
        print("  - %s" % s)


if __name__ == "__main__":
    argv = sys.argv[1:]
    if not argv:
        print(__doc__)
        sys.exit(2)
    cmd = argv[0]
    a = R.Agent(pid=R.find_pid("BH3.exe"))
    if cmd == "take" and len(argv) >= 2:
        take(argv[1])
    elif cmd == "diff" and len(argv) >= 3:
        diff(argv[1], argv[2])
    else:
        print(__doc__)
        sys.exit(2)
