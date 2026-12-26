r"""Runtime retarget of the Katana_M43 (24244) weapon row's three prop slots.

Why: 24241~24244 is an unreleased/placeholder 6-star katana. Its own skills
(1160 active, 2211/2212 passives) have NO baked entry in the client skill
registry, so they can never render a panel entry or run an ability. The row
itself exists in the client WeaponData blob, so the only fix is to point its
prop slots at skills that ARE baked.

Layout verified against the live client blob (28 bytes per slot):
    +0x00 int32   skillID
    +0x04 float   param1        +0x10 float  param1Add
    +0x08 float   param2        +0x14 float  param2Add
    +0x0C float   param3        +0x18 float  param3Add
    slot1 at A, slot2 at A+0x1C, slot3 at A+0x38

Usage:
    python keqing_m43_kit.py --list
    python keqing_m43_kit.py --kit wave            # 一次性打补丁（推荐）
    python keqing_m43_kit.py --kit wave --wait 300 # 等游戏登录后自动打
    python keqing_m43_kit.py --restore
    python keqing_m43_kit.py --watch               # 常驻守护（不推荐，占 CPU）

GM 面板入口（app\server\gm_hooks.json 的 _keqing-m43-* 条目调的就是这个）：
    python keqing_m43_kit.py --gm --kit wave       # 一次扫描即返回，不等待
    python keqing_m43_kit.py --gm --kit m42
    python keqing_m43_kit.py --gm --restore
    python keqing_m43_kit.py --gm --dry-run        # 只读，打印三个槽当前值
    --gm 与交互式的区别：不 wait、不轮询、只扫 Unity 堆段就下结论
    （GM 的 hook 是同步 HTTP，页面会一直等到进程退出）；
    退出码 2=没开游戏 3=没权限 4=表不在内存 5=命中歧义 6=没原始备份 7=写入被拒

Session only: the blob is process memory, nothing on disk is touched.
Close BH3 and the original values are back.
"""
import argparse, ctypes as C, ctypes.wintypes as W, json, struct, sys, time
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent          # ...\app（8.5 布局）
DATA = ROOT / "server" / "Resources" / "ExcelOutput" / "WeaponData.json"
STATE = Path(__file__).resolve().parent / ".keqing_m43_kit.json"
TARGET_ID = 24244
SLOT = 0x1C
SLOT_COUNT = 3
ROW_LEN = SLOT * SLOT_COUNT

# kit name -> (slot1 skill, slot2 skill, slot3 skill); 0 = leave empty
KITS = {
    # wanted end state: only the sword-wave active (1159), no passives
    "wave": (1159, 0, 0),
    # proven: M42 active (sword wave) + M42 passive
    "m42": (1159, 2210, 0),
    # Keqing sword wave + the two real passives copied from 劫灭无烬 (24024)
    "jm": (1159, 2135, 2136),
    # 劫灭无烬 exact kit, no sword wave
    "jmfull": (1107, 2135, 2136),
}
DEFAULT_KIT = "wave"
# skill -> weapon row the params are copied from (must be the same rarity line)
SOURCE = {1159: 21444, 2210: 21444, 1107: 24024, 2135: 24024, 2136: 24024}

# 行首三元组的全部已知取值：(s1, s2, s3, prop1Param1)。
# 客户端每次重载武器表都是**原样**那一行；把打过补丁的状态也认下来，
# 是为了「同一局里重复双击」时能认出「已经是目标态」而不是报命中 0 处。
# 第四个字段把 (1159,0,0) 这种天然有歧义的组合钉死。
ALIASES = [
    (1160, 2211, 2212, 21.76419),   # 原样
    (1159, 2135, 2136, 0.126805),   # --kit jm
    (1159, 2210, 0, 0.126805),      # --kit m42
    (1159, 0, 0, 0.126805),         # --kit wave（本工具目标态）
]

