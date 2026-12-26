# -*- coding: utf-8 -*-
r"""把一份可独立运行的 Python 运行时复制到 <app>\tools\python。

为什么需要
----------
一键启动 / 停止脚本用 Python 写（进程、端口、注册表、超时轮询都是普通代码，
比 bat 可靠得多）。但启动链要提权，提权后的环境变量 / PATH 不一定还是用户
那一套，系统 Python 也可能被卸载或升级。所以把解释器连同标准库一起搬进
app 目录，启动器只认 <app>\tools\python\python.exe，到哪台机器都能跑。

复制的范围（只挑运行必需的，不带 site-packages / test / tkinter）：
    python.exe  python3.dll  python3xx.dll  vcruntime*.dll
    DLLs\   标准库扩展模块（_socket / _ssl / _sqlite3 ...），跳过 tk 相关
    Lib\    标准库，跳过 site-packages / test / idlelib / tkinter / ensurepip

用法：
    python app\_launch\bootstrap_python.py            # 自动找源并复制
    python app\_launch\bootstrap_python.py --force    # 覆盖已有目录
    python app\_launch\bootstrap_python.py --source "C:\Python312"
"""

import argparse
import os
import shutil
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
APP = os.path.dirname(HERE)                 # <root>\app
DST = os.path.join(APP, "tools", "python")

# 标准库里用不到的大件，跳过能省 40+ MB
SKIP_LIB = {
    "site-packages", "test", "tests", "idlelib", "tkinter", "turtledemo",
    "ensurepip", "lib2to3", "pydoc_data", "distutils", "unittest",
    "sqlite3", "curses", "asyncio", "multiprocessing", "concurrent",
    "venv", "__pycache__", "config-3.12-x86_64-linux-gnu",
}

# 需要保留的 Lib 子目录（上面的跳过列表与这里取交集时，这里优先）
KEEP_LIB = {"sqlite3", "asyncio", "multiprocessing", "concurrent", "unittest", "venv"}

SKIP_DLL = {"_tkinter.pyd", "tcl86t.dll", "tk86t.dll", "tk86.dll", "tcl86.dll"}


def say(msg=""):
    print(msg)


def find_source(explicit=None):
    """找一个能用的 CPython 安装目录（含 python.exe + Lib\\os.py）。"""
    candidates = []
    if explicit:
        candidates.append(explicit)
    for p in (sys.base_prefix, sys.prefix):
        if p:
            candidates.append(p)
    # 常见安装位置
    local = os.environ.get("LOCALAPPDATA")
    if local:
        for v in ("Python313", "Python312", "Python311", "Python310"):
            candidates.append(os.path.join(local, "Programs", "Python", v))
    for base in (r"C:\Python313", r"C:\Python312", r"C:\Python311", r"C:\Python310"):
        candidates.append(base)

    seen = set()
    for c in candidates:
        if not c:
            continue
        c = os.path.abspath(c)
        key = c.lower()
        if key in seen:
            continue
        seen.add(key)
        exe = os.path.join(c, "python.exe")
        if os.path.isfile(exe) and os.path.isfile(os.path.join(c, "Lib", "os.py")):
            return c
    return None


def copy_file(src, dst):
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    shutil.copy2(src, dst)


def copy_tree(src, dst, skip_dirs=None, skip_files=None):
    skip_dirs = skip_dirs or set()
    skip_files = skip_files or set()
    copied = 0
    for root, dirs, files in os.walk(src):
        rel = os.path.relpath(root, src)
        if rel == ".":
            rel = ""
        parts = [p for p in rel.split(os.sep) if p]
        # 顶层跳过名单
        dirs[:] = [d for d in dirs if not (len(parts) == 0 and d in skip_dirs)]
        dirs[:] = [d for d in dirs if d != "__pycache__"]
        for f in files:
            if f in skip_files:
                continue
            s = os.path.join(root, f)
            d = os.path.join(dst, rel, f) if rel else os.path.join(dst, f)
            try:
                copy_file(s, d)
                copied += 1
            except Exception:
                pass
    return copied


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--source", default=None, help="源 Python 安装目录")
    ap.add_argument("--force", action="store_true", help="目标已存在时先删除")
    args = ap.parse_args()

    say("=== 复制 Python 运行时 ===")
    src = find_source(args.source)
    if not src:
        say("[FAIL] 没找到可用的 Python 安装目录，请用 --source 指定")
        return 1
    say("  源目录 : %s" % src)
    say("  目标   : %s" % DST)

    exe_src = os.path.join(src, "python.exe")
    ver = subprocess.run([exe_src, "-c", "import sys;print(sys.version.split()[0])"],
                         capture_output=True, text=True)
    say("  版本   : %s" % (ver.stdout.strip() or "?"))

    if os.path.isdir(DST):
        if not args.force:
            say("  目标已存在，改用 --force 覆盖（本次先校验现有运行时）")
            return verify(DST)
        shutil.rmtree(DST, ignore_errors=True)
    os.makedirs(DST, exist_ok=True)

    # 1) 解释器本体 + 依赖 DLL
    total = 0
    for name in os.listdir(src):
        low = name.lower()
        if low.startswith("python") and low.endswith(".exe"):
            copy_file(os.path.join(src, name), os.path.join(DST, name))
            total += 1
        elif low.endswith(".dll") and (
                low.startswith("python") or low.startswith("vcruntime")
                or low.startswith("vcomp")):
            copy_file(os.path.join(src, name), os.path.join(DST, name))
            total += 1
    say("  解释器文件 : %d 个" % total)

    # 2) DLLs（扩展模块）
    dlls = os.path.join(src, "DLLs")
    if os.path.isdir(dlls):
        n = copy_tree(dlls, os.path.join(DST, "DLLs"), skip_files=SKIP_DLL)
        say("  DLLs       : %d 个文件" % n)

    # 3) 标准库
    lib = os.path.join(src, "Lib")
    if not os.path.isdir(lib):
        say("[FAIL] 源目录里没有 Lib")
        return 1
    skip = SKIP_LIB - KEEP_LIB
    n = copy_tree(lib, os.path.join(DST, "Lib"), skip_dirs=skip)
    say("  Lib        : %d 个文件" % n)

    for extra in ("LICENSE.txt",):
        p = os.path.join(src, extra)
        if os.path.isfile(p):
            copy_file(p, os.path.join(DST, extra))

    return verify(DST)


def verify(dst):
    exe = os.path.join(dst, "python.exe")
    if not os.path.isfile(exe):
        say("[FAIL] 复制后找不到 python.exe")
        return 1
    probe = (
        "import sys, json, socket, subprocess, winreg, ctypes, http.server\n"
        "print(sys.executable)\n"
        "print(sys.version.split()[0])\n"
    )
    r = subprocess.run([exe, "-c", probe], capture_output=True, text=True)
    if r.returncode != 0:
        say("[FAIL] 复制后的解释器无法运行：")
        say((r.stderr or "").strip()[:800])
        return 1
    lines = [l for l in r.stdout.splitlines() if l.strip()]
    say("  [ OK ] %s  (Python %s, 标准库可用)" % (lines[0], lines[1] if len(lines) > 1 else "?"))
    size = 0
    for root, _d, files in os.walk(dst):
        for f in files:
            try:
                size += os.path.getsize(os.path.join(root, f))
            except OSError:
                pass
    say("  体积   : %.1f MB" % (size / 1024.0 / 1024.0))
    return 0


if __name__ == "__main__":
    sys.exit(main())
