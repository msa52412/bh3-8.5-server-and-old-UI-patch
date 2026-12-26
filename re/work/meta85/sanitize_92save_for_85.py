# -*- coding: utf-8 -*-
r"""
把 9.2 存档复制一份到 8.5 数据库目录，并洗掉 8.5 不存在的内容，备用。
不修改 9.2 原档，不修改 8.5 当前运行中的 kiana.db。

用法：
    python sanitize_92save_for_85.py            # 生成新的 sanitized 文件
输出：
    D:\BH3\8.5\app\server\Config\Database\kiana.db.from92_sanitized_<时间戳>
"""
import sqlite3, json, os, time, collections

SRC = r"D:/BH3/9.2/server/runtime/Config/Database/kiana.db"
RES = r"D:/BH3/8.5/app/server/Resources/ExcelOutput/"
OUT_DIR = r"D:/BH3/8.5/app/server/Config/Database"

def L(n):
    return json.load(open(RES + n, encoding="utf-8"))

def main():
    ts = time.strftime("%Y%m%d_%H%M%S")
    dst = os.path.join(OUT_DIR, "kiana.db.from92_sanitized_%s" % ts)
    if os.path.exists(dst):
        raise SystemExit("exists: " + dst)

    # ---- 8.5 合法集合 ----
    w = {r["ID"] for r in L("WeaponData.json")}
    w_type = {r["ID"]: r.get("BAGPGPONONJ") for r in L("WeaponData.json")}
    s = {r["ID"] for r in L("StigmataData.json")}
    m = {r["ID"] for r in L("MaterialData.json")}
    dress_rows = L("DressData.json")
    dr = {r["dressID"] for r in dress_rows}
    dress_by_avatar = {}
    for r in dress_rows:
        for aid in (r.get("avatarIDList") or []):
            dress_by_avatar.setdefault(aid, []).append(r["dressID"])
    es = L("ElfSkillData.json")
    elf_skill_ids = {r.get("ElfSkillID") for r in es}
    ef = {r["ElfID"] for r in L("Elf_AstraMate_Data.json")}
    av_rows = L("AvatarData.json")
    av = {r["avatarID"]: r for r in av_rows}
    av_skills = {r["avatarID"]: set(r.get("skillList") or []) for r in av_rows}
    sub = {r["avatarSubSkillId"] for r in L("AvatarSubSkillData.json")}
    head_ids = {r.get("headID") for r in L("CustomHeadData.json")}
    frame_ids = {r.get("id") for r in L("FrameData.json")}
    pend_ids = {r.get("PendantId") for r in L("PhonePendantData.json")}
    boss_ids = {r.get("BossId") for r in L("ExBossMonsterData.json")}
    site_ids = {r.get("SiteID") for r in L("UltraEndlessSite.json")}
    theme_ids = {r.get("SpaceShipConfigID") for r in L("EntryThemeData.json")}

    # ---- 从 9.2 只读快照复制 ----
    src = sqlite3.connect("file:%s?mode=ro" % SRC.replace("\\", "/"), uri=True)
    dst_con = sqlite3.connect(dst)
    with dst_con:
        src.backup(dst_con)
    src.close()
    print("copied 9.2 -> %s" % dst)

    con = sqlite3.connect(dst)
    cur = con.cursor()
    log = collections.OrderedDict()

    uids = [r[0] for r in cur.execute("select Uid from InventoryData")]
    for uid in uids:
        # ---------------- Inventory ----------------
        mat_s, wp_s, st_s, nx = cur.execute(
            "select MaterialItems,WeaponItems,StigmataItems,NextUniqueId from InventoryData where Uid=?", (uid,)).fetchone()
        ma, wa, sa = json.loads(mat_s), json.loads(wp_s), json.loads(st_s)
        ma2 = [x for x in ma if x["ItemId"] in m]
        wa2 = [x for x in wa if x["ItemId"] in w]
        sa2 = [x for x in sa if x["ItemId"] in s]
        removed_m = sorted({x["ItemId"] for x in ma} - {x["ItemId"] for x in ma2})
        removed_w = sorted({x["ItemId"] for x in wa} - {x["ItemId"] for x in wa2})
        removed_s = sorted({x["ItemId"] for x in sa} - {x["ItemId"] for x in sa2})
        log["uid%d_mat" % uid] = "%d->%d removed_ids=%s" % (len(ma), len(ma2), removed_m)
        log["uid%d_wp" % uid] = "%d->%d removed_ids=%s" % (len(wa), len(wa2), removed_w)
        log["uid%d_st" % uid] = "%d->%d removed_ids=%s" % (len(sa), len(sa2), removed_s)

        kept_w_uid = {x["UniqueId"]: x for x in wa2}
        kept_s_uid = {x["UniqueId"]: x for x in sa2}

        # ---------------- Avatars ----------------
        avs = json.loads(cur.execute("select Avatars from Avatar where Uid=?", (uid,)).fetchone()[0])
        avs2, kept_av = [], set()
        removed_av = []
        for a in avs:
            aid = a["AvatarId"]
            if aid not in av:
                removed_av.append(aid)
                continue
            # weapon ref
            wu = a.get("WeaponUniqueId") or 0
            if wu and wu not in kept_w_uid:
                # try same-type unequipped weapon from inventory
                allowed = set(av[aid].get("weaponBaseTypeList") or [])
                pick = None
                for x in wa2:
                    if x.get("EquipAvatar") in (0, None, aid) and w_type.get(x["ItemId"]) in allowed:
                        pick = x
                        break
                if pick:
                    a["WeaponUniqueId"] = pick["UniqueId"]
                    pick["EquipAvatar"] = aid
                else:
                    a["WeaponUniqueId"] = 0
            # stigmata refs
            stg = a.get("Stigmata") or {}
            a["Stigmata"] = {k: (v if v in kept_s_uid else 0) for k, v in stg.items()}
            # skills / subskills
            new_skills = []
            for sl in a.get("SkillList") or []:
                if sl.get("SkillId") not in av_skills.get(aid, set()):
                    continue
                sl["SubSkillList"] = [x for x in (sl.get("SubSkillList") or []) if x.get("SubSkillId") in sub]
                new_skills.append(sl)
            a["SkillList"] = new_skills
            # dresses
            dl = [d for d in (a.get("DressList") or []) if d in dr]
            if a.get("DressId") not in dr:
                cand = sorted(dress_by_avatar.get(aid, []))
                if dl:
                    a["DressId"] = dl[0]
                elif cand:
                    a["DressId"] = cand[0]
                    dl.insert(0, cand[0])
                else:
                    a["DressId"] = 0
            if not dl and a.get("DressId"):
                dl = [a["DressId"]]
            a["DressList"] = dl
            avs2.append(a)
            kept_av.add(aid)
        log["uid%d_avatars" % uid] = "%d->%d removed=%s" % (len(avs), len(avs2), removed_av)

        # clear equipment refs to removed avatars
        for x in wa2:
            if x.get("EquipAvatar") and x["EquipAvatar"] not in kept_av:
                x["EquipAvatar"] = 0
        for x in sa2:
            if x.get("EquipAvatar") and x["EquipAvatar"] not in kept_av:
                x["EquipAvatar"] = 0

        cur.execute("update InventoryData set MaterialItems=?,WeaponItems=?,StigmataItems=?,NextUniqueId=? where Uid=?",
                    (json.dumps(ma2, ensure_ascii=False), json.dumps(wa2, ensure_ascii=False),
                     json.dumps(sa2, ensure_ascii=False), nx, uid))
        cur.execute("update Avatar set Avatars=? where Uid=?", (json.dumps(avs2, ensure_ascii=False), uid))

        # ---------------- Elfs ----------------
        er = cur.execute("select Elfs,ElfsFragment from ElfsData where Uid=?", (uid,)).fetchone()
        el0 = json.loads(er[0])
        el2, removed_elf = [], []
        for e in el0:
            if e.get("ElfId") not in ef:
                removed_elf.append(e.get("ElfId"))
                continue
            e["SkillList"] = [sk for sk in (e.get("SkillList") or []) if sk.get("SkillId") in elf_skill_ids]
            if e.get("EquipTalentIdList"):
                e["EquipTalentIdList"] = []
            el2.append(e)
        frag = json.loads(er[1]) if er[1] else None
        if isinstance(frag, dict):
            frag2 = {k: v for k, v in frag.items() if str(k).isdigit() and int(k) in ef}
        elif isinstance(frag, list):
            frag2 = [x for x in frag if not (isinstance(x, dict) and x.get("ElfId") not in ef)]
        else:
            frag2 = frag
        log["uid%d_elfs" % uid] = "%d->%d removed=%s" % (len(el0), len(el2), removed_elf)
        cur.execute("update ElfsData set Elfs=?,ElfsFragment=? where Uid=?",
                    (json.dumps(el2, ensure_ascii=False), json.dumps(frag2, ensure_ascii=False), uid))

        # ---------------- Lineups ----------------
        lr = cur.execute("select Lineups from Lineup where Uid=?", (uid,)).fetchone()
        if lr and lr[0]:
            lines = json.loads(lr[0])
            kept_elf = {e["ElfId"] for e in el2}
            def fix_team(t):
                if isinstance(t, dict):
                    if isinstance(t.get("AvatarIds"), list):
                        t["AvatarIds"] = [x for x in t["AvatarIds"] if x in kept_av]
                    if isinstance(t.get("ElfIds"), list):
                        t["ElfIds"] = [x for x in t["ElfIds"] if x in kept_elf]
                return t
            if isinstance(lines, dict):
                lines2 = {k: fix_team(v) for k, v in lines.items()}
            elif isinstance(lines, list):
                lines2 = [fix_team(v) for v in lines]
            else:
                lines2 = lines
            cur.execute("update Lineup set Lineups=? where Uid=?", (json.dumps(lines2, ensure_ascii=False), uid))
            log["uid%d_lineups" % uid] = "filtered"

        # ---------------- Player ----------------
        pr = cur.execute("select HeadIcon,HeadFrame,WarshipId,PhonePendantId,AssistantAvatarId,ExBossMonster,WarshipAvatar,Abyss from Player where Uid=?", (uid,)).fetchone()
        if pr:
            head, frame, warship, pend, assist, exboss, ws, abyss = pr
            new_head = head if head in head_ids else 161001
            new_frame = frame if frame in frame_ids else 200001
            new_warship = warship if warship in theme_ids else 0
            new_pend = pend if pend in pend_ids else 350005
            new_assist = assist if assist in kept_av else 101
            try:
                eb = json.loads(exboss) if exboss else []
                eb2 = [x for x in eb if x in boss_ids]
            except Exception:
                eb2 = exboss
            try:
                wsj = json.loads(ws) if ws else {}
                if isinstance(wsj, dict) and wsj.get("FirstAvatarId") not in kept_av:
                    wsj["FirstAvatarId"] = 101
                ws2 = json.dumps(wsj, ensure_ascii=False)
            except Exception:
                ws2 = ws
            try:
                abj = json.loads(abyss) if abyss else {}
                if isinstance(abj, dict) and abj.get("SiteId") not in site_ids:
                    abj["SiteId"] = 0
                ab2 = json.dumps(abj, ensure_ascii=False)
            except Exception:
                ab2 = abyss
            cur.execute("update Player set HeadIcon=?,HeadFrame=?,WarshipId=?,PhonePendantId=?,AssistantAvatarId=?,ExBossMonster=?,WarshipAvatar=?,Abyss=? where Uid=?",
                        (new_head, new_frame, new_warship, new_pend, new_assist,
                         json.dumps(eb2) if isinstance(eb2, list) else eb2, ws2, ab2, uid))
            log["uid%d_player" % uid] = "head/frame/warship/pendant/assist=%s/%s/%s/%s/%s" % (
                new_head, new_frame, new_warship, new_pend, new_assist)

    con.commit()
    try:
        cur.execute("pragma wal_checkpoint(TRUNCATE)")
        con.commit()
    except Exception:
        pass
    # compact
    try:
        con.execute("vacuum")
    except Exception as e:
        print("vacuum skip:", e)
    con.close()

    for k, v in log.items():
        print(" ", k, ":", v)
    print("OUT =", dst)

if __name__ == "__main__":
    main()
