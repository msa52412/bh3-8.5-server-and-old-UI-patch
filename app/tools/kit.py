#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""kit.py —— BH3 8.5 逆向工具包的统一入口。

    python kit.py doctor                     # 先跑这个：环境/数据/IDB 是否齐
    python kit.py build [--clean]            # 用 zig 从 build/bh3rpc.c 编 bin/bh3rpc.dll

    python kit.py idb names  [--dry]         # 名字回写（79,455 条）
    python kit.py idb types  [--dry] [--list data/xxx.tsv] [--tag t]
                                             # 类型回写（返回 + 形参）
    python kit.py idb verify [--n 5000]      # 重开 IDB 复核三项判据
    python kit.py idb revert-ret             # 回滚 work/idb/revert_ret.tsv 里的返回类型
    python kit.py idb pseudo 0xF19A0 [...]   # 打印指定 RVA 的反编译代码

    python kit.py live info                  # 活进程：基址/模块/pid
    python kit.py live self-test             # 活进程：哑进程自测 A–G（不需要游戏）
    python kit.py live read 0x7FF6... 64
    python kit.py live find 48656C6C 8
    python kit.py live watch 300 info        # 守着 BH3.exe 出现并注入，再执行
    python kit.py dump read 0x500009D3DB0 64 # 读离线快照
    python kit.py pipe                    # 列出流水线脚本（S1–S9）

所有路径来自 kit.json（见 lib/kitcfg.py），本文件不含任何绝对路径。
"""
import os
import subprocess
import sys

KIT = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(KIT, "lib"))
import kitcfg

IDA = os.path.join(KIT, "ida")
LIVE = os.path.join(KIT, "live")
PIPE = os.path.join(KIT, "pipeline")


def head(t):
    print("=" * 64)
    print(t)
    print("=" * 64)


def run(cmd, cwd=None, show=True):
    if show:
        print("$ " + " ".join(_q(c) for c in cmd))
    sys.stdout.flush()
    return subprocess.call(cmd, cwd=cwd or KIT)


def _q(s):
    s = str(s)
    return '"%s"' % s if (" " in s or not s) else s


def run_ida(script, args):
    """用 IDA 自带的 python 跑脚本。必须显式传 IDADIR，否则 idapro 找不到安装目录。"""
    kitcfg.require(kitcfg.IDAPY, "IDA 自带 python")
    env = dict(os.environ)
    env["IDADIR"] = kitcfg.IDADIR
    path = os.path.join(IDA, script)
    if not os.path.isfile(path):
        raise SystemExit("缺脚本：%s" % path)
    cmd = [kitcfg.IDAPY, path] + [str(a) for a in args]
    if "--quiet" not in args:
        print("$ " + _q(kitcfg.IDAPY) + " " + os.path.join("ida", script)
              + (" " + " ".join(_q(a) for a in args) if args else ""))
    sys.stdout.flush()
    return subprocess.call(cmd, cwd=KIT, env=env)


# ---------------------------------------------------------------- doctor

def doctor():
    ok = 0
    bad = 0

    def chk(label, path, kind="file", required=True):
        nonlocal ok, bad
        exists = os.path.isfile(path) if kind == "file" else os.path.isdir(path)
        if exists:
            extra = ""
            if kind == "file":
                extra = "  %.1f MB" % (os.path.getsize(path) / 1048576.0)
            print("  [ok]   %-12s %s%s" % (label, path, extra))
            ok += 1
        elif required:
            print("  [MISS] %-12s %s" % (label, path))
            bad += 1
        else:
            print("  [warn] %-12s %s（可选，用到时再配）" % (label, path))
        return exists

    head("kit 环境自检")
    print("  kit 根目录   %s" % KIT)
    print("  kit.json     %s" % ("已加载" if kitcfg.CFG else "缺失/为空（用内置默认）"))
    print("  python       %s" % sys.version.split()[0])
    print()
    chk("IDB", kitcfg.IDB)
    chk("IDA python", kitcfg.IDAPY)
    chk("数据目录", kitcfg.DATA, "dir")
    print()

    print("  数据清单：")
    for name, need in ((kitcfg.NAMES_TSV, True), (kitcfg.TYPES_TSV, True),
                       (kitcfg.F64_TSV, False)):
        p = kitcfg.data(name)
        if os.path.isfile(p):
            with open(p, encoding="utf-8", errors="replace") as f:
                n = sum(1 for _ in f)
            print("    [ok]   %-26s %8d 行" % (name, n))
            ok += 1
        elif need:
            print("    [MISS] %-26s %s" % (name, p))
            bad += 1
        else:
            print("    [warn] %-26s 缺（可选）" % name)
    print()

    chk("agent dll", kitcfg.DLL)
    chk("游戏 exe", kitcfg.GAME, required=False)
    chk("dump 快照", kitcfg.DUMP, "dir", required=False)
    print()
    print("  目标模块：%s   image base 0x%X   期望函数 %d"
          % (kitcfg.MODULE, kitcfg.BASE, kitcfg.EXPECT_FUNCS))
    print()
    if bad:
        print("结论：%d 项就绪，%d 项缺失 —— 先改 kit.json（见上面 MISS 行）" % (ok, bad))
        return 1
    print("结论：%d 项就绪，可以开工" % ok)
    return 0


# ---------------------------------------------------------------- build

def build(clean=False):
    src = os.path.join(KIT, "build", "bh3rpc.c")
    zig = os.environ.get("BH3KIT_ZIG") or kitcfg.CFG.get("zig")
    if zig:
        zig = zig if os.path.isabs(zig) else os.path.join(KIT, zig)
    else:
        # 允许沿用上层仓库里的便携 zig（kit 不重复塞 200 MB 工具链）。
        # 不能只查固定层级：kit 可能被放在 app/client/ 下（运行时包），
        # 那时 re/ 在往上第三级，写死一层就找不到。
        p = KIT
        zig = None
        for _ in range(5):
            for cand in (os.path.join(p, "toolchain", "zig.exe"),
                         os.path.join(p, "re", "toolchain",
                                      "zig-x86_64-windows-0.17.1", "zig.exe")):
                if os.path.isfile(cand):
                    zig = cand
                    break
            if zig:
                break
            p = os.path.dirname(p)
    if not os.path.isfile(src):
        raise SystemExit("缺源码：%s" % src)
    if not zig or not os.path.isfile(zig):
        print("找不到 zig。三种办法任选：")
        print("  1) kit.json 里加 \"zig\": \"<zig.exe 绝对路径>\"")
        print("  2) set BH3KIT_ZIG=<zig.exe 绝对路径>")
        print("  3) 不编，直接用 bin/bh3rpc.dll（已附带可用版本）")
        return 2
    out = kitcfg.DLL
    os.makedirs(os.path.dirname(out), exist_ok=True)
    if clean and os.path.isfile(out):
        os.remove(out)
    cmd = [zig, "cc", "-target", "x86_64-windows-gnu", "-shared", "-O2",
           "-o", out, src, "-lpsapi"]
    head("编译 bin/%s" % os.path.basename(out))
    rc = run(cmd, cwd=os.path.join(KIT, "build"))
    if rc == 0 and os.path.isfile(out):
        # zig 会在输出目录留 .lib/.pdb 两个副产物，工具包不需要
        for side in (out[:-4] + ".lib", out[:-4] + ".pdb"):
            try:
                if os.path.isfile(side):
                    os.remove(side)
            except OSError:
                pass
        print("ok  %.1f KB  %s" % (os.path.getsize(out) / 1024.0, out))
    return rc


# ---------------------------------------------------------------- main

USAGE = """用法：
  python kit.py doctor
  python kit.py build [--clean]
  python kit.py idb {names|types|verify|revert-ret|pseudo}
  python kit.py live {info|self-test|read|write|find|regions|mods|dump|cmp|klass|watch}
  python kit.py dump {read|ptr|str|find|mods}
  python kit.py pipe {脚本|--list}
