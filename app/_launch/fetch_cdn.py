# -*- coding: utf-8 -*-
"""从千乐铃音备用 CDN 拉取 8.5 资源到本地

用法：
  python fetch_cdn.py                  # 拉默认的版本/补丁文件（小文件）
  python fetch_cdn.py --full           # 拉整包 7z（断点续传）并解压到游戏数据目录
  python fetch_cdn.py --full --only-download
  python fetch_cdn.py --extract-only   # 只解压已有的整包
  python fetch_cdn.py --region glb      # 指定区域（默认 glb）
  python fetch_cdn.py /asset_bundle/xxx/yyy.unity3d ...
  python fetch_cdn.py --list paths.txt  # 每行一个路径
  python fetch_cdn.py --dry-run         # 只探测存在性，不落盘

缓存布局与 Proxy85.py 一致：
  app\\BH3\\Server\\Proxy\\cache\\<region>_<version>\\<path>
"""

import argparse
import os
import shutil
import subprocess
import sys
import time
import urllib.error
import urllib.request

BASE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(BASE)                       # D:\BH3\8.5\app
CACHE = os.path.join(ROOT, "BH3", "Server", "Proxy", "cache")

REMOTE_CACHE_BASE = "http://3rd.ilulu.ink/asset_bundle/cache/"
REMOTE_DATA_BASE = "http://3rd.ilulu.ink/data/8.5/"

# 整包（客户端全部资源），带密码，解压到游戏数据目录
FULL_PKG_URL = "https://3rd.ilulu.ink/data/8.5/Honkai_Impact_3rd.7z"
FULL_PKG_PASS = "DF6A-3310-9D62-5D43-62F8"
FULL_PKG_NAME = "Honkai_Impact_3rd_8.5.7z"
DOWNLOAD_DIR = os.path.join(os.path.dirname(ROOT), "downloads")   # D:\BH3\8.5\downloads

# 游戏数据目录：%USERPROFILE%\AppData\LocalLow\miHoYo\Honkai Impact 3rd
GAME_DATA = os.path.join(os.environ.get("USERPROFILE", ""), "AppData", "LocalLow",
                         "miHoYo", "Honkai Impact 3rd")

# 资源域 → 区域
REGION_HOST = {
    "glb": "autopatchglb.honkaiimpact3.com",
    "os": "autopatchos.honkaiimpact3.com",
    "gf": "autopatchcn.bh3.com",
    "jp": "autopatchjp.honkaiimpact3.com",
    "kr": "autopatchkr.honkaiimpact3.com",
    "tw": "autopatchasia.honkaiimpact3.com",
}

EXACT_REMOTE = {
    "/asset_bundle/usa01/1.1/data/editor_compressed/DataVersion.unity3d":
        REMOTE_DATA_BASE + "DataVersion.unity3d",
    "/asset_bundle/usa01/1.1/event/editor_compressed/ResourceVersion.unity3d":
        REMOTE_DATA_BASE + "ResourceVersion.unity3d",
}

DEFAULT_PATHS = [
    "/asset_bundle/usa01/1.1/data/editor_compressed/DataVersion.unity3d",
    "/asset_bundle/usa01/1.1/event/editor_compressed/ResourceVersion.unity3d",
    "/asset_bundle/usa01/1.1/ai/editor_compressed/ResourceVersion.unity3d",
    "/asset_bundle/usa01/1.1/data/editor_compressed/patch/patchconfig.xmf",
    "/asset_bundle/usa01/1.1/data/build.status",
    "/asset_bundle/usa01/1.1/event/build.status",
    "/asset_bundle/usa01/1.1/ai/build.status",
]

UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) BH3LocalFetcher/1.0"
CHUNK = 1 << 20


def fetch(url, timeout=30):
    req = urllib.request.Request(url, headers={"User-Agent": UA})
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    try:
        with opener.open(req, timeout=timeout) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, b""
    except Exception as e:
        return 0, str(e).encode()


def human(n):
    for unit in ("B", "KB", "MB", "GB"):
        if n < 1024 or unit == "GB":
            return "%.1f%s" % (n, unit)
        n /= 1024.0


def head_size(url, timeout=20):
    """远端文件大小与是否支持 Range；失败返回 (0, False)。"""
    req = urllib.request.Request(url, headers={"User-Agent": UA}, method="HEAD")
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    try:
        with opener.open(req, timeout=timeout) as r:
            size = int(r.headers.get("Content-Length") or 0)
            ranges = (r.headers.get("Accept-Ranges") or "").lower() == "bytes"
            return size, ranges
    except Exception:
        return 0, False


