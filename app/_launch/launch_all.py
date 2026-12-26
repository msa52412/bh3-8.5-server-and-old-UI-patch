# -*- coding: utf-8 -*-
r"""崩坏3 8.5 私服 · 一键启动 / 停止（Python 版）

为什么用 Python 而不是 bat
--------------------------
bat 反复翻车的点：CRLF 必须严格、%VAR% 与引号多层转义、pause 会堵住调用方、
提权只能靠外部外壳。搬到这里之后进程 / 端口 / 超时 / PID 轮询都是普通代码，
输出同时写控制台和 logs\launcher_<日期>.log（出问题直接看日志，不用截图）。

入口是两个 vbs：一键启动.vbs / 一键停止.vbs
它们只做一件事——用 ShellExecute 的 runas 提权，然后调本脚本。
提权必须靠那个外壳：runas 拿不到 stdout / 退出码，没法在同一进程里继续跑。
解释器用 app\tools\python\python.exe（随包复制，不依赖系统 PATH），
首次部署或运行时被误删，跑 `python app\_launch\bootstrap_python.py` 修复。

用法
----
    一键启动.vbs                    等价于 python app\_launch\launch_all.py start
    一键停止.vbs                    等价于 python app\_launch\launch_all.py stop

    python app\_launch\launch_all.py status
    python app\_launch\launch_all.py restart
    附加参数：--no-game  --no-browser  --mitm  --direct  --force  --host 192.168.1.5|auto|keep

启动成功后会等服务端 /gm 返回 200，再用默认浏览器打开 http://127.0.0.1/gm
（参考 7.0 launch_all.open_gm；--no-browser 或环境变量 BH3_NO_BROWSER=1 可关闭）。
"""

import argparse
import csv
import ctypes
import io
import json
import os
import re
import shutil
import socket
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
APP = os.path.dirname(HERE)                     # <root>\app

CREATE_NEW_CONSOLE = 0x00000010
CREATE_NO_WINDOW = 0x08000000
DETACHED_PROCESS = 0x00000008

# 输出不再带状态图标，纯文本行（同时写进日志）
OK = ""
BAD = ""
WARN = ""
INFO = ""

CHATTY = True

# 无窗口启动时的 stdout 句柄，留引用防止被 GC 掉
_log_handles = []


# ------------------------------------------------------------------ 输出
class Tee(object):
    def __init__(self, *streams):
        self.streams = streams

    def write(self, s):
        for st in self.streams:
            try:
                st.write(s)
                st.flush()
            except Exception:
                pass

    def flush(self):
        for st in self.streams:
            try:
                st.flush()
            except Exception:
                pass


def setup_stdio(log_dir, echo_file=True):
    for st in (sys.stdout, sys.stderr):
        try:
            st.reconfigure(encoding="utf-8", errors="replace")
        except Exception:
            pass
    if not echo_file:
        return None
    try:
        os.makedirs(log_dir, exist_ok=True)
        path = os.path.join(log_dir, "launcher_%s.log" % time.strftime("%Y%m%d"))
        f = io.open(path, "a", encoding="utf-8", errors="replace")
        sys.stdout = Tee(sys.__stdout__, f)
        sys.stderr = Tee(sys.__stderr__, f)
        return path
    except Exception:
        return None


def say(msg=""):
    if not CHATTY:
        return
    # 去掉标记后行首会剩一串空格，统一压成两格；纯空行保持空行
    out = []
    for ln in str(msg).split("\n"):
        out.append("  " + ln.lstrip() if ln.strip() else "")
    print("\n".join(out))


def head(msg):
    """小节标题：不再画 ==== 装饰线，只留一行纯文本。"""
    if not CHATTY:
        return
    print("")
    print("  " + msg)


def _disp_width(s):
    """中文字符占两列，按显示宽度算才能对齐。"""
    try:
        import unicodedata
        return sum(2 if unicodedata.east_asian_width(ch) in ("W", "F") else 1 for ch in s)
    except Exception:
        return len(s)


def pad(s, width):
    return s + " " * max(0, width - _disp_width(s))


def is_admin():
    try:
        return bool(ctypes.windll.shell32.IsUserAnAdmin())
    except Exception:
        return False


# ------------------------------------------------------------------ 配置
DEFAULTS = {
    "server_source": "kiana",       # kiana（默认，app\server）| 老后端的 source/original
    "proxy_mode": "off",            # auto | mitm | off（默认 off：直连，hosts 指 127.0.0.1）
    "proxy_scope": "game",          # game（只让游戏走代理）| system（整个系统走代理）
    "start_game": 0,
    "host_override": "",            # "" = 每次启动自动识别
    "auto_fix_host": 1,
    "ports": {"mongo": 27017, "game": 16100, "http": 80, "https": 443,
              "kcp": 21000, "proxy": 8891},
    "wait": {"mongo": 30, "server": 40, "proxy": 25},
}

CONFIG_PATH = os.path.join(HERE, "config.json")


def load_config():
    cfg = json.loads(json.dumps(DEFAULTS))
    if os.path.isfile(CONFIG_PATH):
        try:
            with io.open(CONFIG_PATH, "r", encoding="utf-8-sig") as f:
                user = json.load(f)
            for k, v in user.items():
                if isinstance(v, dict) and isinstance(cfg.get(k), dict):
                    cfg[k].update(v)
                else:
                    cfg[k] = v
        except Exception as e:  # noqa: BLE001
            print("config.json 解析失败(%r)，用默认值" % (e,))
    else:
        try:
            with io.open(CONFIG_PATH, "w", encoding="utf-8") as f:
                json.dump(DEFAULTS, f, ensure_ascii=False, indent=2)
            print("已生成默认配置 %s" % CONFIG_PATH)
        except Exception:
            pass
    return cfg


class Paths(object):
    """所有路径都在运行时探测，不写死目录名。

    客户端/service 端改名、挪位置、甚至放在 app 下任意子目录，只要里面有特征文件就能找到。
    """

    CLIENT_MARKER = "BH3.exe"
    KIANA_MARKER = "KianaBH.exe"

    def __init__(self, cfg=None):
        cfg = cfg or {}
        self.app = APP
        self.root = os.path.dirname(APP)

        # 老结构：app\BH3\Server；找不到就在 root 下再扫一层
        self.server = os.path.join(self.app, "BH3", "Server")
        if not os.path.isdir(self.server):
            found = self._search(self.root)
            if found:
                self.app = found
                self.root = os.path.dirname(found)
                self.server = os.path.join(self.app, "BH3", "Server")

        # 代理单独放 app\proxy（不再挂在 PemukulPaku 目录下，那个后端已删除）
        self.proxy_dir = self._find_dir(("proxy", "Proxy"), "mitmdump.exe") \
            or os.path.join(self.app, "BH3", "Server", "Proxy")
        self.mongo_exe = os.path.join(self.server, "MongoDB", "mongod.exe")
        self.server_cfg = os.path.join(self.server, "config.json")
        self.original_exe = os.path.join(self.server, "PemukulPaku.exe")
        self.source_dll = os.path.join(
            self.app, "server", "PemukulPaku", "bin", "Release", "net6.0", "PemukulPaku.dll")

        # ---- 客户端：可被 config.client_dir 指定，否则按候选名/扫描自动找 ----
        self.client_dir = None
        override = str(cfg.get("client_dir") or "").strip()
        if override:
            cand = override if os.path.isabs(override) else os.path.join(self.root, override)
            if os.path.isfile(os.path.join(cand, self.CLIENT_MARKER)):
                self.client_dir = cand
        if not self.client_dir:
            self.client_dir = self._find_dir(
                ("client", "8.5", "client85", "BH3Client", "game"), self.CLIENT_MARKER)
        self.game_exe = os.path.join(self.client_dir, self.CLIENT_MARKER) if self.client_dir else ""

        # ---- KianaBH3（net9 + SQLite + KCP/UDP）：同样是探测出来的 ----
        # 现在服务端和源码放在一起：app\server\（Source\ 是工程，根目录是运行文件）
        self.kiana_dir = self._find_dir(("server", "kiana85", "kiana", "KianaBH"),
                                        self.KIANA_MARKER)
        self.kiana_exe = os.path.join(self.kiana_dir, self.KIANA_MARKER) if self.kiana_dir else ""
        self.kiana_cfg = os.path.join(self.kiana_dir, "Config", "Config.json") if self.kiana_dir else ""
        self.kiana_db = os.path.join(self.kiana_dir, "Config", "Database", "kiana.db") if self.kiana_dir else ""
        self.kiana_logs = os.path.join(self.kiana_dir, "Config", "Logs") if self.kiana_dir else ""
        self.kiana_src = os.path.join(self.kiana_dir, "Source") if self.kiana_dir else ""
        if self.kiana_src and not os.path.isdir(self.kiana_src):
            self.kiana_src = ""

        self.db = self._find_db()
        self.logs = os.path.join(self.root, "logs")
        self.run = os.path.join(self.root, "run")
        self.state = os.path.join(HERE, ".state.json")
        self.proxy_backup = os.path.join(HERE, ".proxy_backup.json")

    def _find_dir(self, names, marker):
        """先按候选名找，再扫 app 下所有子目录。marker 是目录里的特征文件。"""
        for n in names:
            p = os.path.join(self.app, n)
            if os.path.isfile(os.path.join(p, marker)):
                return p
        try:
            for name in sorted(os.listdir(self.app)):
                p = os.path.join(self.app, name)
                if os.path.isdir(p) and os.path.isfile(os.path.join(p, marker)):
                    return p
        except Exception:
            pass
        return None

    def _search(self, base):
        target = os.path.join("BH3", "Server")
        if os.path.isdir(os.path.join(base, target)):
            return base
        try:
            for name in os.listdir(base):
                p = os.path.join(base, name)
                if os.path.isdir(os.path.join(p, target)):
                    return p
        except Exception:
            pass
        return None

    def _find_db(self):
        cand = os.path.join(self.app, "BH3", "存档")
        if os.path.isdir(cand):
            return cand
        base = os.path.join(self.app, "BH3")
        try:
            for name in os.listdir(base):
                p = os.path.join(base, name)
                if os.path.isdir(p) and os.path.isfile(os.path.join(p, "WiredTiger")):
                    return p
        except Exception:
            pass
        return cand


