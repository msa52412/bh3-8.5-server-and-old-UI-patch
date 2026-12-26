#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""dump85.py — 读**磁盘上那份快照**（dump/mem.bin + regions.tsv）。

与 bh3rpc 的分工
----------------
  dump85   读 11-11 10:31 那次进程内全量快照（只读、离线、2.49 GB）
  bh3rpc   读/写**当前**进程（在线、按地址、可写）

两者配合的用法：先用 dump85 在旧快照里定位一个结构，再用 bh3rpc 到活进程里
读同一地址，比对"过夜之后还是不是同一个东西"——klass 指针最容易在这里翻车。

用法
----
    python tools/dump85.py read 0x500009D3DB0 64
    python tools/dump85.py ptr  0x500009D3DB0
    python tools/dump85.py str  0x7FFFC1A2B3C4
    python tools/dump85.py find 48656C6C6F 8
    python tools/dump85.py mods
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(
    os.path.abspath(__file__))), "lib"))
import dumpread as T
import kitcfg

DUMP = kitcfg.DUMP


def hexdump(b, va):
    for i in range(0, len(b), 16):
        chunk = b[i:i + 16]
        hx = " ".join("%02X" % c for c in chunk)
        asc = "".join(chr(c) if 0x20 <= c < 0x7F else "." for c in chunk)
        print("0x%X  %-47s  %s" % (va + i, hx, asc))


def main():
    if not os.path.isdir(DUMP):
        print("找不到快照目录：%s" % DUMP)
        return 2
    a = sys.argv[1:]
    if not a:
        print(__doc__)
        return 2
    d = T.Dump(DUMP)
    verb = a[0]

    if verb == "read":
        va = int(a[1], 0)
        n = int(a[2], 0) if len(a) > 2 else 64
        b = d.read(va, n)
        if not b:
            print("读不到：0x%X（不在任何已 dump 的区段里，或跨段）" % va)
            return 1
        print("0x%X  %d 字节" % (va, len(b)))
        hexdump(b, va)
    elif verb == "ptr":
        va = int(a[1], 0)
        q = d.q(va)
        print("u64(0x%X) = 0x%X" % (va, q or 0))
        if q:
            s = d.read(q, 64)
            z = s.find(b"\x00") if s else -1
            if z > 0 and all(0x20 <= c < 0x7F for c in s[:z]):
                print("  -> 指向字符串 %r" % s[:z].decode("ascii"))
    elif verb == "str":
        va = int(a[1], 0)
        b = d.read(va, 128)
        z = b.find(b"\x00") if b else -1
        print(repr(b[:z].decode("utf-8", "replace")) if z > 0 else "不是 C 字符串")
    elif verb == "find":
        pat = bytes.fromhex(a[1])
        mx = int(a[2], 0) if len(a) > 2 else 8
        hits = 0
        for v0, sz, o0 in d.regs:
            if sz > (256 << 20):
                continue
            buf = d.read(v0, sz)
            i = buf.find(pat)
            while i >= 0 and hits < mx:
                print("hit=0x%X" % (v0 + i))
                hits += 1
                i = buf.find(pat, i + 1)
            if hits >= mx:
                break
        print("hits=%d" % hits)
    elif verb == "mods":
        for k, (base, sz) in sorted(d.mods.items(), key=lambda kv: -kv[1][1])[:30]:
            print("%-32s 0x%X  0x%X" % (k, base, sz))
    else:
        print("未知子命令：%s" % verb)
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())
