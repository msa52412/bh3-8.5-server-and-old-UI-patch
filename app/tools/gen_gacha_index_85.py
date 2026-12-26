# -*- coding: utf-8 -*-
"""
8.5 版 GM 卡池候选清单生成器（参考 7.0 server-v2 tools/gen_gacha_index.py）。

产物:
    app/server/Config/Data/gm_gacha_index.json

输入:
    app/server/Config/Data/gacha_85.json           角色卡/装备星级与目录
    app/server/Config/Data/item_catalog_85.json    中文/英文物品名
    app/server/Resources/ExcelOutput/AvatarData.json
    app/server/Resources/ExcelOutput/WeaponData.json
    app/server/Resources/ExcelOutput/StigmataData.json

口径:
  * 角色: 过滤服务端 AvatarDataExcel.Loaded 排除的 316 与 9000~20000；star: unlockStar 3=S /
    2=A / 1=B；掉落用角色卡 id（card_id）。
  * 武器: 按 (名字, 星级) 分组，排除 6★（超限武器）；id 取满星且 evoID=0 的最小 id。
  * 圣痕: 按 (名字, 星级) 分组；部位从名字尾部（上/中/下）取；套装用 StigmataData 的
    setID 字段（8.5 混淆列名 DJLKGGKHPAH，已按 7.0 setID 逐项校验一致）。
  * 完整套装: 按 setID 分组，T/M/B 各取星级最高的一件；混搭套（三件不同名）保留 parts。

用法:
    python app/tools/gen_gacha_index_85.py            # 预览统计
    python app/tools/gen_gacha_index_85.py --apply    # 写 gm_gacha_index.json
"""
import io
import json
import os
import re
import sys
import time
from collections import Counter, defaultdict

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SERVER = os.path.join(ROOT, "app", "server")
DATA = os.path.join(SERVER, "Config", "Data")
EXCEL = os.path.join(SERVER, "Resources", "ExcelOutput")
OUT = os.path.join(DATA, "gm_gacha_index.json")

POS_SUFFIX = [(u"（上）", "T"), (u"（中）", "M"), (u"（下）", "B")]
POS_RANK = {"T": 0, "M": 1, "B": 2}
PH_PREFIX = u"[未收录]"
# 与 AvatarDataExcel.Loaded 保持一致：316 与 9000~20000 不装载
def avatar_loaded(aid):
    return aid != 316 and not (9000 <= aid <= 20000)

def load_json(name, base=DATA):
    with io.open(os.path.join(base, name), "r", encoding="utf-8") as f:
        return json.load(f)

def text(v):
    return (u"" if v is None else str(v)).strip()

def is_ph(name):
    return (not name) or name.startswith(PH_PREFIX) or name == u"/"

def pick_full_id(ids, meta):
    def rarity(i):
        return (meta.get(i) or {}).get("rarity") or 0
    rmax = max(rarity(i) for i in ids)
    cands = [i for i in ids if rarity(i) == rmax]
    term = [i for i in cands if not (meta.get(i) or {}).get("evoID")]
    return min(term or cands)

def set_display_name(bases):
    if len(set(bases)) == 1:
        return bases[0]
    tails = [b.rsplit(u"·", 1)[-1] for b in bases]
    if len(set(tails)) == 1 and all(u"·" in b for b in bases):
        return tails[0]
    return bases[2]