# ------------------------------------------------------------------ 端口 / 进程
def _run(args, timeout=20):
    """跑系统命令并拿到文本。控制台输出是 GBK(cp936)，必须按 mbcs 解，否则中文乱码报错。"""
    try:
        return subprocess.run(args, capture_output=True, timeout=timeout,
                              encoding="mbcs", errors="replace").stdout or ""
    except Exception:
        return ""


def port_open(port, host="127.0.0.1", timeout=0.4):
    s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    s.settimeout(timeout)
    try:
        return s.connect_ex((host, port)) == 0
    except Exception:
        return False
    finally:
        try:
            s.close()
        except Exception:
            pass


def wait_port(port, seconds):
    end = time.time() + seconds
    while time.time() < end:
        if port_open(port):
            return True
        time.sleep(0.3)
    return False


def wait_port_closed(port, seconds):
    end = time.time() + seconds
    while time.time() < end:
        if not port_open(port):
            return True
        time.sleep(0.3)
    return False


def udp_bound(port):
    return pid_on_udp_port(port) is not None


def wait_udp_free(port, seconds):
    end = time.time() + seconds
    while time.time() < end:
        if not udp_bound(port):
            return True
        time.sleep(0.3)
    return False


def _netstat(proto="TCP"):
    return _run(["netstat", "-ano", "-p", proto])


def pid_on_port(port):
    """TCP 监听该端口的进程 pid（netstat 解析，不依赖 psutil）。"""
    pat = re.compile(r":%d\s+\S+\s+LISTENING\s+(\d+)" % port, re.I)
    for line in _netstat("TCP").splitlines():
        m = pat.search(line)
        if m:
            return int(m.group(1))
    return None


def pid_on_udp_port(port):
    """UDP 绑定该端口的 pid。UDP 没有 LISTENING 状态，netstat 里是 `*:*`。"""
    pat = re.compile(r":%d\s+\*:\*\s+(\d+)" % port, re.I)
    for line in _netstat("UDP").splitlines():
        m = pat.search(line)
        if m:
            return int(m.group(1))
    return None


def proc_path(pid):
    """进程可执行文件全路径。用 QueryFullProcessImageName，不依赖 wmic（新系统已移除）。"""
    if not pid:
        return ""
    PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
    try:
        k32 = ctypes.WinDLL("kernel32", use_last_error=True)
        k32.OpenProcess.restype = ctypes.c_void_p
        k32.OpenProcess.argtypes = [ctypes.c_ulong, ctypes.c_int, ctypes.c_ulong]
        k32.QueryFullProcessImageNameW.argtypes = [
            ctypes.c_void_p, ctypes.c_ulong, ctypes.c_wchar_p, ctypes.POINTER(ctypes.c_ulong)]
        k32.CloseHandle.argtypes = [ctypes.c_void_p]
        h = k32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, int(pid))
        if not h:
            return ""
        try:
            buf = ctypes.create_unicode_buffer(1024)
            size = ctypes.c_ulong(1024)
            if k32.QueryFullProcessImageNameW(h, 0, buf, ctypes.byref(size)):
                return buf.value
        finally:
            k32.CloseHandle(h)
    except Exception:
        pass
    return ""


def port_holder(port, proto="TCP"):
    """端口被谁占着：{pid, name, path, proto}，没人占返回 None。"""
    pid = pid_on_port(port) if proto.upper() == "TCP" else pid_on_udp_port(port)
    if not pid:
        return None
    return {"pid": pid, "name": proc_name(pid), "path": proc_path(pid), "proto": proto.upper()}


def is_ours(P, holder):
    """占端口的进程是不是本项目目录里的（也就是上次没退干净的残留）。"""
    path = (holder.get("path") or "").replace("/", "\\").lower()
    root = os.path.abspath(P.root).replace("/", "\\").lower().rstrip("\\")
    return bool(path) and path.startswith(root + "\\")


def task_row(pid):
    """按 pid 查进程名，查不到返回 None。tasklist 的中文提示不能当判断依据。"""
    if not pid:
        return None
    out = _run(["tasklist", "/FI", "PID eq %d" % pid, "/FO", "CSV", "/NH"], 15)
    for row in csv.reader(io.StringIO(out)):
        if len(row) >= 2 and row[1].strip() == str(pid):
            return row[0].strip()
    return None


def pid_alive(pid):
    return task_row(pid) is not None


def proc_name(pid):
    return task_row(pid) or "?"


def kill_tree(pid, label=""):
    if not pid or not pid_alive(pid):
        return False
    try:
        subprocess.run(["taskkill", "/PID", str(pid), "/T", "/F"],
                       capture_output=True, timeout=20)
    except Exception:
        pass
    end = time.time() + 10
    while time.time() < end:
        if not pid_alive(pid):
            return True
        time.sleep(0.25)
    return not pid_alive(pid)


# ------------------------------------------------------------------ 状态文件
def load_state(path):
    if os.path.isfile(path):
        try:
            with io.open(path, "r", encoding="utf-8") as f:
                return json.load(f)
        except Exception:
            pass
    return {}


def save_state(path, st):
    try:
        with io.open(path, "w", encoding="utf-8") as f:
            json.dump(st, f, ensure_ascii=False, indent=2)
    except Exception:
        pass


# ------------------------------------------------------------------ 系统代理
PROXY_REG = r"Software\Microsoft\Windows\CurrentVersion\Internet Settings"


def read_proxy():
    import winreg
    out = {"ProxyEnable": 0, "ProxyServer": "", "ProxyOverride": "", "AutoConfigURL": ""}
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, PROXY_REG) as k:
            for name in list(out.keys()):
                try:
                    out[name] = winreg.QueryValueEx(k, name)[0]
                except OSError:
                    pass
    except Exception:
        pass
    return out


def write_proxy(d, enable):
    import winreg
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, PROXY_REG, 0, winreg.KEY_SET_VALUE) as k:
        winreg.SetValueEx(k, "ProxyEnable", 0, winreg.REG_DWORD, 1 if enable else 0)
        for name in ("ProxyServer", "ProxyOverride"):
            val = d.get(name)
            if val:
                winreg.SetValueEx(k, name, 0, winreg.REG_SZ, val)
            else:
                try:
                    winreg.DeleteValue(k, name)
                except OSError:
                    pass
    notify_proxy_change()


def notify_proxy_change():
    try:
        wininet = ctypes.WinDLL("wininet.dll")
        wininet.InternetSetOptionW(0, 39, 0, 0)   # INTERNET_OPTION_SETTINGS_CHANGED
        wininet.InternetSetOptionW(0, 37, 0, 0)   # INTERNET_OPTION_REFRESH
    except Exception:
        pass


def _proxy_points_to(cur, port):
    """系统代理是不是指向我们这个端口（兼容 `http=host:port;https=host:port` 这种写法）。"""
    if int(cur.get("ProxyEnable") or 0) != 1:
        return False
    raw = str(cur.get("ProxyServer") or "").strip().lower()
    if not raw:
        return False
    target = "127.0.0.1:%d" % port
    if raw == target:
        return True
    for part in raw.split(";"):
        if part.split("=")[-1].strip() == target:
            return True
    return False


def save_proxy_backup(P, d):
    """改系统代理前先把原值单独落盘。放独立文件是为了扛住 .state.json 被覆盖/丢失。"""
    try:
        with io.open(P.proxy_backup, "w", encoding="utf-8") as f:
            json.dump(d, f, ensure_ascii=False, indent=2)
    except Exception:
        pass


def load_proxy_backup(P):
    if not os.path.isfile(P.proxy_backup):
        return None
    try:
        with io.open(P.proxy_backup, "r", encoding="utf-8") as f:
            return json.load(f)
    except Exception:
        return None


def clear_proxy_backup(P):
    try:
        os.remove(P.proxy_backup)
    except Exception:
        pass


def set_system_proxy(P, addr):
    save_proxy_backup(P, read_proxy())
    write_proxy({"ProxyServer": addr,
                 "ProxyOverride": "localhost;127.*;10.*;172.*;192.168.*;<local>"}, True)


def _proxy_endpoint(field):
    """从 ProxyServer 字段里取出第一个 host:port（兼容 http=host:port;https=...）。"""
    raw = str(field or "").strip()
    if not raw:
        return None
    cand = raw.split(";")[0].split("=")[-1].strip()
    if ":" not in cand:
        return None
    host, _, port = cand.rpartition(":")
    host = host.strip("[]") or "127.0.0.1"
    try:
        return host, int(port)
    except ValueError:
        return None


def _endpoint_alive(field):
    ep = _proxy_endpoint(field)
    if not ep:
        return False
    return port_open(ep[1], ep[0])


def restore_system_proxy(P, st=None):
    """还原系统代理：优先独立备份文件，其次 state 里的快照。

    照 7.0 的保险再加一层（这条是 19:15 那次整机断网的根因）：
    备份里的地址如果**本身就指向一个没人监听的端口**（比如 Clash 没开却备份了 7897），
    直接还原等于把整机流量丢进黑洞。这种情况只关开关、保留地址，不启用。
    """
    prev = load_proxy_backup(P)
    if prev is None and st is not None:
        prev = st.get("proxy_prev")
    if not prev:
        return False

    enable = bool(prev.get("ProxyEnable"))
    srv = str(prev.get("ProxyServer") or "")
    if enable and not _endpoint_alive(srv):
        d = dict(prev)
        d["ProxyEnable"] = 0
        write_proxy(d, False)
        say("  %s 备份里的代理 %s 现在连不上，只关开关不启用（避免整机断网）" % (WARN, srv or "(空)"))
    else:
        write_proxy(prev, enable)

    clear_proxy_backup(P)
    if st is not None:
        st.pop("proxy_prev", None)
    return True


