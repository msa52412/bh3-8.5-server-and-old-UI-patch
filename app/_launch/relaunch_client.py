#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""relaunch_client.py — 只重启客户端，服务端/代理按需补起。

为什么需要它
------------
一键启动拉起的 BH3.exe 之所以走代理，靠的是**启动时塞进进程的环境变量**
（http_proxy=127.0.0.1:8891），不是系统代理、也不是透明拦截（mitmdump 就是普通
HTTP 代理，没带 --mode local）。所以只要不是从这个启动器里起来的客户端，
就**没有代理**：资源不走缓存、报告接口直连，表现就是"重启客户端就没代理了"。

这个脚本做三件事：
  1. 查服务端（KianaBH.exe）和代理（TCP 8891）在不在；缺了就调
     `launch_all.py start --no-game` 补起（不会重开游戏）；
  2. 杀掉现有 BH3.exe；
  3. 用**与启动器完全相同的环境变量** + CREATE_SUSPENDED 预注入拉起客户端。

用法：
    python app/_launch/relaunch_client.py            # 补起依赖 + 重启客户端
    python app/_launch/relaunch_client.py --fast     # 不补依赖，直接重启
    python app/_launch/relaunch_client.py --no-inject
"""
import json
import os
import socket
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))         # <root>（HERE 是 <root>/app/_launch）
CFG = os.path.join(HERE, "config.json")
LAUNCH = os.path.join(HERE, "launch_all.py")
# 2026-11-12：re/tools 已清理，重启能力搬进运行时工具包
RELAUNCH = os.path.join(ROOT, "app", "tools", "live", "relaunch.py")
LOGS = os.path.join(ROOT, "logs")


def say(msg):
    print(msg)
    sys.stdout.flush()
    try:
        os.makedirs(LOGS, exist_ok=True)
        p = os.path.join(LOGS, "launcher_%s.log" % time.strftime("%Y%m%d"))
        with open(p, "a", encoding="utf-8") as f:
            f.write("[%s] [client] %s\n" % (time.strftime("%H:%M:%S"), msg))
    except OSError:
        pass


def load_cfg():
    try:
        with open(CFG, encoding="utf-8") as f:
            return json.load(f)
    except Exception:
        return {}


def tcp_open(port, host="127.0.0.1", timeout=0.4):
    try:
        with socket.create_connection((host, port), timeout):
            return True
    except OSError:
        return False


def proc_running(name):
    r = subprocess.run(["tasklist", "/FI", "IMAGENAME eq %s" % name],
                       capture_output=True, text=True, encoding="mbcs",
                       errors="replace")
    return name.lower() in (r.stdout or "").lower()


def main():
    cfg = load_cfg()
    ports = cfg.get("ports", {})
    proxy_port = ports.get("proxy", 8891)
    fast = "--fast" in sys.argv
    no_inject = "--no-inject" in sys.argv

    if not os.path.isfile(RELAUNCH):
        say("找不到 %s" % RELAUNCH)
        return 2

    need_server = not proc_running("KianaBH.exe")
    proxy_off = str(cfg.get("proxy_mode", "auto")).lower() == "off"
    need_proxy = (not proxy_off) and (not tcp_open(proxy_port))
    if need_server or need_proxy:
        miss = []
        if need_server:
            miss.append("服务端 KianaBH")
        if need_proxy:
            miss.append("代理 :%d" % proxy_port)
        say("检测到未就绪：%s" % "、".join(miss))
        if fast:
            say("--fast：不补起，直接重启客户端（登录/资源可能失败）")
        else:
            say("补起服务端与代理（不启动游戏）…")
            r = subprocess.run([sys.executable, LAUNCH, "start", "--no-game",
                                "--quiet"], cwd=HERE)
            say("launch_all start --no-game 返回 %d" % r.returncode)
            t0 = time.time()
            while time.time() - t0 < 90:
                if proc_running("KianaBH.exe") and (proxy_off or tcp_open(proxy_port)):
                    break
                time.sleep(1.5)
            ok = proc_running("KianaBH.exe") and (proxy_off or tcp_open(proxy_port))
            say("依赖就绪：%s" % ("是" if ok else "否（继续，失败再查日志）"))

    cmd = [sys.executable, RELAUNCH]
    if no_inject:
        cmd.append("--no-inject")
    say("重启客户端：%s" % " ".join(cmd))
    r = subprocess.run(cmd, cwd=ROOT)
    say("客户端启动返回 %d" % r.returncode)
    return r.returncode


if __name__ == "__main__":
    sys.exit(main())
