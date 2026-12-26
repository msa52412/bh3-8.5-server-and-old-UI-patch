# -*- coding: utf-8 -*-
"""dumpread —— 读一份离线快照（`mem.bin` + `regions.tsv` + `modules.tsv`）。

快照的格式就是 bh3dump.dll 的产物：按 VA 升序把所有可读区段拼成一个文件，
`regions.tsv` 记每段的 `va / size / prot / file_offset / type`。

这里的读法是**先二分找区段，再按 file_offset 换算**，不是"VA 减基址"——
因为快照里各段之间有空洞，直接减会读到别的段上，而且错得很安静。
"""
import bisect
import io
import os
import struct


class Dump(object):
    def __init__(self, root):
        mem = os.path.join(root, "mem.bin")
        regs_tsv = os.path.join(root, "regions.tsv")
        if not os.path.isfile(mem):
            raise SystemExit("快照缺 mem.bin：%s" % mem)
        if not os.path.isfile(regs_tsv):
            raise SystemExit("快照缺 regions.tsv：%s" % regs_tsv)
        self.root = root
        self.fh = open(mem, "rb")
        regs = []
        for ln in io.open(regs_tsv, encoding="utf-8"):
            if ln.startswith("#"):
                continue
            a = ln.rstrip("\n").split("\t")
            if len(a) >= 4:
                regs.append((int(a[0], 16), int(a[1], 16), int(a[3], 16)))
        regs.sort()
        self.regs = regs
        self.vas = [r[0] for r in regs]
        self.mods = {}
        p = os.path.join(root, "modules.tsv")
        if os.path.isfile(p):
            for ln in io.open(p, encoding="utf-8"):
                if ln.startswith("#"):
                    continue
                a = ln.rstrip("\n").split("\t")
                if len(a) >= 3:
                    try:
                        self.mods[a[0]] = (int(a[1], 16), int(a[2], 16))
                    except ValueError:
                        pass

    def close(self):
        try:
            self.fh.close()
        except OSError:
            pass

    def off(self, va, n=1):
        i = bisect.bisect_right(self.vas, va) - 1
        if i < 0:
            return None
        v0, sz, o0 = self.regs[i]
        if v0 <= va and va + n <= v0 + sz:
            return o0 + (va - v0)
        # 尾部落在一段之内、但请求长度越过段尾：仍然按段内偏移给，读出来会短
        return o0 + (va - v0) if v0 <= va < v0 + sz else None

    def read(self, va, n):
        o = self.off(va, n)
        if o is None:
            return b""
        self.fh.seek(o)
        return self.fh.read(n)

    def q(self, va):
        b = self.read(va, 8)
        return struct.unpack("<Q", b)[0] if len(b) == 8 else None

    def u32(self, va):
        b = self.read(va, 4)
        return struct.unpack("<I", b)[0] if len(b) == 4 else None

    def u16(self, va):
        b = self.read(va, 2)
        return struct.unpack("<H", b)[0] if len(b) == 2 else None