def dead_system_proxy():
    """系统代理开着、但指向的端口根本没人监听 —— 整机等于断网。"""
    cur = read_proxy()
    if int(cur.get("ProxyEnable") or 0) != 1:
        return None
    srv = str(cur.get("ProxyServer") or "")
    if srv and _endpoint_alive(srv):
        return None
    return cur


def fix_dead_system_proxy():
    """把「开着但指向死端口」的系统代理关掉，返回被关掉的地址或 None。"""
    cur = dead_system_proxy()
    if cur is None:
        return None
    d = dict(cur)
    d["ProxyEnable"] = 0
    write_proxy(d, False)
    return str(cur.get("ProxyServer") or "(空)")


def winhttp_proxy():
    """WinHTTP 代理跟 WinINET 是两套，只有 netsh 能看到。"""
    out = _run(["netsh", "winhttp", "show", "proxy"], 15)
    m = re.search(r"Proxy Server\(s\)\s*:\s*([^\r\n]+)", out, re.I)
    return m.group(1).strip() if m else ""


def winhttp_reset(port):
    """WinHTTP 也指着我们这个已经消失的代理时重置（需管理员，失败就跳过）。"""
    if "127.0.0.1:%d" % port not in (winhttp_proxy() or "").lower():
        return False
    _run(["netsh", "winhttp", "reset", "proxy"], 20)
    return True


def stale_proxy(ports):
    """系统代理是否还指向已经不存在的 mitmdump（重启/崩溃后最常见）。"""
    cur = read_proxy()
    if not _proxy_points_to(cur, ports["proxy"]):
        return None
    if port_open(ports["proxy"]):
        return None
    return cur


def cleanup_stale_proxy(P, ports, st=None):
    """把指向死代理的系统代理收拾掉，返回 True 表示动过。

    优先还原启动前保存的原值；备份也没有就单纯禁用它，保证别让整机断网。
    """
    changed = False
    cur = stale_proxy(ports)
    if cur is not None:
        if not restore_system_proxy(P, st):
            d = dict(cur)
            d["ProxyEnable"] = 0
            write_proxy(d, False)
        changed = True
    if changed and winhttp_reset(ports["proxy"]):
        changed = True
    return changed


# ------------------------------------------------------------------ IP 识别
VIRTUAL_HINT = re.compile(
    r"vmware|virtualbox|hyper-v|vethernet|loopback|tap-|tailscale|zerotier|wsl|vpn|radmin|hamachi",
    re.I)


def is_usable_ip(ip):
    if not ip or not re.match(r"^\d{1,3}(\.\d{1,3}){3}$", ip):
        return False
    if ip.startswith("127.") or ip.startswith("169.254.") or ip.startswith("198.18."):
        return False
    return ip not in ("0.0.0.0", "255.255.255.255")


def is_private(ip):
    return bool(re.match(r"^(192\.168\.|10\.|172\.(1[6-9]|2\d|3[01])\.)", ip))


def ipconfig_blocks():
    """把 ipconfig 输出切成 (网卡名, [ip...]) 列表。中英文系统都适用。"""
    txt = _run(["ipconfig"])
    blocks = []
    name = None
    ips = []
    for raw in txt.splitlines():
        line = raw.rstrip()
        if not line.strip():
            continue
        # 网卡标题行：以 "适配器"/"Adapter" 开头，或以 ':' 结尾且没有 IP
        low = line.lower()
        if ("适配器" in line or low.startswith("adapter")) and line.rstrip().endswith(":"):
            if name is not None:
                blocks.append((name, ips))
            name = line.rstrip(":").strip()
            ips = []
            continue
        if name is None and line.rstrip().endswith(":") and not re.search(r"\d+\.\d+\.\d+\.\d+", line):
            name = line.rstrip(":").strip()
            ips = []
            continue
        m = re.search(r"(\d{1,3}(?:\.\d{1,3}){3})", line)
        if m and name is not None and ("IPv4" in line or "IP" in line.upper()):
            ip = m.group(1)
            if is_usable_ip(ip):
                ips.append(ip)
    if name is not None:
        blocks.append((name, ips))
    return blocks


def detect_lan_ip():
    """优先「默认路由所在网卡」，排除虚拟网卡，返回 (ip, 说明)。"""
    # 1) 让系统选源地址：不会真的发包
    for target in ("223.5.5.5", "119.29.29.29", "8.8.8.8", "1.1.1.1"):
        try:
            s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
            s.settimeout(0.3)
            s.connect((target, 80))
            ip = s.getsockname()[0]
            s.close()
            if is_usable_ip(ip) and is_private(ip):
                return ip, "默认路由网卡"
        except Exception:
            pass

    # 2) 解析 ipconfig，按网卡名过滤虚拟网卡
    blocks = ipconfig_blocks()
    fallback = None
    for name, ips in blocks:
        for ip in ips:
            if VIRTUAL_HINT.search(name or ""):
                if fallback is None and is_private(ip):
                    fallback = (ip, "虚拟网卡(兜底) " + name)
                continue
            if is_private(ip):
                return ip, name.strip()
            if fallback is None:
                fallback = (ip, name.strip())
    if fallback:
        return fallback

    # 3) 主机名解析
    try:
        for ip in socket.gethostbyname_ex(socket.gethostname())[2]:
            if is_usable_ip(ip):
                return ip, "主机名解析"
    except Exception:
        pass
    return None, "未识别"


def update_gameserver_host(cfg_path, ip):
    """把 IP 写进 Server\\config.json 的 Gameserver.Host，返回 (changed, old, new)。"""
    data = None
    if os.path.isfile(cfg_path):
        try:
            with io.open(cfg_path, "r", encoding="utf-8-sig") as f:
                data = json.load(f)
        except Exception:
            data = None
    if not isinstance(data, dict):
        data = {"Gameserver": {"Host": ip}, "VerboseLevel": "Debug"}

    gs = data.get("Gameserver")
    if not isinstance(gs, dict):
        gs = {}
        data["Gameserver"] = gs
    old = str(gs.get("Host") or "")
    if old == ip:
        return False, old, ip

    gs["Host"] = ip
    if os.path.isfile(cfg_path):
        bak = cfg_path + ".bak"
        if not os.path.isfile(bak):
            try:
                with open(cfg_path, "rb") as src, open(bak, "wb") as dst:
                    dst.write(src.read())
            except Exception:
                pass
    try:
        with io.open(cfg_path, "w", encoding="utf-8") as f:
            json.dump(data, f, ensure_ascii=False, indent=2)
    except Exception as e:  # noqa: BLE001
        print("写 config.json 失败：%r" % (e,))
    return True, old, ip


def update_kiana_host(cfg_path, ip):
    """KianaBH3 用 HttpServer/GameServer 各自的 PublicAddress，两处都要写。"""
    if not os.path.isfile(cfg_path):
        return False, "", ip
    try:
        with io.open(cfg_path, "r", encoding="utf-8-sig") as f:
            data = json.load(f)
    except Exception:
        return False, "", ip

    olds = []
    changed = False
    for sect in ("HttpServer", "GameServer"):
        node = data.get(sect)
        if not isinstance(node, dict):
            continue
        old = str(node.get("PublicAddress") or "")
        olds.append(old)
        if old != ip:
            node["PublicAddress"] = ip
            changed = True
    if not changed:
        return False, olds[0] if olds else "", ip

    bak = cfg_path + ".bak"
    if not os.path.isfile(bak):
        try:
            with open(cfg_path, "rb") as src, open(bak, "wb") as dst:
                dst.write(src.read())
        except Exception:
            pass
    try:
        with io.open(cfg_path, "w", encoding="utf-8", newline="\n") as f:
            json.dump(data, f, ensure_ascii=False, indent=2)
    except Exception as e:  # noqa: BLE001
        print("写 KianaBH Config.json 失败：%r" % (e,))
    return True, ", ".join(olds), ip


# ------------------------------------------------------------------ hosts 判断
def _win_windows_dir():
    """真实 Windows 目录（GetSystemWindowsDirectoryW 不受 32 位重定向 / 环境变量异常影响）。"""
    try:
        import ctypes
        buf = ctypes.create_unicode_buffer(260)
        n = ctypes.windll.kernel32.GetSystemWindowsDirectoryW(buf, 260)
        if n > 0 and buf.value:
            return buf.value
    except Exception:
        pass
    return ""


def _hosts_candidates():
    """按可靠性给出 hosts 候选路径：API -> SystemRoot -> WINDIR -> C:\\Windows。"""
    cands = []
    for d in (_win_windows_dir(), os.environ.get("SystemRoot", ""),
              os.environ.get("WINDIR", ""), r"C:\Windows"):
        d = (d or "").strip().strip('"').rstrip("\\/")
        if not d:
            continue
        p = os.path.normpath(os.path.join(d, "System32", "drivers", "etc", "hosts"))
        if all(p.lower() != x.lower() for x in cands):
            cands.append(p)
    return cands


def hosts_redirects_sdk():
    try:
        with io.open(hosts_path(), "r", encoding="utf-8", errors="replace") as f:
            for line in f:
                if line.lstrip().startswith("#"):
                    continue
                if re.match(r"^\s*127\.0\.0\.1\s+\S*honkaiimpact3\.com", line, re.I):
                    return True
    except Exception:
        pass
    return False


