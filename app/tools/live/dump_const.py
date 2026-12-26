# -*- coding: utf-8 -*-
"""只读 dump 客户端运行时 ConstValue 字典 -> const_runtime.json"""
import struct, sys, os, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bh3rpc

BASE = 0x7FF9858C0000
ag = bh3rpc.Agent()


def read(va, n):
    out = bytearray()
    got = 0
    while got < n:
        chunk = min(4096, n - got)
        b = ag.read(va + got, chunk)
        if not b:
            break
        out += b
        got += len(b)
    return bytes(out)


def q(va):
    b = read(va, 8)
    return struct.unpack('<Q', b)[0] if len(b) == 8 else None


def i32(va):
    b = read(va, 4)
    return struct.unpack('<i', b)[0] if len(b) == 4 else None


def cstr(va, maxn=64):
    b = read(va, maxn)
    z = b.find(b'\x00')
    return b[:z].decode('utf-8', 'replace') if z > 0 else b.decode('utf-8', 'replace')


static = BASE + 0x1E2EB70
klass = q(static)
print('cs:String klass @ 0x%X (slot 0x%X)' % (klass or 0, static))
dictva = q(klass + 0x3BA40) if klass else 0
print('_values dict = 0x%X' % (dictva or 0))
if not dictva:
    print('dict is null')
    sys.exit(1)

buckets = q(dictva + 0x18)
entries = q(dictva + 0x28)
count = i32(dictva + 0x20)
print('buckets=0x%X entries=0x%X count=%d' % (buckets, entries, count))

arrlen = i32(entries + 0x18) if entries else 0
print('entries array len =', arrlen)

data = entries + 0x20
raw = read(data, arrlen * 24)
print('read bytes', len(raw))

items = []
for idx in range(arrlen):
    off = idx * 24
    if off + 24 > len(raw):
        break
    h, nxt = struct.unpack('<ii', raw[off:off + 8])
    khash = struct.unpack('<i', raw[off + 8:off + 12])[0]
    val = struct.unpack('<Q', raw[off + 16:off + 24])[0]
    if val == 0:
        continue
    kname = '?'
    vrepr = None
    klass = q(val)
    if klass:
        nptr = q(klass + 0x10)
        kname = cstr(nptr, 48) if nptr else '?'
        if kname == 'Boolean':
            bb = read(val + 0x10, 1)
            vrepr = bool(bb[0]) if bb else None
        elif kname in ('Int32', 'UInt32', 'Int64', 'UInt64'):
            vrepr = i32(val + 0x10)
        elif kname in ('Single', 'Double'):
            fb = read(val + 0x10, 4)
            vrepr = struct.unpack('<f', fb)[0] if len(fb) == 4 else None
        elif kname == 'String':
            sl = i32(val + 0x10)
            vrepr = read(val + 0x14, min(sl * 2, 200)).decode('utf-16-le', 'replace') if sl and 0 < sl < 400 else ''
        else:
            vrepr = '<%s>' % kname
    items.append({'idx': idx, 'hash': khash, 'klass': kname, 'value': vrepr})

print('non-empty entries', len(items))
outp = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'const_runtime.json')
json.dump(items, open(outp, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
print('saved', outp)
for it in items:
    if it['hash'] in (-1296997210, 1983572651, 1851747565):
        print('HIT', it)