# 曾经的「Unity 堆段 = 0x7000_0000_0000 起」是读错了位宽：实测命中的
# 0x7001efe3a01 只有 11 位十六进制（约 481 GB），而 0x7000_0000_0000 是
# 48 位（112 TB），根本不是一个地方。那一段里全是 0x7ff... 的 DLL 映像，
# 扫它等于白扫。现在按内存类型筛：武器表在 MEM_PRIVATE（Unity 原生/托管堆），
# IMAGE(639MB) 只做兜底。
MEM_PRIVATE = 0x20000
MEM_MAPPED = 0x40000
MEM_IMAGE = 0x1000000

k32 = C.WinDLL("kernel32", use_last_error=True)
k32.OpenProcess.restype = W.HANDLE
k32.OpenProcess.argtypes = [W.DWORD, W.BOOL, W.DWORD]
k32.ReadProcessMemory.argtypes = [W.HANDLE, C.c_void_p, C.c_void_p, C.c_size_t, C.POINTER(C.c_size_t)]
k32.WriteProcessMemory.argtypes = [W.HANDLE, C.c_void_p, C.c_void_p, C.c_size_t, C.POINTER(C.c_size_t)]
k32.CloseHandle.argtypes = [W.HANDLE]
k32.VirtualQueryEx.restype = C.c_size_t
k32.VirtualQueryEx.argtypes = [W.HANDLE, C.c_void_p, C.c_void_p, C.c_size_t]


class MBI(C.Structure):
    _fields_ = [("BaseAddress", C.c_void_p), ("AllocationBase", C.c_void_p),
                ("AllocationProtect", W.DWORD), ("RegionSize", C.c_size_t),
                ("State", W.DWORD), ("Protect", W.DWORD), ("Type", W.DWORD)]


class PE(C.Structure):
    _fields_ = [("dwSize", W.DWORD), ("cntUsage", W.DWORD), ("th32ProcessID", W.DWORD),
                ("th32DefaultHeapID", C.c_void_p), ("th32ModuleID", W.DWORD),
                ("cntThreads", W.DWORD), ("th32ParentProcessID", W.DWORD),
                ("pcPriClassBase", C.c_long), ("dwFlags", W.DWORD), ("szExeFile", W.WCHAR * 260)]


def find_pid():
    snap = k32.CreateToolhelp32Snapshot(2, 0)
    e = PE(); e.dwSize = C.sizeof(e)
    pid = None
    ok = k32.Process32FirstW(snap, C.byref(e))
    while ok:
        if e.szExeFile.lower() == "bh3.exe":
            pid = e.th32ProcessID
            break
        ok = k32.Process32NextW(snap, C.byref(e))
    k32.CloseHandle(snap)
    return pid


def load_weapons():
    return {x["ID"]: x for x in json.loads(DATA.read_text(encoding="utf-8"))}


# 8.5 的 WeaponData.json 字段名是混淆过的：每个 prop 槽 = 1 个技能 id + 6 个
# float（顺序与 7.0 一致：Param1, Param2, Param3, Param1Add, Param2Add, Param3Add）。
# 已核对：24244 原值 (1160/2211/2212, p1=21.764193)，21444 的 1159 p1=0.126805，
# 24024 的 2135/2136 也在同一套字段里。同时兼容 7.0 风格的 prop1ID/... 名字。
SLOT_KEYS_85 = [
    ("IAADPOLPIPG", ["CANPIFLJHNP", "KMJHPOOMGFH", "EKKOCHKBPJP", "BHFDMBKDKFI", "JBJEKDFHMII", "OGBPBAEGABD"]),
    ("OMLIBFNIJLO", ["KPBKELBHIAE", "FLCJAACMIFB", "OCMIIKNMFBI", "CCLOKADPJDF", "NMJHKHOHACJ", "EDHHIBKGDDH"]),
    ("ALOGJPEEDMB", ["HKCOAKMABOD", "OBPNKLCPMEE", "HLEINDDDKHL", "FFOMCPFDPKE", "KDLGBIODNIP", "GBKMCPPLBJD"]),
]