# ---- 8.5 直连模式：hosts 域名块（缺失自动写入，供一键启动 / 一键还原断网共用） ----
HOSTS_BEGIN = "# >>> BH3 local server (managed by migrate_to_hosts.py) >>>"
HOSTS_END = "# <<< BH3 local server <<<"
HOSTS_DOMAINS = [
    "global01.os.honkaiimpact3.com", "westglobal01.honkaiimpact3.com", "bh3-sdk-os.hoyoverse.com", "bh3-sdk-os-static.hoyoverse.com",
    "sdk.hoyoverse.com", "sdk-os-static.hoyoverse.com", "api-account-os.hoyoverse.com", "minor-api-os.hoyoverse.com",
    "account.hoyoverse.com", "webstatic.hoyoverse.com", "log-upload-os.hoyoverse.com", "sg-public-data-api.hoyoverse.com",
    "overseas01-client-report.honkaiimpact3.com", "log-upload.mihoyo.com", "minor-api.mihoyo.com", "appsflyer-report.honkaiimpact3.com",
    "webview.asia.bh3.com", "account-pre.hoyoverse.com", "api.geetest.com", "static.geetest.com",
    "gcaptcha4.geetest.com", "monitor.geetest.com", "sg.voice.gcloudcs.com", "voice.gcloudcs.com",
    "sg-public-api.mihoyo.com", "abtest-api-data-sg.hoyoverse.com", "account.mihoyo.com", "user.mihoyo.com",
    "api-sdk.mihoyo.com", "api-sdk-os.mihoyo.com", "api-beta-sdk.mihoyo.com", "api-beta-sdk-os.mihoyo.com",
    "sdk-static.mihoyo.com", "sdk-os-static.mihoyo.com", "sandbox-sdk.mihoyo.com", "sandbox-sdk-os.mihoyo.com",
    "sandbox-sdk-static.mihoyo.com", "hotfix-sdk.mihoyo.com", "hotfix-sdk-os.mihoyo.com", "minor-api-os.mihoyo.com",
    "gameapi-account.mihoyo.com", "api-takumi.mihoyo.com", "api-os-takumi.mihoyo.com", "devapi-takumi.mihoyo.com",
    "devapi-os-takumi.mihoyo.com", "preapi-takumi.mihoyo.com", "preapi-os-takumi.mihoyo.com", "ptsapi-takumi.mihoyo.com",
    "webstatic.mihoyo.com", "webstatic-sea.mihoyo.com", "webstatic-test.mihoyo.com", "sg-announcement-common.hoyoverse.com",
    "autopatchglb.honkaiimpact3.com",
]


def hosts_path():
    cands = _hosts_candidates()
    for p in cands:
        if os.path.isfile(p):
            return p
    for p in cands:
        if os.path.isdir(os.path.dirname(p)):
            return p
    return cands[0] if cands else os.path.join(r"C:\Windows", "System32", "drivers", "etc", "hosts")


def _hosts_read():
    try:
        with io.open(hosts_path(), "r", encoding="utf-8", errors="replace", newline="") as f:
            return f.read()
    except FileNotFoundError:
        # Win11 上个别机器 hosts 文件不存在：当作空文件，后续 ensure_hosts_block 会创建并写入
        return ""


def _hosts_write(text):
    p = hosts_path()
    try:
        shutil.copy2(p, p + ".bak_bh3")
    except Exception:
        pass
    parent = os.path.dirname(p)
    if parent and not os.path.isdir(parent):
        os.makedirs(parent, exist_ok=True)
    with io.open(p, "w", encoding="utf-8", errors="replace", newline="") as f:
        f.write(text)


def _hosts_strip_block(text):
    """去掉 8.5 托管块，返回 (剩余文本, 移除行数)。"""
    out = []
    skip = False
    removed = 0
    for line in text.splitlines(keepends=True):
        s = line.strip()
        if s == HOSTS_BEGIN:
            skip = True
            removed += 1
            continue
        if s == HOSTS_END:
            skip = False
            removed += 1
            continue
        if skip:
            if s:
                removed += 1
            continue
        out.append(line)
    return "".join(out), removed


def _hosts_block_lines():
    return ([HOSTS_BEGIN,
             "# 8.5 直连模式：域名指向本机 127.0.0.1（由 launch_all.py 自动维护）"]
            + ["127.0.0.1    %s" % d for d in HOSTS_DOMAINS]
            + [HOSTS_END])


def hosts_block_status():
    """返回 (ok, missing, has_block, err)。检查 8.5 块内每条域名都映射到 127.0.0.1。"""
    try:
        text = _hosts_read()
    except Exception as e:
        return False, [], False, str(e)
    inblock = False
    has_block = False
    mapped = set()
    for line in text.splitlines():
        s = line.strip()
        if s == HOSTS_BEGIN:
            inblock = True
            has_block = True
            continue
        if s == HOSTS_END:
            inblock = False
            continue
        if not inblock or not s or s.startswith("#"):
            continue
        parts = s.split()
        if len(parts) >= 2 and parts[0] == "127.0.0.1":
            for h in parts[1:]:
                mapped.add(h.lower())
    missing = [d for d in HOSTS_DOMAINS if d.lower() not in mapped]
    return (has_block and not missing), missing, has_block, ""


def flush_dns():
    try:
        subprocess.run(["ipconfig", "/flushdns"], capture_output=True, timeout=15)
    except Exception:
        pass


def ensure_hosts_block():
    """检查 8.5 hosts 块；缺失/不完整则自动重写该块。返回 (ok, msg)。"""
    ok, missing, has_block, err = hosts_block_status()
    if err:
        return False, "读 hosts 失败：%s" % err
    if ok:
        return True, "already"
    try:
        text = _hosts_read()
        rest, _ = _hosts_strip_block(text)
        rest = rest.rstrip("\r\n")
        if rest:
            rest += "\r\n"
        block = "\r\n".join(_hosts_block_lines()) + "\r\n"
        _hosts_write(rest + block)
    except PermissionError:
        return False, "没有权限写 hosts（请用管理员身份运行 一键启动.vbs）"
    except Exception as e:
        return False, "写 hosts 失败：%s" % e
    flush_dns()
    if has_block:
        return True, "rewritten(%d missing)" % len(missing)
    return True, "written"


def restore_hosts_block():
    """移除 8.5 hosts 托管块并刷新 DNS。返回 (removed_lines, err)。"""
    try:
        text = _hosts_read()
    except Exception as e:
        return -1, str(e)
    rest, removed = _hosts_strip_block(text)
    if removed == 0:
        flush_dns()
        return 0, ""
    try:
        if rest.strip():
            rest = rest.rstrip("\r\n") + "\r\n"
        _hosts_write(rest)
    except PermissionError:
        return -1, "没有权限写 hosts（请用管理员身份运行 一键还原断网（host）.vbs）"
    except Exception as e:
        return -1, str(e)
    flush_dns()
    return removed, ""


# ------------------------------------------------------------------ 启动
def resolve_server(P, cfg):
    mode = str(cfg.get("server_source", "auto")).lower()
    if mode == "kiana":
        if not os.path.isfile(P.kiana_exe):
            return None, None
        return "kiana", [P.kiana_exe]
    src_ok = os.path.isfile(P.source_dll)
    if mode == "source" or (mode == "auto" and src_ok):
        if not src_ok:
            print("自编译产物不存在，回退原版：%s" % P.source_dll)
        else:
            return "source", ["dotnet", P.source_dll]
    if not os.path.isfile(P.original_exe):
        return None, None
    return "original", [P.original_exe]


def proxy_script(P):
    """优先用带备用 CDN 的 Proxy85.py，没有再退回包内的 Proxy.py。"""
    for name in ("Proxy85.py", "Proxy.py"):
        if os.path.isfile(os.path.join(P.proxy_dir, name)):
            return name
    return "Proxy.py"


def decide_proxy(P, cfg, force_mitm, force_direct):
    if force_direct:
        return False, "命令行 --direct"
    if force_mitm:
        return True, "命令行 --mitm"
    mode = str(cfg.get("proxy_mode", "auto")).lower()
    has = os.path.isfile(os.path.join(P.proxy_dir, "Proxy.py")) and \
        os.path.isfile(os.path.join(P.proxy_dir, "mitmdump.exe"))
    if mode == "mitm":
        return (has, "配置 mitm" if has else "配置 mitm 但缺文件")
    if mode == "off":
        return False, "配置 off"
    # 8.5 的资源/更新域名（autopatch*、bundle-* 等）不在 hosts 里，
    # 光靠 hosts 直连会把补丁和资源请求发到外网 CDN，必须走 mitm：
    # API 域名由 Proxy85.py 转到本地 443，资源域名先查本地缓存再查备用 CDN。
    if has:
        return True, "8.5 资源需 mitm（hosts 只覆盖 SDK 域名）"
    return False, "缺 mitmdump.exe / Proxy.py"


# ------------------------------------------------------------------ GM 控制台（参考 7.0 launch_v2.open_console）

def gm_url(kind, ports):
    """8.5 GM 控制台地址。kiana 服务端在 HTTP 端口上提供 /gm（默认 80 → 不带端口）。"""
    if kind != "kiana":
        return None
    port = int(ports.get("http", 80) or 80)
    return "http://127.0.0.1/gm" if port == 80 else "http://127.0.0.1:%d/gm" % port


def gm_ready(url, timeout=60.0):
    """轮询 GM 页面直到真返回 200（照 7.0 console_ready：禁代理、短超时、0.3s 间隔）。

    端口通 ≠ 页面能出：TCP 已在听但 ASP.NET 管道还没预热完时 /gm 会 404 或断连，
    所以不能只看端口；顺便这一下也验证了「页面真能出来」。
    """
    import urllib.request
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    deadline = time.time() + max(1.0, timeout)
    while time.time() < deadline:
        try:
            with opener.open(url, timeout=1.5) as r:
                if r.status == 200:
                    return True
        except Exception:
            pass
        time.sleep(0.3)
    return False


def open_gm(kind, ports, args):
    """服务端就绪后用默认浏览器打开 GM 控制台（参考 7.0 launch_all.open_gm）。

    - --no-browser 或环境变量 BH3_NO_BROWSER=1 关闭（自动化/调试用）
    - 放在启动客户端之前：浏览器先起来，BH3 后起才能抢到前台焦点
    """
    url = gm_url(kind, ports)
    if not url:
        return False
    if getattr(args, "no_browser", False):
        say("  %s --no-browser：不打开 GM 控制台（%s）" % (INFO, url))
        return False
    if os.environ.get("BH3_NO_BROWSER", "").strip() not in ("", "0"):
        say("  %s BH3_NO_BROWSER 已设置：不打开 GM 控制台（%s）" % (INFO, url))
        return False
    t0 = time.time()
    if not gm_ready(url, timeout=60.0):
        say("  %s GM 控制台 60 秒内没就绪，这次不打开浏览器；手动打开：%s" % (WARN, url))
        return False
    try:
        os.startfile(url)          # 只有 Windows 有，走系统默认浏览器
    except Exception as e:
        say("  %s 调用默认浏览器失败：%r；手动打开：%s" % (WARN, e, url))
        return False
    say("  %s 已用默认浏览器打开 GM 控制台（等了 %.1fs）：%s" % (OK, time.time() - t0, url))
    return True


