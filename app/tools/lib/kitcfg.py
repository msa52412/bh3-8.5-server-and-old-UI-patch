# -*- coding: utf-8 -*-
"""kitcfg —— 工具包里唯一的路径/环境解析层。

为什么要这一层
--------------
原来的四个 IDA 工具各自写死了 `D:\\BH3\\8.5\\re\\ida\\UserAssembly.i64`。
写死路径的代价不是"不通用"，而是**错了不报错**：换了目录、换了 IDB，
脚本会去开一个不存在的文件，或者更糟，开了一个旧文件然后在上面写名字。
所以这里只做两件事：把所有路径收敛到一个来源，且在路径不存在时**立刻抛错**，
而不是让下游拿 None 继续跑。

优先级：环境变量 > kit.json > 内置默认值（相对 kit 根目录）。
环境变量只为人手临时改路径用，例如：
    set BH3KIT_IDB=D:\\other\\UserAssembly.i64

IDA 侧脚本怎么用
----------------
IDA 自带的 python 里没有这个包，所以每个脚本开头要自己把 lib 挂上去：

    import os, sys
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(
        os.path.abspath(__file__))), "lib"))
    import kitcfg
"""
import json
import os

KIT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def _load_cfg():
    p = os.path.join(KIT, "kit.json")
    if not os.path.isfile(p):
        return {}
    try:
        with open(p, encoding="utf-8") as f:
            return json.load(f)
    except Exception:
        return {}


CFG = _load_cfg()


def _abs(v):
    v = os.path.expanduser(v)
    if not os.path.isabs(v):
        v = os.path.join(KIT, v)
    return os.path.normpath(v)


def get(env_key, cfg_key, default):
    v = os.environ.get(env_key) or CFG.get(cfg_key) or default
    return _abs(str(v))


def int_of(cfg_key, default):
    v = CFG.get(cfg_key)
    if v is None:
        return default
    if isinstance(v, int):
        return v
    return int(str(v), 0)


# ---- 目录与文件 ----
IDB = get("BH3KIT_IDB", "idb", "idb/UserAssembly.i64")
IDAPY = get("BH3KIT_PY", "ida_python",
            r"C:\nor\IDA94ProBable_CN\python311\python.exe")
# IDADIR 是 idalib 找 idalib.dll 的唯一依据，指错了报的是
# "Cannot load IDA library file"，看着像版本不对，其实是路径。
# IDA 的 python 在 <IDA>/python311/python.exe，所以往上两级。
IDADIR = get("BH3KIT_IDADIR", "idadir",
             os.path.dirname(os.path.dirname(IDAPY)))
DATA = get("BH3KIT_DATA", "data", "data")
WORK = get("BH3KIT_WORK", "work", "work")
DUMP = get("BH3KIT_DUMP", "dump", "dump")
DLL = get("BH3KIT_DLL", "dll", "bin/bh3rpc.dll")
GAME = get("BH3KIT_GAME", "game_exe", "../app/client/BH3.exe")

# ---- 目标模块 ----
MODULE = CFG.get("module", "UserAssembly.dll")
BASE = int_of("image_base", 0x180000000)
EXPECT_FUNCS = int_of("expect_funcs", 741883)

# ---- 流水线中间表 ----
# PIPE 是"含 dump/ 与 out/ 的项目根"，与原来的 re/ 同构：上游脚本里
# os.path.join(ROOT, "dump") 与 OUT 都按这个假设写，保持同构就不用改逻辑。
PIPE = get("BH3KIT_PIPE", "pipeline_root", "work/pipeline")
PIPE_OUT = os.path.join(PIPE, "out")
PIPE_DUMP = get("BH3KIT_DUMP", "dump", "dump")

# 名字/类型清单的文件名（data 目录下）
NAMES_TSV = CFG.get("names_tsv", "idb_name_apply.tsv")
TYPES_TSV = CFG.get("types_tsv", "idb_type_apply.tsv")
F64_TSV = CFG.get("f64_tsv", "idb_type_apply_f64.tsv")


def ensure_work(*sub):
    """返回 work 下的子目录并确保存在。IDA 工具的分段保存日志都落在这里。"""
    p = os.path.join(WORK, *sub) if sub else WORK
    os.makedirs(p, exist_ok=True)
    return p


def data(*parts):
    return os.path.join(DATA, *parts)


def require(path, what):
    """路径必须是**文件**。不存在就抛，不返回 False 让调用者自己判断。"""
    if not os.path.isfile(path):
        raise SystemExit("缺少%s：%s\n"
                         "  改 %s 里的 %s 字段，或设环境变量 %s"
                         % (what, path, os.path.join(KIT, "kit.json"),
                            _hint_key(path), _hint_env(path)))
    return path


def _hint_key(path):
    if path == IDB:
        return '"idb"'
    if path == IDAPY:
        return '"ida_python"'
    if path == DLL:
        return '"dll"'
    if path == GAME:
        return '"game_exe"'
    return '"?"'


def _hint_env(path):
    if path == IDB:
        return "BH3KIT_IDB"
    if path == IDAPY:
        return "BH3KIT_PY"
    if path == DLL:
        return "BH3KIT_DLL"
    if path == GAME:
        return "BH3KIT_GAME"
    return "?"


def summary():
    rows = [
        ("kit 根目录", KIT),
        ("kit.json", os.path.join(KIT, "kit.json")),
        ("IDB", IDB),
        ("IDA python", IDAPY),
        ("数据目录", DATA),
        ("工作目录", WORK),
        ("dump 快照", DUMP),
        ("agent dll", DLL),
        ("游戏 exe", GAME),
        ("目标模块", MODULE),
        ("image base", "0x%X" % BASE),
        ("期望函数数", str(EXPECT_FUNCS)),
    ]
    return rows