def _prop_vals(weapon, index):
    """One prop slot as [skillID, Param1, Param2, Param3, Param1Add, Param2Add, Param3Add]."""
    p = "prop%d" % index
    if (p + "ID") in weapon:
        return [weapon.get(p + "ID") or 0,
                weapon.get(p + "Param1") or 0, weapon.get(p + "Param2") or 0, weapon.get(p + "Param3") or 0,
                weapon.get(p + "Param1Add") or 0, weapon.get(p + "Param2Add") or 0, weapon.get(p + "Param3Add") or 0]
    idk, fks = SLOT_KEYS_85[index - 1]
    return [weapon.get(idk) or 0] + [weapon.get(k) or 0 for k in fks]


def slot_bytes(weapon, index):
    """Pack one 28-byte prop slot from a WeaponData row."""
    vals = _prop_vals(weapon, index)
    return struct.pack("<i", int(vals[0])) + struct.pack("<6f", *[float(v) for v in vals[1:]])


def build_kit(name):
    """Return 84 bytes for the three slots, plus a readable summary."""
    weapons = load_weapons()
    want = KITS[name]
    out = b""
    summary = []
    for i, sid in enumerate(want, start=1):
        if sid == 0:
            out += struct.pack("<i", 0) + b"\0" * 24
            summary.append((i, 0, "空槽"))
            continue
        owner = weapons.get(SOURCE.get(sid))
        owner_ids = [_prop_vals(owner, k)[0] for k in (1, 2, 3)] if owner else []
        if owner is None or sid not in owner_ids:
            raise SystemExit("技能 %d 不在来源武器 %s 上，拒绝写入" % (sid, SOURCE.get(sid)))
        idx = owner_ids.index(sid) + 1
        out += slot_bytes(owner, idx)
        summary.append((i, sid, "取自 %d 的槽%d" % (owner["ID"], idx)))
    return out, summary


def read(h, addr, size):
    buf = C.create_string_buffer(size)
    got = C.c_size_t()
    if not k32.ReadProcessMemory(h, C.c_void_p(addr), buf, size, C.byref(got)) or got.value not in (0, size):
        return None
    return buf.raw[:got.value] if got.value == size else None


def write(h, addr, data):
    buf = C.create_string_buffer(data)
    n = C.c_size_t()
    if not k32.WriteProcessMemory(h, C.c_void_p(addr), buf, len(data), C.byref(n)) or n.value != len(data):
        return False
    return read(h, addr, len(data)) == data


def iter_regions(h, lo=0, hi=0x7FFFFFFFFFFF, types=None):
    """Yield (base, size) of readable committed regions in [lo, hi).

    types 是 MEM_* 白名单：只想看私有堆就传 (MEM_PRIVATE,)，能把 IMAGE
    那 600 多 MB 的 DLL 映像整段跳过去。
    """
    addr = lo
    mbi = MBI()
    while k32.VirtualQueryEx(h, C.c_void_p(addr), C.byref(mbi), C.sizeof(mbi)):
        base = int(mbi.BaseAddress or 0)
        size = int(mbi.RegionSize or 0)
        if not size:
            break
        prot = mbi.Protect & 0xFF
        if (mbi.State == 0x1000 and prot not in (0, 1) and not (mbi.Protect & 0x100)
                and (types is None or mbi.Type in types)):
            yield base, size
        addr = base + size
        if addr > hi:
            break


def row_matches(h, va):
    """True when the 84 bytes at `va` match any known slot triple."""
    d = read(h, va, ROW_LEN)
    if not d:
        return False
    s1 = struct.unpack_from("<i", d, 0)[0]
    s2 = struct.unpack_from("<i", d, SLOT)[0]
    s3 = struct.unpack_from("<i", d, SLOT * 2)[0]
    p1 = struct.unpack_from("<f", d, 4)[0]
    for a1, a2, a3, ap in ALIASES:
        if (s1, s2, s3) == (a1, a2, a3) and abs(p1 - ap) <= 1e-4:
            return True
    return False


