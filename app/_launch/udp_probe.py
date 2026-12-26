# -*- coding: utf-8 -*-
"""21000/UDP 探针：只收不发，用来判定客户端是否真的发 KCP 握手包。

用法: python udp_probe.py [秒数] [端口]
输出每收到一个包打一行，结束时打印汇总。
"""
import socket
import sys
import time

DURATION = int(sys.argv[1]) if len(sys.argv) > 1 else 60
PORT = int(sys.argv[2]) if len(sys.argv) > 2 else 21000

sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
sock.bind(("0.0.0.0", PORT))
sock.settimeout(1.0)

print("[probe] listening udp/%d for %ds" % (PORT, DURATION), flush=True)
deadline = time.time() + DURATION
total = 0
peers = {}

while time.time() < deadline:
    try:
        data, addr = sock.recvfrom(4096)
    except socket.timeout:
        continue
    except Exception as exc:  # noqa: BLE001
        print("[probe] error:", exc, flush=True)
        break
    total += 1
    peers[addr] = peers.get(addr, 0) + 1
    head = data[:24].hex()
    print("[probe] #%d from %s:%d  len=%d  head=%s" % (
        total, addr[0], addr[1], len(data), head), flush=True)

print("[probe] done  total=%d  peers=%s" % (
    total, ", ".join("%s:%d x%d" % (a[0], a[1], n) for a, n in peers.items()) or "none"),
    flush=True)