def cmd_start(P, cfg, args):
    kind, server_cmd = resolve_server(P, cfg)

    head("预检")
    fatal = []
    if kind == "kiana":
        checks = (("服务端目录", P.kiana_dir, "dir"),
                  ("KianaBH.exe", P.kiana_exe, "file"),
                  ("存档 kiana.db", P.kiana_db, "file"))
    else:
        checks = (("服务端目录", P.server, "dir"),
                  ("MongoDB 数据目录", P.db, "dir"),
                  ("mongod.exe", P.mongo_exe, "file"))
    for label, path, ckind in checks:
        ok = os.path.isdir(path) if ckind == "dir" else os.path.isfile(path)
        say("  %s %s %s" % (OK if ok else BAD, pad(label, 18), path))
        if not ok:
            fatal.append(label)

    # 客户端目录是探测出来的，找不到只警告不中止（可能这次带 --no-game）
    if P.client_dir:
        say("  %s %s %s" % (OK, pad("客户端目录", 18), P.client_dir))
    else:
        say("  %s %s (app 下没找到 BH3.exe，本次不会启动游戏)"
            % (WARN, pad("客户端目录", 18)))

    if fatal:
        say("")
        say("  %s 缺少关键组件，已中止：%s" % (BAD, ", ".join(fatal)))
        return 1

    # ---- hosts：直连模式必须有 8.5 域名块，缺失则自动写入 ----
    hok, hmsg = ensure_hosts_block()
    if hok:
        if hmsg == "already":
            say("  %s %s hosts 8.5 块已就绪（%d 条域名 -> 127.0.0.1）"
                % (OK, pad("hosts", 18), len(HOSTS_DOMAINS)))
        else:
            say("  %s %s hosts 8.5 块已写入/修复（%s，%d 条域名）"
                % (OK, pad("hosts", 18), hmsg, len(HOSTS_DOMAINS)))
    else:
        say("  %s %s %s" % (BAD, pad("hosts", 18), hmsg))
        if str(cfg.get("proxy_mode", "off")).lower() == "off":
            say("         直连模式依赖 hosts 指向 127.0.0.1，已中止")
            return 1

    st = load_state(P.state)
    alive = [(k, v) for k, v in (st.get("pids") or {}).items() if pid_alive(v)]
    if alive and not args.force:
        say("  %s 已在运行：%s" % (WARN, ", ".join("%s(PID %s)" % (k, v) for k, v in alive)))
        say("         要重启请先运行 一键停止.vbs，或加 --force")
        return 1
    if alive and args.force:
        say("  %s 先清理旧进程" % WARN)
        cmd_stop(P, cfg, argparse.Namespace(force=True, keep_proxy=False, quiet=True))

    # 重启 / 崩溃后系统代理可能还指着已消失的 mitmdump，先收拾干净再判断
    s = load_state(P.state)
    ports = cfg.get("ports", DEFAULTS["ports"])
    if cleanup_stale_proxy(P, ports, s):
        say("  %s 检测到系统代理指向已失效的 mitmdump，已还原" % WARN)
        save_state(P.state, s)
    dead = fix_dead_system_proxy()
    if dead:
        say("  %s 系统代理开着但 %s 没有服务在听（整机会断网），已关掉" % (WARN, dead))

    kind, server_cmd = resolve_server(P, cfg)
    if not kind:
        say("  %s 找不到服务端程序：%s" % (BAD, P.original_exe))
        return 1
    server_desc = {"source": P.source_dll, "kiana": P.kiana_exe}.get(kind, P.original_exe)
    say("  %s 服务端来源：%s%s" % (OK, server_desc,
                                  "（KianaBH3 8.5 · net9 + SQLite + KCP）" if kind == "kiana" else ""))

    use_proxy, why = decide_proxy(P, cfg, args.mitm, args.direct)
    say("  %s 代理：%s（%s）" % (OK if not use_proxy else INFO,
                                "启用 mitmdump" if use_proxy else "不启用", why))

    # ---- 本机 IP ----
    head("① 本机 IP -> 服务端下发地址")
    host_arg = args.host or cfg.get("host_override") or ""
    host_arg = str(host_arg).strip()
    if host_arg.lower() == "keep":
        say("  %s --host keep：不改 config.json" % WARN)
        lan_ip = None
    else:
        if host_arg and host_arg.lower() != "auto":
            lan_ip, src_desc = host_arg, "命令行指定"
        else:
            lan_ip, src_desc = detect_lan_ip()
        if not lan_ip:
            say("  %s 未识别到局域网 IP，沿用 config.json 现值" % WARN)
        else:
            say("  %s 识别到 %s（%s）" % (OK, lan_ip, src_desc))
            if cfg.get("auto_fix_host", 1):
                if kind == "kiana":
                    changed, old, new = update_kiana_host(P.kiana_cfg, lan_ip)
                    label = "PublicAddress"
                else:
                    changed, old, new = update_gameserver_host(P.server_cfg, lan_ip)
                    label = "Gameserver.Host"
                if changed:
                    say("  %s %s: %s -> %s（原文件已备份 .bak）" % (OK, label, old or "(空)", new))
                else:
                    say("  %s 已是当前值，未改动" % OK)

    # ---- 端口 ----
    head("② 端口占用")
    ports = cfg.get("ports", DEFAULTS["ports"])
    if kind == "kiana":
        # KianaBH3：HTTP 80 + HTTPS 443（直连，hosts 指到 127.0.0.1）+ KCP over UDP
        plan = [("账号 HTTP", ports["http"], "TCP"),
                ("账号 HTTPS", ports.get("https", 443), "TCP"),
                ("游戏服 KCP", ports.get("kcp", 21000), "UDP")]
    else:
        plan = [("MongoDB", ports["mongo"], "TCP"),
                ("游戏服 TCP", ports["game"], "TCP"),
                ("HTTP", ports["http"], "TCP"),
                ("HTTPS", ports["https"], "TCP")]
    if use_proxy:
        plan.append(("代理", ports["proxy"], "TCP"))

    # auto_free_ports=1（默认）：端口被任何进程占用都直接强杀后重查，杀不掉才报错中止
    auto_free = str(cfg.get("auto_free_ports", 1)).lower() not in ("0", "false", "no")

    conflicts = []
    for label, p, proto in plan:
        h = port_holder(p, proto)
        if not h:
            say("  %s %s %d/%s 空闲" % (OK, pad(label, 12), p, proto))
            continue

        if auto_free:
            who = "本项目残留" if is_ours(P, h) else "占用进程"
            say("  %s %s %d/%s 被%s %s(PID %d) 占用，结束进程"
                % (WARN, pad(label, 12), p, proto, who, h["name"], h["pid"]))
            if h["path"]:
                say("      路径：%s" % h["path"])
            kill_tree(h["pid"], h["name"])
            time.sleep(0.4)
            h = port_holder(p, proto)
            if not h:
                say("  %s %s %d/%s 已释放" % (OK, pad(label, 12), p, proto))
                continue

        conflicts.append((label, p, proto, h))

    if conflicts:
        for label, p, proto, h in conflicts:
            say("  %s %s %d/%s 被 %s (PID %d) 占用"
                % (BAD, pad(label, 12), p, proto, h["name"], h["pid"]))
            if h["path"]:
                say("      路径：%s" % h["path"])
        say("")
        say("  %s 端口被其它程序占用。请关掉它，或改 app\\_launch\\config.json 的 ports" % BAD)
        return 1
    say("  %s 端口检查通过" % OK)

    # ---- MongoDB ----
    if kind != "kiana":
        head("③ MongoDB :%d" % ports["mongo"])
        os.makedirs(P.logs, exist_ok=True)
        mongo_log = os.path.join(P.logs, "mongod.log")
        mongo_args = [P.mongo_exe, "--dbpath", P.db, "--port", str(ports["mongo"]),
                      "--bind_ip", "127.0.0.1", "--logpath", mongo_log, "--logappend"]
        mongo_proc = subprocess.Popen(mongo_args, cwd=P.server,
                                      creationflags=DETACHED_PROCESS | CREATE_NO_WINDOW,
                                      stdin=subprocess.DEVNULL,
                                      stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        st = load_state(P.state)
        st.setdefault("pids", {})["mongod"] = mongo_proc.pid
        save_state(P.state, st)
        if not wait_port(ports["mongo"], cfg["wait"]["mongo"]):
            say("  %s MongoDB 未能在 %ss 内就绪，日志：%s" % (BAD, cfg["wait"]["mongo"], mongo_log))
            cmd_stop(P, cfg, argparse.Namespace(force=True, keep_proxy=False, quiet=True))
            return 1
        say("  %s 已就绪 (PID %d)" % (OK, mongo_proc.pid))

    # ---- 游戏服 ----
    if kind == "kiana":
        head("③ KianaBH3 8.5  (HTTP %d / HTTPS %d / KCP over UDP 21000)"
             % (ports["http"], ports.get("https", 443)))
        # 默认无窗口：源码已加 Headless 判定（IConsole.Headless），没有控制台时
        # 不设标题、不画行内输入框、不读键盘，日志只写文件。
        # 想看实时彩色输出就把 config.json 的 kiana_console 设成 1。
        env = dict(os.environ)
        for n in ("http_proxy", "https_proxy", "all_proxy",
                  "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY"):
            env.pop(n, None)      # 服务端自己出网拉 hotfix 时不能绕回 mitm

        show_console = str(cfg.get("kiana_console", 0)).lower() in ("1", "true", "yes")
        if show_console:
            server_proc = subprocess.Popen([P.kiana_exe], cwd=P.kiana_dir, env=env,
                                           creationflags=CREATE_NEW_CONSOLE)
        else:
            os.makedirs(P.logs, exist_ok=True)
            out_log = os.path.join(P.logs, "kianabh.out.log")
            fh = open(out_log, "ab")      # 句柄要留住，否则被 GC 关掉就没输出了
            _log_handles.append(fh)
            server_proc = subprocess.Popen([P.kiana_exe], cwd=P.kiana_dir, env=env,
                                           creationflags=CREATE_NO_WINDOW,
                                           stdin=subprocess.DEVNULL, stdout=fh, stderr=fh)
        st = load_state(P.state)
        st.setdefault("pids", {})["server"] = server_proc.pid
        save_state(P.state, st)
        if not wait_port(ports["http"], cfg["wait"]["server"]):
            say("  %s KianaBH 未能在 %ss 内监听 %d" % (BAD, cfg["wait"]["server"], ports["http"]))
            say("         看服务端日志：%s" % P.kiana_logs)
            cmd_stop(P, cfg, argparse.Namespace(force=True, keep_proxy=False, quiet=True))
            return 1
        https_port = ports.get("https", 443)
        if not wait_port(https_port, 10):
            say("  %s KianaBH 在 %ss 内未监听 HTTPS %d（证书可能加载失败，见服务端日志）"
                % (WARN, 10, https_port))
        say("  %s 已就绪 (PID %d)" % (OK, server_proc.pid))
        say("  %s 网关 %s:21000/UDP（KCP，客户端直连，不走代理）" % (INFO, lan_ip or "-"))
        say("  %s 存档 %s" % (INFO, P.kiana_db))
    else:
        head("④ 游戏服  (TCP %d / HTTP %d / HTTPS %d)" % (ports["game"], ports["http"], ports["https"]))
        if kind == "source":
            base = 'dotnet "%s"' % P.source_dll
            title = "BH3 8.5 GameServer [source build]"
        else:
            base = '"%s"' % P.original_exe
            title = "BH3 8.5 GameServer [original]"
        # stderr 单独落盘：正常日志走 stdout 留在窗口里（GM 指令要看得到），
        # 崩溃堆栈走 stderr 写进 server.err.log，窗口被关了也还能查。
        # config.json 里 server_log=1 时把 stdout 也追加到 server.out.log（排障用）。
        err_log = os.path.join(P.logs, "server.err.log")
        if cfg.get("server_log"):
            run_line = '%s >>"%s" 2>&1' % (base, os.path.join(P.logs, "server.out.log"))
        else:
            run_line = '%s 2>>"%s"' % (base, err_log)
        runner = os.path.join(P.run, "server.cmd")
        os.makedirs(P.run, exist_ok=True)
        lines = ["@echo off", "title " + title, 'cd /d "%s"' % P.server, run_line,
                 "echo.", "echo [ GameServer exited ]  press any key to close this window", "pause >nul"]
        with io.open(runner, "w", encoding="ascii", errors="replace", newline="\r\n") as f:
            f.write("\r\n".join(lines) + "\r\n")

        server_proc = subprocess.Popen(["cmd.exe", "/c", runner], cwd=P.server,
                                       creationflags=CREATE_NEW_CONSOLE)
        st = load_state(P.state)
        st.setdefault("pids", {})["server"] = server_proc.pid
        save_state(P.state, st)

        if not wait_port(ports["game"], cfg["wait"]["server"]):
            say("  %s 游戏服未能在 %ss 内监听 %d" % (BAD, cfg["wait"]["server"], ports["game"]))
            say("         请看弹出的 GameServer 窗口里的报错")
            cmd_stop(P, cfg, argparse.Namespace(force=True, keep_proxy=False, quiet=True))
            return 1
        if port_open(ports["https"]):
            say("  %s 已就绪 (PID %d)，网关 %s:%d" % (OK, server_proc.pid, lan_ip or "-", ports["game"]))
        else:
            say("  %s HTTPS %d 未监听，登录可能失败（检查 Kestrel 证书 / 防火墙）"
                % (WARN, ports["https"]))

    # ---- 代理 ----
    if use_proxy:
        head("%s mitmdump :%d" % ("④" if kind == "kiana" else "⑤", ports["proxy"]))
        scope = str(cfg.get("proxy_scope", "game")).lower()
        if getattr(args, "system_proxy", False):
            scope = "system"
        st = load_state(P.state)
        if scope == "system":
            st["proxy_prev"] = read_proxy()
            save_proxy_backup(P, st["proxy_prev"])
            save_state(P.state, st)

        mitm_out = os.path.join(P.logs, "mitmproxy.log")
        mitm_err = os.path.join(P.logs, "mitmproxy.err.log")
        with open(mitm_out, "ab") as fo, open(mitm_err, "ab") as fe:
            # proxy_offline=1 时让 Proxy85.py 只认本地缓存，未命中直接 404，死活不出网
            mitm_env = dict(os.environ)
            if str(cfg.get("proxy_offline", 0)) in ("1", "true", "True"):
                mitm_env["BH3_PROXY_OFFLINE"] = "1"
            else:
                mitm_env.pop("BH3_PROXY_OFFLINE", None)
            mitm_proc = subprocess.Popen(
                [os.path.join(P.proxy_dir, "mitmdump.exe"), "-s", proxy_script(P),
                 "--listen-port", str(ports["proxy"])],
                cwd=P.proxy_dir, creationflags=CREATE_NO_WINDOW, env=mitm_env,
                stdin=subprocess.DEVNULL, stdout=fo, stderr=fe)
        st.setdefault("pids", {})["proxy"] = mitm_proc.pid
        save_state(P.state, st)

        if wait_port(ports["proxy"], cfg["wait"]["proxy"]):
            if scope == "system":
                set_system_proxy(P, "127.0.0.1:%d" % ports["proxy"])
                say("  %s 已就绪 (PID %d)，系统代理 -> 127.0.0.1:%d"
                    % (OK, mitm_proc.pid, ports["proxy"]))
            else:
                # 只绑游戏进程：不动系统代理，浏览器/QQ 等完全不受影响
                say("  %s 已就绪 (PID %d)，仅游戏进程走代理（系统代理不动）"
                    % (OK, mitm_proc.pid))
        else:
            say("  %s mitmdump 未能启动，跳过代理（只影响资源缓存，不影响登录）" % WARN)
            kill_tree(mitm_proc.pid, "mitmdump")
            st = load_state(P.state)
            st.get("pids", {}).pop("proxy", None)
            restore_system_proxy(P, st)
            save_state(P.state, st)

    # ---- GM 控制台 ----
    # 参考 7.0：服务端就绪后用默认浏览器打开 GM 控制台。放在客户端之前 ——
    # 浏览器先起来，BH3 后起才能抢到前台焦点。
    if kind == "kiana":
        head("GM 控制台")
        open_gm(kind, ports, args)

    # ---- 游戏 ----
    if cfg.get("start_game") and not args.no_game:
        head("%s 启动游戏" % ("⑤" if kind == "kiana" else "⑥"))
        if os.path.isfile(P.game_exe):
            env = None
            scope = str(cfg.get("proxy_scope", "game")).lower()
            if getattr(args, "system_proxy", False):
                scope = "system"
            if use_proxy and scope != "system":
                env = dict(os.environ)
                addr = "http://127.0.0.1:%d" % ports["proxy"]
                for name in ("http_proxy", "https_proxy", "all_proxy",
                             "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY"):
                    env[name] = addr
                env["no_proxy"] = "127.0.0.1,localhost,192.168.*,10.*"
                env["NO_PROXY"] = env["no_proxy"]
                say("  %s 游戏进程环境变量已指向 127.0.0.1:%d" % (INFO, ports["proxy"]))
            elif not use_proxy:
                # 直连模式：清掉父进程可能残留的代理变量，
                # 否则客户端会把请求发给不存在的 8891，导致连不上。
                env = dict(os.environ)
                for name in ("http_proxy", "https_proxy", "all_proxy",
                             "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY",
                             "no_proxy", "NO_PROXY"):
                    env.pop(name, None)
                say("  %s 直连模式：已清除代理环境变量（hosts 直指 127.0.0.1）" % INFO)
            # ---- 启动前注入（CREATE_SUSPENDED，第一条指令之前）----
            # 为什么必须抢在启动前：进到游戏里以后 ACE 会让
            # ReadProcessMemory / VirtualAllocEx 一律 err=5（见 re/STATUS.md 二十五）。
            # 两个来源，都只写一行 dll 路径：
            #   re/_inject_always.txt  常驻，每次启动都注入，不删
            #   re/_dump_once.txt      一次性，注入后删掉
            # 注意用 P.root（安装根目录）。用 app/_launch 往上两级会得到 app/，
            # 标记文件就会被找成 app 下的 re 目录，永远读不到。
            _root = P.root

            def _marker(name):
                path = os.path.join(_root, "re", name)
                if not os.path.isfile(path):
                    return None, path
                try:
                    with open(path, encoding="utf-8") as fh:
                        val = fh.read().strip() or None
                except OSError:
                    return None, path
                # 支持相对路径（相对安装根目录），方便发布包/换盘符后仍能用；
                # 开发机的绝对路径写法保持兼容。
                if val and not os.path.isabs(val):
                    val = os.path.normpath(os.path.join(_root, val))
                return val, path

            _always, _p_always = _marker("_inject_always.txt")
            _once, _p_once = _marker("_dump_once.txt")
            _dlls = [d for d in (_always, _once) if d and os.path.isfile(d)]
            if _dlls:
                import ctypes as _ct
                import ctypes.wintypes            # 子模块必须显式导入，否则 _ct.wintypes 不存在
                _wt = _ct.wintypes
                _k32 = _ct.WinDLL("kernel32", use_last_error=True)
                # 必须显式声明 64 位返回类型：默认 restype 是 c_int，
                # 句柄/远程地址会被截成 32 位（旧代码就踩在这个默认值上）。
                _k32.OpenProcess.restype = _wt.HANDLE
                _k32.OpenProcess.argtypes = [_wt.DWORD, _wt.BOOL, _wt.DWORD]
                _k32.VirtualAllocEx.restype = _ct.c_void_p
                _k32.VirtualAllocEx.argtypes = [_wt.HANDLE, _ct.c_void_p,
                                                _ct.c_size_t, _wt.DWORD, _wt.DWORD]
                _k32.WriteProcessMemory.argtypes = [_wt.HANDLE, _ct.c_void_p,
                                                    _ct.c_void_p, _ct.c_size_t,
                                                    _ct.POINTER(_ct.c_size_t)]
                _k32.GetModuleHandleA.restype = _wt.HMODULE
                _k32.GetProcAddress.restype = _ct.c_void_p
                _k32.GetProcAddress.argtypes = [_wt.HMODULE, _ct.c_char_p]
                _k32.CreateRemoteThread.restype = _wt.HANDLE
                _k32.CreateRemoteThread.argtypes = [_wt.HANDLE, _ct.c_void_p,
                                                    _ct.c_size_t, _ct.c_void_p,
                                                    _ct.c_void_p, _wt.DWORD,
                                                    _ct.POINTER(_wt.DWORD)]
                _proc = subprocess.Popen([P.game_exe],
                                         cwd=os.path.dirname(P.game_exe),
                                         env=env, creationflags=0x4)
                _h = _k32.OpenProcess(0x1F0FFF, False, _proc.pid)
                for _dll in _dlls:
                    _ok = False
                    if _h:
                        _path = _dll.encode("mbcs") + b"\x00"
                        _buf = _k32.VirtualAllocEx(_h, None, len(_path), 0x3000, 0x04)
                        if _buf:
                            _n = _ct.c_size_t(0)
                            if _k32.WriteProcessMemory(_h, _buf, _path, len(_path),
                                                       _ct.byref(_n)):
                                _load = _k32.GetProcAddress(
                                    _k32.GetModuleHandleA(b"kernel32"), b"LoadLibraryA")
                                _tid = _ct.wintypes.DWORD(0)
                                _th = _k32.CreateRemoteThread(
                                    _h, None, 0, _load, _buf, 0, _ct.byref(_tid))
                                if _th:
                                    _k32.WaitForSingleObject(_th, 5000)
                                    _k32.CloseHandle(_th)
                                    _ok = True
                    say("  %s 注入 %s（%s）"
                        % (OK if _ok else WARN, os.path.basename(_dll),
                           "成功" if _ok else "失败，不影响游戏启动"))
                if _h:
                    _k32.CloseHandle(_h)
                # 无论成败都要恢复线程，否则游戏挂在挂起状态
                _ntdll = _ct.WinDLL("ntdll")
                _ntdll.NtResumeProcess(_proc._handle)
                if _once and os.path.isfile(_p_once):
                    try:
                        os.remove(_p_once)
                    except OSError:
                        pass
            else:
                subprocess.Popen([P.game_exe], cwd=os.path.dirname(P.game_exe), env=env)
            say("  %s 已拉起 %s" % (OK, P.game_exe))
        else:
            say("  %s 没找到 BH3.exe。在 app 下扫了一遍也没有；"
                % WARN)
            say("     可在 config.json 里用 \"client_dir\": \"app\\\\client\" 直接指定")

    # ---- 汇总 ----
    head("启动完成")
    if kind == "kiana":
        say("  服务端     : KianaBH3 8.5（net9 / SQLite / KCP）")
        say("  游戏服 UDP : %s:21000  (KCP)" % (lan_ip or "-"))
        say("  账号 HTTP  : %s:%d" % (lan_ip or "-", ports["http"]))
        say("  账号 HTTPS : %s:%d  (自签证书，客户端直连)" % (lan_ip or "-", ports.get("https", 443)))
        say("  GM 控制台  : %s" % gm_url(kind, ports))
        say("  存档       : %s" % P.kiana_db)
        say("  服务端日志 : %s" % P.kiana_logs)
    else:
        say("  MongoDB    : 127.0.0.1:%d" % ports["mongo"])
        say("  游戏服 TCP : %s:%d" % (lan_ip or "-", ports["game"]))
        say("  HTTP/HTTPS : %d / %d" % (ports["http"], ports["https"]))
        say("  日志目录   : %s" % P.logs)
    if use_proxy:
        if str(cfg.get("proxy_scope", "game")).lower() == "system" or getattr(args, "system_proxy", False):
            say("  系统代理   : 127.0.0.1:%d" % ports["proxy"])
        else:
            say("  代理       : 127.0.0.1:%d（仅游戏进程，系统代理未改）" % ports["proxy"])
    say("")
    say("  停止服务   : 运行 一键停止.vbs")
    return 0


# ------------------------------------------------------------------ 停止
def cmd_stop(P, cfg, args):
    quiet = getattr(args, "quiet", False)
    global CHATTY
    old_chatty = CHATTY
    if quiet:
        CHATTY = False
    head("停止")
    st = load_state(P.state)
    ports = cfg.get("ports", DEFAULTS["ports"])
    kiana = str(cfg.get("server_source", "auto")).lower() == "kiana"

    # 1) 系统代理最先还原，避免整机断网
    if not getattr(args, "keep_proxy", False):
        if restore_system_proxy(P, st):
            say("  %s 系统代理已还原" % OK)
        else:
            cur = read_proxy()
            if _proxy_points_to(cur, ports["proxy"]) and not port_open(ports["proxy"]):
                d = dict(cur)
                d["ProxyEnable"] = 0
                write_proxy(d, False)
                say("  %s 代理指向已失效的 mitmdump，已禁用" % OK)
        if winhttp_reset(ports["proxy"]):
            say("  %s WinHTTP 代理也指向本地，已重置为直连" % OK)
    dead = fix_dead_system_proxy()
    if dead:
        say("  %s 系统代理开着但 %s 没人监听，已关掉（避免整机断网）" % (WARN, dead))

    pids = st.get("pids") or {}

    # 2) mitmdump
    stopped = False
    pid = pids.get("proxy")
    if pid and pid_alive(pid):
        stopped = kill_tree(pid, "mitmdump")
    if not stopped:
        p2 = pid_on_port(ports["proxy"])
        if p2 and "mitm" in proc_name(p2).lower():
            stopped = kill_tree(p2, "mitmdump")
    pids.pop("proxy", None)
    if str(cfg.get("proxy_mode", "auto")).lower() == "off":
        if stopped:
            say("  %s mitmdump 已停止" % OK)
    else:
        say("  %s mitmdump 已停止" % OK if stopped else "  %s mitmdump 未在运行" % WARN)

    # 3) 游戏服
    stopped = False
    pid = pids.get("server")
    if pid and pid_alive(pid):
        stopped = kill_tree(pid, "GameServer")
    if not stopped:
        if kiana:
            # 先按端口找（TCP 80 + UDP 21000），只动本项目/KianaBH 的进程
            stop_ports = ((ports["http"], "TCP"), (ports.get("kcp", 21000), "UDP"))
            for port, proto in stop_ports:
                h = port_holder(port, proto)
                if h and (is_ours(P, h) or "kiana" in h["name"].lower()):
                    stopped = kill_tree(h["pid"], h["name"]) or stopped
            if not stopped:
                try:
                    subprocess.run(["taskkill", "/IM", "KianaBH.exe", "/F"],
                                   capture_output=True, timeout=15)
                    stopped = True
                except Exception:
                    pass
            wait_port_closed(ports["http"], 8)
            wait_udp_free(ports.get("kcp", 21000), 8)
        else:
            for port in (ports["game"], ports["https"]):
                p2 = pid_on_port(port)
                if not p2:
                    continue
                name = proc_name(p2).lower()
                if "pemukul" in name or name.startswith("dotnet") or name.startswith("cmd"):
                    stopped = kill_tree(p2, "GameServer")
                    break
                else:
                    say("  %s 端口 %d 被 %s 占用，但不是服务端，已跳过" % (WARN, port, name))
    pids.pop("server", None)
    if not kiana:
        wait_port_closed(ports["game"], 8)
    say("  %s 游戏服已停止" % OK if stopped else "  %s 游戏服未在运行" % WARN)

    # 4) MongoDB —— 注意：Windows 版 mongod 没有 --shutdown 参数（那是 Linux 的），
    #    所以先发不带 /F 的终止信号，不死再强杀。WiredTiger 有 journal，
    #    下次启动会自动回放到一致状态，不会丢已提交的数据。
    #    KianaBH3 用 SQLite，不需要 mongod。
    if kiana:
        pids.pop("mongod", None)
    else:
        running = port_open(ports["mongo"]) or (pids.get("mongod") and pid_alive(pids.get("mongod")))
        if running:
            pid = pids.get("mongod") or pid_on_port(ports["mongo"])
            closed = False
            if pid:
                try:
                    subprocess.run(["taskkill", "/PID", str(pid)], capture_output=True, timeout=15)
                except Exception:
                    pass
                closed = wait_port_closed(ports["mongo"], 6)
                if not closed:
                    kill_tree(pid, "mongod")
                    closed = wait_port_closed(ports["mongo"], 10)
            if closed:
                say("  %s MongoDB 已停止（日志将在下次启动回放）" % OK)
            else:
                say("  %s MongoDB 停止失败，端口 %d 仍被占用" % (BAD, ports["mongo"]))
        else:
            say("  %s MongoDB 未在运行" % WARN)
        pids.pop("mongod", None)

    st["pids"] = pids
    save_state(P.state, st)

    if kiana:
        watch = ((ports["http"], "TCP"), (ports.get("kcp", 21000), "UDP"))
    else:
        watch = tuple((p, "TCP") for p in (ports["mongo"], ports["game"],
                                           ports["http"], ports["https"]))
    left = []
    for p, proto in watch:
        h = port_holder(p, proto)
        if h:
            left.append("%d/%s(%s)" % (p, proto, h["name"]))
    if left:
        say("  %s 仍有端口在监听：%s（可能是别的程序）" % (WARN, ", ".join(left)))
    else:
        say("  %s 端口已全部释放" % OK)
    CHATTY = old_chatty
    return 0


# ------------------------------------------------------------------ 状态
def cmd_status(P, cfg, args):
    head("运行状态")
    ports = cfg.get("ports", DEFAULTS["ports"])
    st = load_state(P.state)
    kiana = str(cfg.get("server_source", "auto")).lower() == "kiana"
    if kiana:
        rows = [("账号 HTTP", ports["http"], "TCP"),
                ("账号 HTTPS", ports.get("https", 443), "TCP"),
                ("游戏服 KCP", ports.get("kcp", 21000), "UDP")]
    else:
        rows = [("MongoDB", ports["mongo"], "TCP"), ("游戏服 TCP", ports["game"], "TCP"),
                ("HTTP", ports["http"], "TCP"), ("HTTPS", ports["https"], "TCP"),
                ("代理", ports["proxy"], "TCP")]
    for label, p, proto in rows:
        h = port_holder(p, proto)
        if h:
            say("  %s %d/%s  监听中  PID=%d  %s" % (pad(label, 12), p, proto, h["pid"], h["name"]))
        else:
            say("  %s %d/%s  未监听" % (pad(label, 12), p, proto))

    say("")
    say("  服务端     : %s" % ("KianaBH3 8.5（net9 / SQLite / KCP UDP 21000）" if kiana
                              else "PemukulPaku 8.3 内核（net6 / MongoDB / TCP 16100）"))
    say("  根目录     : %s" % P.root)
    say("  客户端目录 : %s" % (P.client_dir or "(未找到 BH3.exe)"))
    say("  服务端目录 : %s" % (P.kiana_dir if kiana else P.server))
    if kiana:
        say("  GM 控制台  : %s" % gm_url("kiana", ports))
    say("  存档       : %s" % (P.kiana_db if kiana else P.db))
    cfg_path = P.kiana_cfg if kiana else P.server_cfg
    try:
        with io.open(cfg_path, "r", encoding="utf-8-sig") as f:
            data = json.load(f)
        if kiana:
            host = (data.get("GameServer") or {}).get("PublicAddress")
        else:
            host = (data.get("Gameserver") or {}).get("Host")
        say("  下发地址   : %s" % host)
    except Exception:
        say("  下发地址   : (读不到配置文件)")

    proxy_off = str(cfg.get("proxy_mode", "off")).lower() == "off"
    if proxy_off:
        say("  代理模式   : off（直连，hosts 指 127.0.0.1，无 mitmproxy）")
    else:
        cur = read_proxy()
        say("  系统代理   : enable=%s server=%s"
            % (cur.get("ProxyEnable"), cur.get("ProxyServer") or "-"))
        bk = load_proxy_backup(P)
        if bk:
            say("  代理快照   : 有（上次没还原干净，下次启动会自动还原）")
        if stale_proxy(ports):
            say("  %s 代理开关还开着但 mitmdump 没运行，启动服务栈会自动还原" % WARN)
        if dead_system_proxy():
            say("  %s 系统代理开着但端口没服务在听，整机会断网；下次启动会自动关掉" % BAD)
        say("  代理范围   : %s" % ("整个系统" if str(cfg.get("proxy_scope", "game")).lower() == "system"
                                  else "仅游戏进程（系统代理不动）"))
        say("  离线模式   : %s" % ("开（只认本地缓存）" if str(cfg.get("proxy_offline", 0)) in ("1", "true", "True")
                                  else "关（缺文件会回源）"))
    return 0


# ------------------------------------------------------------------ 编译
# 源码在 app\server\Source，运行文件在 app\server 根目录。
# 这条路只重编译「应用层」4 个 dll + exe，保留自包含运行时和原版 KianaProto.dll，
# 避免 publish 覆盖掉 Proto（体积/内容都和原包不一致，保守起见不动它）。
BUILD_DLLS = ("KianaBH.dll", "KianaBH.exe", "KianaCommon.dll",
              "KianaGameServer.dll", "KianaSdkServer.dll")


def cmd_build(P, cfg, args):
    head("编译服务端源码")
    sln = os.path.join(P.kiana_src, "KianaBH.sln") if P.kiana_src else ""
    if not sln or not os.path.isfile(sln):
        say("  %s 找不到源码工程：%s" % (BAD, sln or "(app/server/Source 不存在)"))
        return 1
    say("  %s 源码：%s" % (OK, P.kiana_src))

    dotnet = shutil.which("dotnet")
    if not dotnet:
        say("  %s 没找到 dotnet，需要安装 .NET SDK 9" % BAD)
        return 1
    say("  %s dotnet：%s" % (OK, dotnet))

    say("  [....] dotnet restore + build（首次约 30~60 秒）")
    for step in (["restore", sln], ["build", sln, "-c", "Release", "--no-restore"]):
        r = subprocess.run([dotnet] + step, cwd=P.kiana_src, capture_output=True,
                           encoding="mbcs", errors="replace")
        if r.returncode != 0:
            tail = (r.stdout or "")[-1500:] + (r.stderr or "")[-800:]
            say("  %s %s 失败：" % (BAD, step[0]))
            say(tail)
            return 1
    say("  %s 编译成功" % OK)

    out = os.path.join(P.kiana_src, "KianaBH", "bin", "Release", "net9.0")
    missing = [n for n in BUILD_DLLS if not os.path.isfile(os.path.join(out, n))]
    if missing:
        say("  %s 产物缺失：%s" % (BAD, ", ".join(missing)))
        return 1

    # 服务端在跑就停掉，否则 dll 会被占用
    if port_holder(ports_get(cfg)["http"], "TCP") or port_holder(ports_get(cfg).get("kcp", 21000), "UDP"):
        say("  %s 服务端在运行，先停掉" % WARN)
        cmd_stop(P, cfg, argparse.Namespace(force=True, keep_proxy=True, quiet=True))
        time.sleep(1)

    bak = os.path.join(P.kiana_dir, "_bak_dll_" + time.strftime("%Y%m%d_%H%M"))
    os.makedirs(bak, exist_ok=True)
    for n in BUILD_DLLS:
        src = os.path.join(P.kiana_dir, n)
        if os.path.isfile(src):
            shutil.copy2(src, os.path.join(bak, n))
    for n in BUILD_DLLS:
        shutil.copy2(os.path.join(out, n), os.path.join(P.kiana_dir, n))
    say("  %s 已部署到 %s" % (OK, P.kiana_dir))
    say("  %s 旧文件备份：%s" % (INFO, bak))
    say("")
    say("  下一步：运行 一键启动.vbs 拉起服务栈")
    return 0


def ports_get(cfg):
    return cfg.get("ports", DEFAULTS["ports"])


def cmd_restore_hosts(P, cfg, args):
    """一键还原断网（host）：移除 8.5 hosts 块，恢复公网解析。"""
    head("还原 hosts（移除 BH3 8.5 直连块）")
    removed, err = restore_hosts_block()
    if removed < 0:
        say("  %s 移除失败：%s" % (BAD, err))
        return 1
    if removed == 0:
        say("  %s hosts 里没有 8.5 托管块，无需改动（已刷新 DNS）" % OK)
    else:
        say("  %s 已移除 8.5 hosts 块（%d 行），并刷新 DNS" % (OK, removed))
    dead = fix_dead_system_proxy()
    if dead:
        say("  %s 系统代理指向失效端口 %s，已关闭" % (WARN, dead))
    say("  %s 网络已恢复为正常解析；重新用一键启动时会自动写回 hosts 块" % OK)
    return 0


def cmd_restart(P, cfg, args):
    args.force = True
    cmd_stop(P, cfg, argparse.Namespace(force=True, keep_proxy=False, quiet=True))
    time.sleep(1)
    return cmd_start(P, cfg, args)


# ------------------------------------------------------------------ main
def main():
    ap = argparse.ArgumentParser(description="BH3 8.5 私服一键启停")
    ap.add_argument("action", nargs="?", default="start",
                    choices=["start", "stop", "restart", "status", "build", "restore-hosts"])
    ap.add_argument("--force", action="store_true", help="忽略已在运行/强制重启")
    ap.add_argument("--no-game", action="store_true", help="不启动游戏")
    ap.add_argument("--no-browser", action="store_true",
                    help="启动后不用默认浏览器打开 GM 控制台（等价环境变量 BH3_NO_BROWSER=1）")
    ap.add_argument("--mitm", action="store_true", help="强制启用 mitmdump 代理")
    ap.add_argument("--direct", action="store_true", help="强制不启用代理")
    ap.add_argument("--host", default="", help="指定 Gameserver.Host：IP / auto / keep")
    ap.add_argument("--keep-proxy", action="store_true", help="停止时不动系统代理")
    ap.add_argument("--system-proxy", action="store_true",
                    help="让整个系统走代理（默认只绑游戏进程，不改系统代理）")
    ap.add_argument("--quiet", action="store_true", help="静默（内部用）")
    args = ap.parse_args()

    cfg = load_config()
    P = Paths(cfg)
    log = setup_stdio(P.logs, echo_file=not args.quiet)

    if not args.quiet:
        say("%s  %s" % (time.strftime("%Y-%m-%d %H:%M:%S"), args.action))
        if log:
            say("日志：%s" % log)
        if not is_admin():
            say("当前未提权：启动游戏 / 结束游戏进程可能失败，建议用 一键启动.vbs")

    if args.action == "start":
        rc = cmd_start(P, cfg, args)
    elif args.action == "stop":
        rc = cmd_stop(P, cfg, args)
    elif args.action == "restart":
        rc = cmd_restart(P, cfg, args)
    elif args.action == "build":
        rc = cmd_build(P, cfg, args)
    elif args.action == "restore-hosts":
        rc = cmd_restore_hosts(P, cfg, args)
    else:
        rc = cmd_status(P, cfg, args)
    return rc


if __name__ == "__main__":
    try:
        sys.exit(main())
    except KeyboardInterrupt:
        sys.exit(130)