def scan(h, lo, hi, seen, hits, stats, chunk=0x400000, wide=True, types=None):
    """One pass over [lo, hi): find rows whose slot triple is a known alias.

    签名只有 4 字节（slot1 的技能 id），`wide` 决定要不要先做一次
    「紧跟的 prop1 参数」预筛：只按 id 找会拿到一万五千多个候选，
    每个都要再读 84 字节验证；先比一下 buf 里的 float 就能把候选砍到个位数。

    这里**不能用 8 字节精确签名**（id + 参数）——表里存的是手工抄的
    21.7642，和常量 21.76419 的 float32 表示差最后几位，字节比对会失配，
    表现成「一个候选都没有」。必须按容差比。
    """
    firsts = {}
    for a in ALIASES:
        firsts.setdefault(a[0], []).append(a[3])
    probes = [(struct.pack("<i", sid), params) for sid, params in firsts.items()]
    for base, size in iter_regions(h, lo, hi, types):
        stats["regions"] += 1
        stats["bytes"] += size
        off = 0
        carry = b""
        carry_len = 0
        while off < size:
            n = min(chunk, size - off)
            d = read(h, base + off, n)
            if d:
                buf = carry + d
                shift = base + off - carry_len
                for sig, params in probes:
                    p = 0
                    while True:
                        i = buf.find(sig, p)
                        if i < 0:
                            break
                        stats["cands"] += 1
                        va = shift + i
                        keep = True
                        if wide:
                            keep = i + 8 <= len(buf) and any(
                                abs(struct.unpack_from("<f", buf, i + 4)[0] - pv) <= 1e-4
                                for pv in params)
                        # 这里**不能**加 `va & 3 == 0` 的对齐过滤：行首在 Unity 的
                        # 紧凑字节缓冲里，实测会落在奇数偏移上（0x7001efe3a01），
                        # 一加对齐判断就整行搜不到，表现为「武器表不在内存里」。
                        if keep and va not in seen and row_matches(h, va):
                            seen.add(va)
                            hits.append(va)
                        p = i + 1
                carry = d[-3:]
                carry_len = len(carry)
            else:
                carry = b""
                carry_len = 0
            off += n


def locate_row(h, stats=None, fast=True, fallback=True):
    """Find the 24244 row head. Unity heap first, then the whole address space.

    三个阶段，命中即停：
      1) 只扫 MEM_PRIVATE（Unity 原生/托管堆，约 1.3 GB，1~4 秒）
      2) 全量（连 DLL 映像和 mmap 一起扫，兜底）
      3) 全量 + 不做参数预筛，直接 84 字节全比对（prop1 被运行时改过时）

    stats["stages"] 里留下每段的区数/MB/候选/耗时，GM 面板会打出来，
    方便一眼看出卡在哪一段。
    """
    if stats is None:
        stats = {}
    for k in ("regions", "bytes", "cands"):
        stats.setdefault(k, 0)
    stats["stages"] = []
    seen, hits = set(), []

    def stage(label, lo, hi, wide, types=None):
        st = {"regions": 0, "bytes": 0, "cands": 0}
        t0 = time.time()
        scan(h, lo, hi, seen, hits, st, wide=wide, types=types)
        for k in ("regions", "bytes", "cands"):
            stats[k] += st[k]
        stats["stages"].append((label, st["regions"], st["bytes"] >> 20, st["cands"],
                                int((time.time() - t0) * 1000), len(hits)))

    HI = 0x7FFFFFFFFFFF
    if fast:
        stage("私有堆", 0, HI, True, (MEM_PRIVATE,))
    if not hits and fallback:
        stage("全量", 0, HI, True)
    if not hits and fallback:
        stage("全量·宽松", 0, HI, False)
    return sorted(hits)


