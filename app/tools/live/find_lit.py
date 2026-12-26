"""找出某个字符串在 il2cpp 字符串字面量表里的**索引**。

为什么需要这个：C# 里所有 `ldstr` 字面量，运行时都缓存在一张全局表里，
反编译源码里表现为 `*((_QWORD *)::String + N)`。反推出 N 之后，就能
在 dec 语料里直接搜 `::String + N`，一步落到真正使用这个字符串的函数——
完全绕开 D1 名字表错位的问题（8.5 的角色页那片就有严重错位）。

表的基址与容量来自 IDB：
    String @ RVA 0x1E2EB70   （ida_exact_sym.py String 查到的）
    容量 239,697 项           （dec 里 ::String + N 的 N 最大值 + 1）

用法：
    python live/find_lit.py AvatarOverviewPageV2
    python live/find_lit.py AvatarOverviewPageV2 --table 0x1E2EB70 --count 239697

输出：
    text, obj, ref, index   —— 每个 il2cpp String 对象及其表项索引
"""
import os
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "lib"))
import bh3rpc as R

TABLE_RVA = 0x1E2EB70
TABLE_N = 239697


def find_all(a, pat, pages=60):
    out, start = [], 0
    for _ in range(pages):
        st, lines, _ = a.send("find", pat, 64, hex(start) if start else 0, 0, timeout=120)
        hs = [int(l.split("=")[1], 16) for l in lines if l.startswith("hit=")]
        if not hs:
            break
        out.extend(hs)
        if len(hs) < 64:
            break
        start = hs[-1] + 1
    return out


def ua_base(a):
    for l in a.send("info")[1]:
        if l.startswith("UserAssembly="):
            return int(l.split("=")[1].split()[0], 16)
    return 0


def il2str_objs(a, text):
    """内容恰为 text 的 il2cpp String 对象基址（校验 +0x10 的 length）。"""
    hx = "".join("%02X00" % ord(c) for c in text)
    res = []
    for va in find_all(a, hx):
        if va < 0x10000:
            continue
        base = va - 0x14
        try:
            head = a.read(base, 0x18)
        except Exception:
            continue
        if len(head) < 0x18:
            continue
        if struct.unpack_from("<i", head, 0x10)[0] != len(text):
            continue
        kl = struct.unpack_from("<Q", head, 0)[0]
        if 0x10000 < kl < 0x800000000000:
            res.append(base)
    return res


def table_refs(a, obj, lo, hi):
    """指向 obj 的指针里，落在 [lo, hi) 的那些。"""
    out = []
    for r in find_all(a, struct.pack("<Q", obj).hex()):
        if lo <= r < hi:
            out.append(r)
    return out


def main():
    args = [x for x in sys.argv[1:] if x]
    if not args:
        print(__doc__)
        return 2
    text = args[0]
    table_rva, count = TABLE_RVA, TABLE_N
    if "--table" in args:
        table_rva = int(args[args.index("--table") + 1], 0)
    if "--count" in args:
        count = int(args[args.index("--count") + 1], 0)

    a = R.Agent(pid=R.find_pid("BH3.exe"))
    ua = ua_base(a)
    if not ua:
        print("UserAssembly 未加载")
        return 3
    lo = ua + table_rva
    hi = lo + count * 8
    print("String 表: 0x%X .. 0x%X（%d 项）" % (lo, hi, count))

    objs = il2str_objs(a, text)
    print('"%s" 的 il2cpp String 对象 %d 个' % (text, len(objs)))
    if not objs:
        return 1

    found = []
    for obj in objs:
        refs = table_refs(a, obj, lo, hi)
        if refs:
            for r in refs:
                idx = (r - lo) // 8
                found.append((obj, r, idx))
                print("   obj=0x%-14X 表项=0x%-14X 索引=%d" % (obj, r, idx))
        else:
            print("   obj=0x%-14X 不在表里（可能是运行时 new 的副本）" % obj)

    if found:
        print("\n在 dec 语料里搜这些索引：")
        for _, _, idx in found:
            print("   grep -n '::String + %d\\b' /c/nor/re/out/dec/*.c" % idx)
    return 0


if __name__ == "__main__":
    sys.exit(main())