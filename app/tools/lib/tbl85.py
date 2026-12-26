# -*- coding: utf-8 -*-
"""8.5 il2cpp 方法定义表（arena 内 0x1E 步长）读取器。

全部常数来自 UserAssembly.dll 反汇编（见 README 第十节）：

  arena      : H  = [mod+0x1E2E178]           (加载期 64MB 段基址, 0xa48c1d8)
  table base : H + sext32(G->[0xa8] + 0xCCEC2D97)
  string base: H + sext32(G->[0xa0] + 0xEF65AA25)
  G          : [mod+0x1E2E170]

记录布局 (0x1E 字节, prf 为 32-bit 密钥流)：
  +0x00 u32 token      = (raw - prf) + 0xAF3840B4   -> 0x06xxxxxx
  +0x04 u32 declType   = (raw - prf)                -> 类索引(类内常量)
  +0x08 u32 ?
  +0x0C u32 ?
  +0x10 u32 name       = ((raw ^ 0x6E58B207) - prf) -> (len<<24)|off
  +0x14 u16 returnType = (raw - prf) - 0xC7         -> 有符号, -1 = void
  +0x16 u16            = (raw ^ 0x2DD) - prf
  +0x18 u16            = (raw - prf) - 0x3325
  +0x1A u16 flags      = (raw - prf) + 0x3921
  +0x1C u8             = (raw ^ 0x56) - prf_lo
  +0x1D u8             = raw - prf_lo

  prf(i) = (( (i*0x1EB4E398A790)>>13 ^ 0x13F45CFA) * 0x44BF3766) & 0xFFFFFFFF

字符串解密（0x2AD290）：
  key0 = 0x40136BA835260BB9 + off*0x34F23A75B0B4302A
  dst[j*8:j*8+8] = src[j*8:j*8+8] ^ (key0 + j*0x5227ED4D058667DA)
"""
import struct, bisect, io, os

M64 = (1 << 64) - 1
M32 = 0xFFFFFFFF

A_NAME = 0x34F23A75B0B4302A
B_NAME = 0x40136BA835260BB9
KS_NAME = 0x5227ED4D058667DA
X_NAME = 0x6E58B207

LEN_MASK = 0xFF000000
OFF_MASK = 0x00FFFFFF


def prf(i):
    x = (i * 0x1EB4E398A790) & M64
    x = (x >> 13) ^ 0x13F45CFA
    x = (x * 0x44BF3766) & M64
    return x & M32


def sext32(x):
    x &= M32
    return x - (1 << 32) if x >= 0x80000000 else x


class Dump(object):
    def __init__(self, root):
        self.fh = open(os.path.join(root, "mem.bin"), "rb")
        regs = []
        for ln in io.open(os.path.join(root, "regions.tsv"), encoding="utf-8"):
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
                    except Exception:
                        pass

    def off(self, va, n):
        i = bisect.bisect_right(self.vas, va) - 1
        if i < 0:
            return None
        v0, sz, o0 = self.regs[i]
        if v0 <= va and va + n <= v0 + sz:
            return o0 + (va - v0)
        # 允许跨到相邻连续区间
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


class Table85(object):
    LIMIT = 700000          # 预读记录条数（0x1E*700k ≈ 21MB）

    def __init__(self, dump, modname="UserAssembly.dll", strblk=0x800000):
        self.d = dump
        self.modbase = dump.mods[modname][0]
        G = dump.q(self.modbase + 0x1E2E170)
        H = dump.q(self.modbase + 0x1E2E178)
        if G is None or H is None:
            raise RuntimeError("globals unmapped")
        self.G, self.H = G, H
        a0 = dump.u32(G + 0xA0)
        a8 = dump.u32(G + 0xA8)
        self.tabbase = (H + sext32(a8 + 0xCCEC2D97)) & M64
        self.strbase = (H + sext32(a0 + 0xEF65AA25)) & M64
        self.sblk = dump.read(self.strbase, strblk)
        self.tbuf = dump.read(self.tabbase, 0x1E * self.LIMIT)

    # ---------- 记录 ----------
    def rec(self, i):
        o = 0x1E * i
        if o + 0x1E <= len(self.tbuf):
            return self.tbuf[o:o + 0x1E]
        return self.d.read(self.tabbase + o, 0x1E)

    def _dword(self, i, foff):
        o = 0x1E * i + foff
        if o + 4 <= len(self.tbuf):
            return struct.unpack_from("<I", self.tbuf, o)[0]
        b = self.d.read(self.tabbase + o, 4)
        return struct.unpack("<I", b)[0] if len(b) == 4 else None

    def token(self, i):
        v = self._dword(i, 0)
        return None if v is None else ((v - prf(i)) + 0xAF3840B4) & M32

    def rid(self, i):
        t = self.token(i)
        return None if t is None else (t & OFF_MASK)

    def name_pid(self, i):
        v = self._dword(i, 0x10)
        return None if v is None else ((v ^ X_NAME) - prf(i)) & M32

    def name(self, i):
        pid = self.name_pid(i)
        if pid is None:
            return None
        L = pid >> 24
        off = pid & OFF_MASK
        if L == 0:
            return ""
        nb = (L + 7) >> 3
        if off + nb * 8 > len(self.sblk):
            return None
        key = (B_NAME + off * A_NAME) & M64
        out = bytearray()
        for k in range(nb):
            w = struct.unpack_from("<Q", self.sblk, off + k * 8)[0]
            out += (w ^ key).to_bytes(8, "little")
            key = (key + KS_NAME) & M64
        return bytes(out[:L]).decode("latin1")

    def field_u16(self, i, foff, add, x=0):
        o = 0x1E * i + foff
        if o + 2 <= len(self.tbuf):
            v = struct.unpack_from("<H", self.tbuf, o)[0]
            return ((v ^ x) - prf(i) + add) & 0xFFFF
        b = self.d.read(self.tabbase + o, 2)
        if len(b) < 2:
            return None
        v = struct.unpack("<H", b)[0] ^ x
        return (v - prf(i) + add) & 0xFFFF

    # ---------- 类 ----------
    def cls(self, pool):
        """返回 (首全局索引, 方法数)；pool 为 Il2CppClass 地址"""
        p = self.d.q(pool + 0x68)
        if not p:
            return None, 0
        b = self.d.read(p + 0x18, 4)
        c = self.d.u16(pool + 0xCA)
        if len(b) < 4 or c is None:
            return None, 0
        f = (struct.unpack("<i", b)[0] & M32) ^ 0x1558F1BE
        return f, c