def dump(h, addr):
    d = read(h, addr, ROW_LEN)
    if not d:
        print("   读取失败")
        return
    for i in range(SLOT_COUNT):
        off = i * SLOT
        sid = struct.unpack_from("<i", d, off)[0]
        vals = struct.unpack_from("<6f", d, off + 4)
        print("   slot%d  id=%-6d p1=%-10.6g p2=%-10.6g p3=%-10.6g | add %-10.6g %-10.6g %-10.6g"
              % (i + 1, sid, vals[0], vals[1], vals[2], vals[3], vals[4], vals[5]))


def acquire(h, want_rows, deadline, quiet=False):
    """Poll until the weapon table is loaded. Returns (row, stats) or (None, stats)."""
    stats = {}
    while True:
        t0 = time.time()
        hits = locate_row(h, stats, fast=True)
        ms = int((time.time() - t0) * 1000)
        if hits:
            if not quiet:
                print("   扫描 %d 区 / %d MB / %d 候选 / %d ms -> 命中 %d 处"
                      % (stats["regions"], stats["bytes"] >> 20, stats["cands"], ms, len(hits)))
            return hits, stats
        if not quiet:
            sys.stdout.write("\r   等待武器表加载…… 已扫 %d MB  %d ms   "
                             % (stats["bytes"] >> 20, ms))
            sys.stdout.flush()
        if time.time() >= deadline:
            if not quiet:
                print()
            return [], stats
        time.sleep(5)


def keeper(kit, interval=2.0, idle_exit=6):
    """常驻守护（不推荐，占 CPU）。保留给需要全程兜底的场景。"""
    blob, _ = build_kit(kit)
    row = None
    h = None
    pid = None
    absent = 0
    print("watch: 目标槽位 %s，%gs 轮询，BH3 退出后自动结束" % (KITS[kit], interval))
    while True:
        cur = find_pid()
        if not cur:
            if pid is not None:
                absent += 1
                if absent >= idle_exit:
                    print("BH3 已退出，watcher 结束")
                    return 0
            time.sleep(interval)
            continue
        absent = 0
        if cur != pid:
            if h:
                k32.CloseHandle(h)
            h = k32.OpenProcess(0x438, False, cur)
            pid = cur
            row = None
            print("%s  attach pid=%d" % (time.strftime("%H:%M:%S"), cur))
            if not h:
                print("  打不开进程，需要管理员权限")
                time.sleep(interval)
                continue
            try:
                st = json.loads(STATE.read_text(encoding="utf-8"))
                if st.get("pid") == cur and isinstance(st.get("row"), int) \
                        and read(h, st["row"], len(blob)) == blob:
                    row = st["row"]
                    print("  沿用上次的地址 row=%#x" % row)
            except Exception:
                pass
        d = read(h, row, ROW_LEN) if row else None
        if d != blob:
            if d is None:
                row = None
            hits, _ = acquire(h, None, time.time() + 1, quiet=True)
            if len(hits) == 1:
                row = hits[0]
                before = read(h, row, len(blob))
                if before != blob and write(h, row, blob):
                    STATE.write_text(json.dumps({"pid": pid, "row": row, "kit": kit,
                                                 "original": (before or b"").hex()}, indent=2),
                                     encoding="utf-8")
                    print("%s  已写入 %s  row=%#x" % (time.strftime("%H:%M:%S"), KITS[kit], row))
        time.sleep(interval if row else max(interval, 6.0))


def read_state():
    """Read the last session record, or {} when there is none / it is corrupt."""
    try:
        return json.loads(STATE.read_text(encoding="utf-8"))
    except Exception:
        return {}