def download_resume(url, dest, retries=5):
    """带断点续传的下载：已存在则从断点续，完成后再校对总大小。"""
    os.makedirs(os.path.dirname(dest), exist_ok=True)
    total, ranges = head_size(url)
    if total and os.path.isfile(dest) and os.path.getsize(dest) == total:
        print("  已完整     %s (%s)" % (os.path.basename(dest), human(total)))
        return dest
    if not ranges and os.path.isfile(dest) and os.path.getsize(dest) > 0:
        # 服务器不支持续传，只能重下
        os.remove(dest)

    for attempt in range(1, retries + 1):
        have = os.path.getsize(dest) if os.path.isfile(dest) else 0
        if total and have > total:          # 残包比总长还大，弃掉重来
            os.remove(dest)
            have = 0
        headers = {"User-Agent": UA}
        if have:
            headers["Range"] = "bytes=%d-" % have
        req = urllib.request.Request(url, headers=headers)
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
        try:
            t0 = time.time()
            with opener.open(req, timeout=60) as r:
                mode = "ab" if have and r.status == 206 else "wb"
                if mode == "wb":
                    have = 0
                got = 0
                last = 0.0
                with open(dest, mode) as f:
                    while True:
                        buf = r.read(CHUNK)
                        if not buf:
                            break
                        f.write(buf)
                        got += len(buf)
                        now = time.time()
                        if now - last >= 2.0:
                            last = now
                            cur = have + got
                            speed = got / max(now - t0, 0.001)
                            if total:
                                pct = cur * 100.0 / total
                                print("  %5.1f%%  %s / %s  %s/s"
                                      % (pct, human(cur), human(total), human(speed)))
                            else:
                                print("  %s  %s/s" % (human(cur), human(speed)))
            size = os.path.getsize(dest)
            if total and size != total:
                print("  %s 大小不符 (%d != %d)，第 %d 次重试"
                      % ("!" * 3, size, total, attempt))
                continue
            print("  完成       %s (%s)" % (os.path.basename(dest), human(size)))
            return dest
        except Exception as e:
            print("  中断       %s（第 %d/%d 次）：%s" % (os.path.basename(dest), attempt, retries, e))
            time.sleep(min(3 * attempt, 10))
    print("  失败       %s 多次重试仍未完成，已保留断点，可再次运行续传"
          % os.path.basename(dest))
    return None


def find_7z():
    for p in (r"C:\Program Files\7-Zip\7z.exe", r"C:\Program Files (x86)\7-Zip\7z.exe"):
        if os.path.isfile(p):
            return p
    return shutil.which("7z") or shutil.which("7za")


def extract_pkg(archive, dest, password=FULL_PKG_PASS):
    """用 7z 解压整包，覆盖已有文件。"""
    exe = find_7z()
    if not exe:
        print("  找不到 7-Zip，请先安装（或把 7z.exe 放到 PATH）")
        return False
    if not os.path.isfile(archive):
        print("  整包不存在：%s" % archive)
        return False
    print("  解压 -> %s" % dest)
    os.makedirs(dest, exist_ok=True)
    cmd = [exe, "x", archive, "-p" + password, "-o" + dest, "-aoa", "-y", "-bso0", "-bsp0"]
    r = subprocess.run(cmd, capture_output=True, text=True, errors="replace")
    tail = (r.stdout or "") + (r.stderr or "")
    if "Everything is Ok" in tail or r.returncode == 0:
        print("  解压完成")
        return True
    print("  解压失败：%s" % tail.strip()[-400:])
    return False


def fetch_full(only_download=False, dest=GAME_DATA):
    archive = os.path.join(DOWNLOAD_DIR, FULL_PKG_NAME)
    total, _ = head_size(FULL_PKG_URL)
    print("整包      : %s" % FULL_PKG_URL)
    print("远端大小  : %s" % (human(total) if total else "未知"))
    print("本地文件  : %s" % archive)
    print("-" * 78)
    got = download_resume(FULL_PKG_URL, archive)
    if not got:
        return 1
    if only_download:
        return 0
    print("-" * 78)
    return 0 if extract_pkg(archive, dest) else 1


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("paths", nargs="*", help="资源路径（/asset_bundle/...）")
    ap.add_argument("--region", default="glb", choices=sorted(REGION_HOST))
    ap.add_argument("--version", default="8.5.0")
    ap.add_argument("--list", default="", help="从文件读取路径，每行一个")
    ap.add_argument("--dry-run", action="store_true", help="只探测不写盘")
    ap.add_argument("--full", action="store_true", help="拉整包 7z 并解压到游戏数据目录")
    ap.add_argument("--only-download", action="store_true", help="配合 --full：只下载不解压")
    ap.add_argument("--extract-only", action="store_true", help="只解压已下载的整包")
    ap.add_argument("--dest", default=GAME_DATA, help="整包解压目标目录")
    args = ap.parse_args()

    if args.extract_only:
        return 0 if extract_pkg(os.path.join(DOWNLOAD_DIR, FULL_PKG_NAME), args.dest) else 1
    if args.full:
        return fetch_full(args.only_download, args.dest)

    paths = list(args.paths)
    if args.list:
        with open(args.list, encoding="utf-8") as f:
            paths += [l.strip() for l in f if l.strip() and not l.startswith("#")]
    if not paths:
        paths = DEFAULT_PATHS

    host = REGION_HOST[args.region]
    out_dir = os.path.join(CACHE, "%s_%s" % (args.region, args.version))

    print("备用 CDN : %s" % REMOTE_DATA_BASE)
    print("缓存目录 : %s" % out_dir)
    print("-" * 78)

    ok = fail = 0
    total = 0
    for p in paths:
        p = "/" + p.lstrip("/")
        local = os.path.join(out_dir, p.lstrip("/"))
        name = (host + p).replace("/", "_")
        urls = []
        if p in EXACT_REMOTE:
            urls.append(EXACT_REMOTE[p])
        urls.append(REMOTE_CACHE_BASE + name)

        got = False
        last = "-"
        for url in urls:
            status, data = fetch(url)
            if status == 200 and data:
                total += len(data)
                ok += 1
                got = True
                if not args.dry_run:
                    os.makedirs(os.path.dirname(local), exist_ok=True)
                    with open(local, "wb") as f:
                        f.write(data)
                print("  [ OK ] %-62s %s" % (p, human(len(data))))
                break
            last = status
        if not got:
            fail += 1
            print("  [MISS] %-62s http=%s" % (p, last))

    print("-" * 78)
    print("成功 %d 个（%s），失败 %d 个" % (ok, human(total), fail))
    return 0 if fail == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