(不带参数时打印本页；各子命令的更多参数透传给 ida/ live/ 下的脚本)"""


def main():
    a = sys.argv[1:]
    if not a or a[0] in ("-h", "--help", "help"):
        print(__doc__)
        return 0

    verb = a[0]
    if verb == "doctor":
        return doctor()

    if verb == "build":
        return build(clean="--clean" in a)

    if verb == "idb":
        if len(a) < 2:
            print(USAGE)
            return 2
        sub = a[1]
        rest = a[2:]
        if sub == "names":
            return run_ida("ida_apply_names.py", rest)
        if sub == "types":
            return run_ida("ida_apply_types.py", rest)
        if sub == "verify":
            return run_ida("ida_verify_types.py", rest)
        if sub == "revert-ret":
            lst = os.path.join(kitcfg.ensure_work("idb"), "revert_ret.tsv")
            if not os.path.isfile(lst):
                raise SystemExit(
                    "缺回滚清单：%s\n"
                    "  格式：rva<TAB>idx<TAB>旧类型<TAB>回滚到（idx=0 表示返回类型）\n"
                    "  由 apply 的日志筛出来，例如：\n"
                    "    awk -F'\\t' '$4==\"ok\" && $8==\"ret_fp_ss\"{print $1\"\\t0\\t__int64\"}' "
                    "work/idb/idb_type_apply_log_full.tsv > %s" % (lst, lst))
            return run_ida("ida_revert_ret.py", rest)
        if sub == "pseudo":
            return run_ida("ida_show_pseudo.py", rest)
        print("未知 idb 子命令：%s" % sub)
        print(USAGE)
        return 2

    if verb == "pipe":
        if len(a) < 2:
            names = sorted(f[:-3] for f in os.listdir(PIPE)
                           if f.endswith(".py") and not f.startswith("_"))
            print("用法：python kit.py pipe <脚本> [参数...]")
            print("可用脚本：\n  " + "\n  ".join(names))
            return 2
        name = a[1]
        if not name.endswith(".py"):
            name += ".py"
        path = os.path.join(PIPE, name)
        if not os.path.isfile(path):
            raise SystemExit("pipeline 里没有 %s" % name)
        # 中间表落在 kitcfg.PIPE 下（默认 work/pipeline/out）
        kitcfg.ensure_work("pipeline")
        os.makedirs(kitcfg.PIPE_OUT, exist_ok=True)
        return run([sys.executable, path] + a[2:])

    if verb == "live":
        args = a[1:]
        # 子命令写法统一成脚本自己的开关：live self-test -> --self-test
        if args and args[0] == "self-test":
            args[0] = "--self-test"
        if args and args[0] == "relaunch":
            # 重启客户端 + 预注入，等价于 一键启动-客户端.vbs 的核心动作
            return run([sys.executable, os.path.join(LIVE, "relaunch.py")] + args[1:])
        return run([sys.executable, os.path.join(LIVE, "bh3rpc.py")] + args)
    if verb == "dump":
        return run([sys.executable, os.path.join(LIVE, "dump85.py")] + a[1:])

    print("未知命令：%s" % verb)
    print(USAGE)
    return 2


if __name__ == "__main__":
    sys.exit(main())