def gm_status():
    """GM 面板打开时自动问一句「现在开着吗」。

    只读上次记录的地址，**不做内存扫描**（否则每刷新一次面板都要等 5 秒）。
    地址失效（换场景/重登把表搬了家）就报「未知」，让玩家点一下按钮重新定位。
    结论行固定以「已开启 / 未开启 / 未知」开头，前端靠这三个词上色。
    """
    pid = find_pid()
    if not pid:
        print("未知：BH3.exe 没在运行")
        return 0

    h = k32.OpenProcess(0x438, False, pid)
    if not h:
        print("未知：打不开 BH3 进程（服务端权限不够）")
        return 0
    try:
        st = read_state()
        row = st.get("row")
        if st.get("pid") != pid or not isinstance(row, int):
            print("未开启：本局还没有打过补丁")
            return 0
        d = read(h, row, ROW_LEN)
        if not d:
            print("未知：上次记录的地址 %#x 已经失效，点一次『开启剑气』重新定位" % row)
            return 0
        ids = [struct.unpack_from("<i", d, i * SLOT)[0] for i in range(SLOT_COUNT)]
        if ids[0] == 1159:
            print("已开启：slot1=1159（剑气）  %d/%d/%d  row=%#x" % (ids[0], ids[1], ids[2], row))
        elif ids[0] == 1160:
            print("未开启：slot1=1160（原样）  %d/%d/%d  row=%#x" % (ids[0], ids[1], ids[2], row))
        else:
            print("未知：slot1=%d 认不出来  %d/%d/%d  row=%#x"
                  % (ids[0], ids[0], ids[1], ids[2], row))
        return 0
    finally:
        k32.CloseHandle(h)