def build():
    g = load_json("gacha_85.json")
    cat = load_json("item_catalog_85.json")["categories"]
    av_meta = {r["avatarID"]: r for r in load_json("AvatarData.json", EXCEL) if r}
    w_meta = {r["ID"]: r for r in load_json("WeaponData.json", EXCEL)}
    s_meta = {r["ID"]: r for r in load_json("StigmataData.json", EXCEL)}

    # ---- 角色
    out_avatar = []
    for aid_s, row in g.get("avatars", {}).items():
        aid = int(aid_s)
        if not avatar_loaded(aid):
            continue
        card = int(row.get("card_id") or 0)
        if not card:
            continue
        star_num = int(row.get("unlock_star") or 1)
        star = "S" if star_num >= 3 else "A" if star_num == 2 else "B"
        names = cat.get("avatar", {}).get(aid_s) or [u"[未收录] %d" % aid]
        zh = text(names[0]) or (u"[未收录] %d" % aid)
        en = text(names[1]) if len(names) > 1 else u""
        alias = en if en and en != zh else u""
        out_avatar.append({"id": aid, "card": card, "name": zh, "alias": alias, "star": star})
    star_rank = {"S": 0, "A": 1, "B": 2}
    out_avatar.sort(key=lambda x: (star_rank.get(x["star"], 9), x["id"]))

    # ---- 武器（<=5★，按 名字+星级 折叠进化链）
    wg = defaultdict(list)
    for k, row in g.get("weapons", {}).items():
        star = int(row.get("max_rarity") or 0)
        if star > 5:
            continue
        i = int(k)
        nm = text((cat.get("weapon", {}).get(k) or [u""])[0])
        if not nm:
            nm = u"[未收录] %d" % i
        wg[(nm, star)].append(i)
    out_weapon = []
    for (nm, star), ids in wg.items():
        out_weapon.append({
            "id": pick_full_id(ids, w_meta),
            "name": nm,
            "star": star,
            "ids": sorted(ids),
            "ph": is_ph(nm),
        })
    out_weapon.sort(key=lambda x: (x["ph"], -x["star"], x["name"], x["id"]))

    # ---- 圣痕（全星级）
    sg = defaultdict(list)
    for k, row in g.get("stigmata", {}).items():
        star = int(row.get("max_rarity") or 0)
        i = int(k)
        nm = text((cat.get("stigmata", {}).get(k) or [u""])[0])
        if not nm:
            nm = u"[未收录] %d" % i
        sg[(nm, star)].append(i)
    out_stigma = []
    for (nm, star), ids in sg.items():
        iid = pick_full_id(ids, s_meta)
        pos, base = None, nm
        for suf, tag in POS_SUFFIX:
            if nm.endswith(suf):
                pos, base = tag, nm[: -len(suf)]
                break
        out_stigma.append({
            "id": iid,
            "name": nm,
            "star": star,
            "ids": sorted(ids),
            "ph": is_ph(nm),
            "pos": pos,
            "base": base,
            "set": int((s_meta.get(iid) or {}).get("DJLKGGKHPAH") or 0),
        })
    out_stigma.sort(key=lambda x: (x["ph"], x["base"], POS_RANK.get(x["pos"], 9), -x["star"], x["id"]))

    # ---- 完整三件套（按 setID 分组）
    grouped = defaultdict(dict)
    for it in out_stigma:
        if it["ph"] or not it["pos"] or not it["set"]:
            continue
        cur = grouped[it["set"]]
        prev = cur.get(it["pos"])
        if prev is None or it["star"] > prev["star"]:
            cur[it["pos"]] = it
    out_sets = []
    for sid, v in grouped.items():
        if len(v) != 3:
            continue
        bases = [v[p]["base"] for p in ("T", "M", "B")]
        name = set_display_name(bases)
        mix = len(set(bases)) > 1
        out_sets.append({
            "name": name,
            "star": max(v[p]["star"] for p in ("T", "M", "B")),
            "set": sid,
            "mix": mix,
            "parts": bases if mix else [],
            "t": v["T"]["id"],
            "m": v["M"]["id"],
            "b": v["B"]["id"],
        })
    out_sets.sort(key=lambda x: (-x["star"], x["name"], x["set"]))

    return {
        "generated": time.strftime("%Y-%m-%d %H:%M:%S"),
        "source": "gacha_85.json + item_catalog_85.json + ExcelOutput",
        "avatars": out_avatar,
        "weapons": out_weapon,
        "stigmata": out_stigma,
        "sets": out_sets,
    }

def main():
    idx = build()
    print(u"角色 %d 个（S %d / A %d / B %d）" % (
        len(idx["avatars"]),
        sum(1 for x in idx["avatars"] if x["star"] == "S"),
        sum(1 for x in idx["avatars"] if x["star"] == "A"),
        sum(1 for x in idx["avatars"] if x["star"] == "B")))
    print(u"武器 %d 件（未收录 %d，6★ 已排除） 星级 %s" % (
        len(idx["weapons"]),
        sum(1 for x in idx["weapons"] if x["ph"]),
        dict(sorted(Counter(x["star"] for x in idx["weapons"]).items(), reverse=True))))
    print(u"圣痕 %d 件（未收录 %d） 星级 %s" % (
        len(idx["stigmata"]),
        sum(1 for x in idx["stigmata"] if x["ph"]),
        dict(sorted(Counter(x["star"] for x in idx["stigmata"]).items(), reverse=True))))
    print(u"完整套装 %d 套（混搭套 %d 套）" % (
        len(idx["sets"]), sum(1 for s in idx["sets"] if s["mix"])))
    body = json.dumps(idx, ensure_ascii=False, separators=(",", ":"))
    print(u"JSON %d 字节" % len(body.encode("utf-8")))
    if "--apply" not in sys.argv:
        print(u"（预览模式，加 --apply 才写文件）")
        return 0
    os.makedirs(DATA, exist_ok=True)
    with io.open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write(body)
    print(u"已写入 " + OUT)
    return 0

if __name__ == "__main__":
    sys.exit(main())