def gm_main(a):
    """GM 面板入口（app\\server\\gm_hooks.json 里的 _keqing-m43-* 条目）。

    和交互式的区别只有三条：
      * 不等待 —— 一次扫描就出结论，没命中就把「下一步做什么」写清楚；
      * 不轮询 —— GM 的 hook 是同步 HTTP，页面会一直转圈到进程退出；
      * 输出留 [ OK ] / [FAIL] 前缀 —— 面板拿它给状态行上色。

    退出码：0 成功 / 2 没开游戏 / 3 没权限 / 4 表不在内存 / 5 命中歧义
           6 没原始备份 / 7 写入被拒
    """
    blob = None
    if not a.restore:
        blob, _ = build_kit(a.kit)
        print("目标 kit = %s  ->  槽位 %s" % (a.kit, KITS[a.kit]))

    pid = find_pid()
    if not pid:
        print("[FAIL] 没有正在运行的 BH3.exe")
        print("       先启动客户端、登录进主界面，打开武器详情界面（刻晴的 M43/24244），再点这个按钮。")
        return 2

    h = k32.OpenProcess(0x438, False, pid)
    if not h:
        print("[FAIL] 打不开 BH3 进程 (pid=%d)，服务端权限不够。" % pid)
        print("       用『一键启动.vbs』以管理员身份重开服务端 + 客户端。")
        return 3

    try:
        print("BH3 pid=%d" % pid)

        row = None
        try:
            st = json.loads(STATE.read_text(encoding="utf-8"))
            if st.get("pid") == pid and isinstance(st.get("row"), int) \
                    and read(h, st["row"], ROW_LEN) is not None:
                row = st["row"]
                print("沿用上次地址 row=%#x（省一次扫描）" % row)
        except Exception:
            pass

        if row is None:
            t0 = time.time()
            stats = {}
            # 先只扫 MEM_PRIVATE（Unity 原生/托管堆），没命中再连 DLL 映像、
            # mmap 一起扫。按 7.0 GM 说明：先在客户端打开武器详情界面（刻晴的 M43/24244），
            # 再由 GM 面板手动点按钮触发改写。
            hits = locate_row(h, stats, fast=True, fallback=True)
            total = int((time.time() - t0) * 1000)
            for label, rgn, mb, cand, ms, hit in stats.get("stages", []):
                print("  %-10s %5d 区 / %5d MB / %6d 候选 / %5.1f 秒 -> 累计命中 %d"
                      % (label, rgn, mb, cand, ms / 1000.0, hit))
            print("  定位总耗时 %.1f 秒" % (total / 1000.0))
            if not hits:
                print("[FAIL] 没找到 24244 这一行。")
                print("       武器表还没就绪 —— 客户端还在登录 / 加载界面，或还没打开武器详情界面。")
                print("       进主界面后打开武器详情界面（刻晴的 M43/24244）再点一次。")
                return 4
            if len(hits) > 1:
                print("[FAIL] 命中 %d 处，拒绝盲写：%s"
                      % (len(hits), " ".join(hex(x) for x in hits)))
                return 5
            row = hits[0]
            # 只补地址，别把已有会话的 original 冲掉 —— 否则「先打 m42、再打
            # wave」之后点还原，会还原成 m42 的样子而不是出厂值。
            prev = read_state()
            rec = {"pid": pid, "row": row, "kit": a.kit}
            if prev.get("pid") == pid and prev.get("row") == row and prev.get("original"):
                rec["original"] = prev["original"]
            STATE.write_text(json.dumps(rec, indent=2), encoding="utf-8")

        print("行首 %#x，当前：" % row)
        dump(h, row)

        if a.restore:
            saved = read_state()
            if saved.get("pid") != pid or saved.get("row") != row or not saved.get("original"):
                print("[FAIL] 这一局没留下原始内容，还原不了。")
                print("       关掉客户端就是原样（内存改动从来不落盘）。")
                return 6
            if not write(h, row, bytes.fromhex(saved["original"])):
                print("[FAIL] 还原写入失败。")
                return 7
            print("[ OK ] 已写回原始 %d 字节。" % ROW_LEN)
            return 0

        cur = read(h, row, ROW_LEN)
        if cur == blob:
            print("[ OK ] 已经是这个状态，不用重复写。")
            print("       进战斗普攻验证；面板没刷新就把刀卸下再装上。")
            return 0
        if a.dry_run:
            print("[ OK ] 只读检查完毕，没有写入。")
            return 0
        if not write(h, row, blob):
            print("[FAIL] 写入被拒（内存只读或被保护）。")
            return 7

        # original 只记第一次：连续换几次 kit 之后，「还原」仍回到出厂那 84 字节
        prev = read_state()
        if prev.get("pid") == pid and prev.get("row") == row and prev.get("original"):
            orig = prev["original"]
        else:
            orig = (cur or b"").hex()
        STATE.write_text(json.dumps({"pid": pid, "row": row, "kit": a.kit,
                                     "original": orig}, indent=2),
                         encoding="utf-8")
        print("[ OK ] 已写入 %d 字节，回读：" % ROW_LEN)
        dump(h, row)
        print("进战斗普攻确认剑气；面板没刷新就把刀卸下再装上。关游戏即还原。")
        return 0
    finally:
        k32.CloseHandle(h)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--kit", choices=sorted(KITS), default=DEFAULT_KIT)
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--restore", action="store_true")
    ap.add_argument("--list", action="store_true")
    ap.add_argument("--watch", action="store_true", help="常驻守护（占 CPU，非必要不用）")
    ap.add_argument("--wait", type=int, default=0, metavar="SEC",
                    help="最多等这么多秒，等游戏启动 / 登录 / 武器表加载")
    ap.add_argument("--no-fast", action="store_true", help="跳过私有堆优先，直接全量扫描")
    ap.add_argument("--gm", action="store_true",
                    help="GM 面板模式：一次扫描即返回、不等待、输出 [ OK ]/[FAIL] 前缀")
    ap.add_argument("--gm-status", action="store_true",
                    help="GM 面板状态行：只读上次地址，不扫描，输出 已开启/未开启/未知")
    a = ap.parse_args()

    if a.gm_status:
        return gm_status()

    if a.gm:
        return gm_main(a)

    if a.list:
        for k, v in KITS.items():
            print("  %-8s slots -> %s" % (k, v))
        return 0

    if a.watch:
        return keeper(a.kit)

    blob, summary = build_kit(a.kit)
    deadline = time.time() + a.wait

    print("== 刻晴 M43 武器槽运行时补丁 ==")
    print("目标 kit = %s" % a.kit)
    for i, sid, src in summary:
        print("   slot%d  %-6d %s" % (i, sid, src))
    print()

    # 1) 等进程
    pid = find_pid()
    while not pid and time.time() < deadline:
        print("   等待 BH3.exe 启动……")
        time.sleep(3)
        pid = find_pid()
    if not pid:
        print("[FAIL] 没找到 BH3.exe。请先开游戏，登录到主界面后再运行。")
        return 2

    h = k32.OpenProcess(0x438, False, pid)
    if not h:
        print("[FAIL] 打不开 BH3 进程 (pid=%d)，需要管理员权限运行。" % pid)
        return 3

    try:
        print("BH3 pid=%d" % pid)

        # 2) 先看上次记录的地址还能不能用（同一局重复运行的情况）
        row = None
        try:
            st = json.loads(STATE.read_text(encoding="utf-8"))
            if st.get("pid") == pid and isinstance(st.get("row"), int):
                if read(h, st["row"], ROW_LEN) is not None:
                    row = st["row"]
                    print("   沿用上次记录的地址 row=%#x" % row)
        except Exception:
            pass

        # 3) 定位（必要时等武器表加载）
        if row is None or read(h, row, ROW_LEN) is None:
            row = None
            hits, stats = acquire(h, None, deadline)
            if not hits:
                print("[FAIL] 没找到 24244 这一行。")
                print("       常见原因：客户端还在登录/加载界面（武器表尚未就绪）、没打开武器详情界面，或没有以管理员运行。")
                print("       建议：进主界面后打开武器详情界面再运行。")
                return 4
            if len(hits) > 1:
                print("[FAIL] 命中 %d 处，无法确定目标：%s" % (len(hits), [hex(x) for x in hits]))
                return 5
            row = hits[0]
            STATE.write_text(json.dumps({"pid": pid, "row": row, "kit": a.kit}, indent=2),
                             encoding="utf-8")

        print("行首 %#x，当前内容：" % row)
        dump(h, row)

        if a.restore:
            st = STATE
            if not st.is_file():
                print("[FAIL] 没有状态文件，无法还原")
                return 6
            saved = json.loads(st.read_text(encoding="utf-8"))
            if saved.get("pid") != pid or saved.get("row") != row:
                print("[FAIL] 状态属于另一个会话 (pid=%s)" % saved.get("pid"))
                return 6
            if not saved.get("original"):
                print("[FAIL] 状态里没有原始内容")
                return 6
            if not write(h, row, bytes.fromhex(saved["original"])):
                print("[FAIL] 还原写入失败")
                return 7
            print("[ OK ] 已写回原始 %d 字节" % ROW_LEN)
            return 0

        cur = read(h, row, ROW_LEN)
        if cur == blob:
            print("[ OK ] 已经是目标状态，无需重复写入。")
            print("       进战斗确认剑气；若面板没刷新，卸下再装上这把刀。")
            return 0

        if a.dry_run:
            print("dry-run：未写入")
            return 0

        if not write(h, row, blob):
            print("[FAIL] 写入失败（内存可能只读，或被反作弊保护）")
            return 7

        STATE.write_text(json.dumps({"pid": pid, "row": row, "kit": a.kit,
                                     "original": (cur or b"").hex()}, indent=2), encoding="utf-8")
        print("[ OK ] 已写入，回读校验：")
        dump(h, row)
        print()
        print("下一步：进战斗试普攻，应该出剑气。面板没刷新就把刀卸下再装上。")
        print("关闭 BH3 即自动还原（内存改动不落盘）。")
        return 0
    finally:
        k32.CloseHandle(h)


if __name__ == "__main__":
    sys.exit(main())
