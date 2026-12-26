# -*- coding: utf-8 -*-
r"""
生成崩坏3 8.5《装备物品ID表》：
    数据源（全部只读）：
      app\server\Resources\TextMap\TextMapEN.json          hash -> 英文文本
      app\server\Resources\ExcelOutput\*.json              8.5 服务端表
      D:\BH3\7.0\7.0\tools\{cn_names,mat_names,gen_item_tables}.py
                                                          7.0 中文译名字典（打底）
      D:\BH3\7.0\docs\装备物品ID表.csv                       7.0 产物（按 id / 内部代号回填）
      re\work\meta85\_wiki85\mhy_*.json                     米游社百科图鉴清单（2026-12 抓取）
    输出：
      doc\装备物品ID表_8.5.xlsx（总表 / 武器 / 圣痕 / 材料 / 角色 / 说明）
      doc\装备物品ID表_8.5.csv （总表，UTF-8 BOM）

8.5 表结构要点（相对 7.0）：
  * MaterialData 字段错位：物品名 hash 在 BaseType；displayTitle 是描述；
    displayDescription 是 MaterialIcons 路径；iconPath 是 MaterialFigures 路径；
    物品类型字符串在 HNONCEEBAJG；稀有度在混淆字段 HJFPMPMOMFG（与 7.0 星级 100% 吻合）。
  * WeaponData：baseType 在混淆字段 BAGPGPONONJ（1..16）；图标路径在 FHKEEJKGCLF。
  * StigmataData：baseType 明文（1=上 2=中 3=下），displayTitle/iconPath 明文。
  * AvatarData：fullName 明文 hash，unlockStar 明文。
"""
import io
import json
import os
import re
import sys
import csv
from collections import defaultdict

from openpyxl import Workbook
from openpyxl.styles import Alignment, Font, PatternFill
from openpyxl.utils import get_column_letter

ROOT85 = r"D:\BH3\8.5"
RES = os.path.join(ROOT85, "app", "server", "Resources")
OUT_XLSX = os.path.join(ROOT85, "doc", "装备物品ID表_8.5.xlsx")
OUT_CSV = os.path.join(ROOT85, "doc", "装备物品ID表_8.5.csv")
CSV70 = r"D:\BH3\7.0\docs\装备物品ID表.csv"

sys.path.insert(0, r"D:\BH3\7.0\7.0\tools")
import cn_names  # noqa: E402
import mat_names  # noqa: E402
from gen_item_tables import AVATAR_CN  # noqa: E402

# ---------------------------------------------------------------- 8.5 补充译名
# 角色：7.0 AVATAR_CN / 7.0 产物未覆盖的 id
AVATAR_NEW_85 = {
    115: "咚！炽愿吉星",
    512: "天命难逃",
    613: "浮生·渡尘之羽",
    806: "天光驰彻",
    2511: "甜辣女孩",
    2902: "天行·绘星之卷",
    3102: "一客逍游",
    9071: "终焉之律者",
    20201: "深空定锚·曙光",
    20301: "女武神·重机",
    20302: "逆命魔龙·降临！",
    20401: "女武神·巡矢",
    20402: "位面武器·失序时空",
    20501: "享乐狂宴·邀影",
    20601: "破弃孤光·逐影",
    20701: "瞒天乐游·曙影",
    20801: "孑遗千星",
    20901: "诡戏千役「友情出演！」",
    21001: "嗨♪爱愿妖精♥",
    # 20001 Entropy_1P_C1_FA / 20101 Entropy_2P_C1_MA 暂无官方中文名
}

# 武器：英文名 -> 中文名（米游社百科 2024-2025 条目，按图标族/序号/含义核对）
WEAPON_NEW_85 = {
    "Star Dance": "星河舞曲",
    "Star Dance: Enlightenment": "星河舞曲 · 启明之章",
    "Life Harvester's Song": "撷生之谣",
    "Life Harvester's Path: Shared Destiny": "撷生之径：你我如一",
    "Dream Cutter": "裁梦者",
    "Dream Cutter: Polar Star": "裁梦 · 白夜星芒",
    "Infinite Intimidator": "不识时务",
    "Incredibly Infinite Intimidator": "不识时务 · 玉石俱摧",
    "Bloodied Casket": "血染赤匣",
    "Bloodied Casket: Tough Love": "血染赤匣 · 爱之切",
    "Anchor of the Voyage": "游航的定锚",
    "Anchor of the Voyage: Interstellar": "游航的定锚：星之旅",
    "Torch of Eons": "万古一炬",
    "Torch of Eons: Skyfire": "万古一炬 · 燎",
    "Blast Hammer: Blazing Red": "爆锤·灼红",
    "Red Star Thunderbolt": "赤星霹雳",
    "Red Star Thunderbolt: Breaking Dawn": "赤星霹雳·晓",
    "Rapid Rain": "急雨",
    "Electrifying Arc: Azure Sky": "电光飞弧·湛空",
    "Electrifying Arc": "电光飞弧",
    "Executioner": "处刑者",
    "Calm Baby": "冷静宝贝",
    "Ta-da! The Blow": "咻咻！一弦定音",
    "Regular Drive Core": "标准驱动核心",
    "The Value of Pi": "圆周率",
    "Rattlesnake": "响尾蛇",
    "Phantom Seafarer": "幻海猎手",
    "Banquet Rose": "夜宴蔷薇",
    "Banquet Rose: Faux Crown": "夜宴蔷薇·虚之冕",
    "Branched Ending": "极际两分",
    "Fair Judgment": "无失之裁",
    "Purge of Ten Faces": "十相祓濯",
    "Purge of Ten Faces: Axial Shift": "十相祓濯·还转天极",
    "Burn the Long Night": "长夜锋焰",
    "Burn the Long Night: Luminare": "长夜锋焰·灼光",
    "Vacation Notice": "假日通告",
    "Vacation Notice: Emergency Overtime": "假日通告·临时加班",
    "Waxing Moon": "月之恒",
    "Waxing Moon: Incipience": "月之恒·初",
    "Skyveil Feathers": "羽蔽诸天",
    "Skyveil Feathers: Purifying Wish": "羽蔽诸天·愿皆除灭",
    "Volatile Sparkler": "飞游星",
    "Volatile Sparkler: Floral Spectacle": "飞游星「天花乱坠」",
    "Flawless Benediction": "无瑕之眷",
    "Flawless Benediction: Legacy": "无瑕之眷·册礼",
    "Valorous Effulgence": "炽光无前",
    "Valorous Effulgence: New Voyage": "炽光无前·心启新程",
    "Fortuitous Red": "吉运绛天",
    "Fortuitous Red: Dreams Come True": "吉运绛天：梦遂愿",
    "Jadeite Sleeves": "翻翠袖",
    "Jadeite Sleeves: Windward": "翻翠袖·寻风",
}
# 武器：TextMap 缺英文名的行，按内部代号（图标族+序号）对应
WEAPON_CODE_NEW_85 = {
    "Weapon_DualCrossbow_E7": "劫烬归虹",
    "Weapon_DualCrossbow_E8": "劫烬归虹·笃行",
    "Weapon_RocketHammer_A4": "龙威燎天烈",
    "Weapon_RocketHammer_A5": "龙威燎天烈·究极！",
    "Weapon_Scythe_R24": "濯海之蕊",
    "Weapon_Scythe_R25": "濯海之蕊·相生",
    "Weapon_Bow_F12": "澄爱挚语",
    "Weapon_Bow_F13": "澄爱挚语·馨愿",
    "Weapon_Pistol_K29": "爱酱的注射器",
}
# 武器类型码（BAGPGPONONJ）-> 中文
WEAPON_TYPE_CN = {
    1: "双枪", 2: "太刀", 3: "重炮", 4: "大剑", 5: "十字架", 6: "拳套",
    7: "镰刀", 8: "骑枪", 9: "弓箭", 10: "环刃", 11: "梭镖",
    12: "驱动核心", 13: "火箭锤", 14: "速射弩", 15: "链刃", 16: "机关杖",
}

# 圣痕：TextMap 缺英文名的 5★ 套装，按内部代号 + 部位（baseType 1/2/3）对应
# 已用 wiki 技能百分比核对：S4GM 40%(雷)、S4GN 30%(火)、S4GO 30%(冰)、S4GP 10%(暴伤)
STIGMA_CODE_NEW_85 = {
    "S4GM": ["赫丽娅·飞行棋士", "赫丽娅·异世殊途", "赫丽娅·失序时空"],
    "S4GN": ["科拉莉·超级守护", "科拉莉·英雄征途", "科拉莉·恶龙传说"],
    "S4GO": ["爱莉希雅·悠然漫话", "爱莉希雅·翩然流光", "爱莉希雅·焕然愿景"],
    "S4GP": ["阿里斯托芬", "阿里斯托芬", "阿里斯托芬"],
}
# 圣痕：英文基础名（去 (T)/(M)/(B)）-> 中文基础名（米游社百科）
STIGMA_NEW_85 = {
    "Cecilia: Youth": "塞西莉亚·芳年",
    "Shigure Kira: Rehearsal": "时雨绮罗·排练",
    "Seele: Chant": "希儿·吟唱",
    "Seele: Herrscher of Rebirth": "希儿·死生之律者",
    "Misteln: Dressing": "米丝忒琳·试衣",
    "Sirin: Tailor-made": "西琳·成衣",
    "TeRiRi: Gift": "特丽丽·礼物",
    "Broboli: Demo": "布洛洛·演示",
    "Vollerei: Review": "芙乐艾·复习",
    "Bronya: Backup": "布洛妮娅·备份",
    "PROMARE: Flame": "普罗米亚·炽焰",
    "Himeko: Sweet Dreams": "姬子·酣梦",
    "Luna: Sweet Dreams": "月下·酣梦",
    "Kallen: Sweet Dreams": "卡莲·酣梦",
    "Pericles": "伯里克利",
    "Luna: Keeping Appointment": "月下·赴约",
    "Herrscher of Truth: Shopping": "真理之律者·购物",
    "Mei: Class Preparation": "芽衣·备课",
    "Griseo: Hiking": "格蕾修·登山",
    "Van Gogh": "梵高",
    "Kiana: Cramming": "琪亚娜·备考",
    "Von Neumann": "冯·诺伊曼",
    "Fu Hua: Ordinary Day": "符华·凡常时岁",
    "Tsiolkovsky": "齐奥尔科夫斯基",
    "Helia: Joy": "赫丽娅·嬉闹",
    "Senadina: Scenery": "希娜狄雅·漫赏",
    "Coralie: Piano": "科拉莉·静奏",
    "Herrscher of Sentience: Skateboard": "识之律者·滑板",
    "Senadina: Departure": "希娜狄雅·启程",
    "Songque: Fear Gathering": "松雀·嵬集",
    "Songque: Teatime": "松雀·品茗",
    "Thelema: The Banquet": "瑟莉姆·赴宴",
    "Litost: Night Watch": "利托斯特·守夜",
    '"Lantern": Clean-up': "「灯」·扫除",
    '"Lantern": Guardian': "「灯」·守护者",
    "Songque: Merriment": "松雀·乐游",
    "Herrscher of Finality: Shopping": "终焉之律者·购物",
    "Filmmaker: Maria": "编演光影·玛丽娅",
    "Storyteller: Que": "戏评人生·阿雀",
    "Celebrity: Songque": "凝相瞬华·松雀",
    "Theresa: Late for Work": "即将迟到·德丽莎",
    "Theresa: At Work": "正在工作·德丽莎",
    "Theresa: After Work": "下班之后·德丽莎",
    "Seele: At Leisure": "希儿·闲趣",
    "Vita: Evening Dress": "薇塔·晚礼",
    "Vita: Photography": "薇塔·写真",
    "Vita: Reunion": "薇塔·欢聚",
    "Lantern and Sparrow: Reunion": "灯雅雀跃·团圆",
    "Vita: Lone Planetfarer": "薇塔·孑遗千星",
    "Iskandar": "伊斯坎达尔",
    "Rendezvous with Mei": "芽衣·密会",
    "Sparkle: Thousand-Faced Maestro": "花火·诡戏千役",
    "Durandal: Soccer Legend": "幽兰黛尔·绿茵传奇",
    "Durandal: Rockstar-To-Be": "幽兰黛尔·嘹亮新星",
    "Durandal: Buddy Patrol": "幽兰黛尔·热心双雄",
    "Kiana: Surprise": "琪亚娜·惊喜",
    "Kiana: Sweet Dreams": "琪亚娜·甜梦",
    "Kiana: Sparkly Night": "琪亚娜·喜焰烁夜",
    "Kiana: Armful of Gifts": "琪亚娜·佳礼满怀",
    "Kiana: Shower of Fortune": "琪亚娜·乐运天降",
    "Solon": "梭伦",
    "Theresa: Solitary Joy": "德丽莎·独享",
    "Vita: Shining": "薇塔·闪耀",
    "Li Sushang: Peregrine Sword": "李素裳·一客逍游",
    "Helia: Short Break": "赫丽娅·小憩",
}

# 材料：剩余 8.5 行（英文名 -> 中文名；按官方材料清单/7.0 命名惯例）
MATERIAL_NEW_85 = {
    "Carnival Battlesuit Supply Card": "庆典角色补给卡",
    "Carnival Equipment Supply Card": "庆典装备补给卡",
    "Ascension Supply Card": "跃升补给卡",
    "Weapon Direct Level-Up Coupon": "武器直升券",
    "Prism Stigma Direct Level-Up Coupon": "棱镜圣痕直升券",
    "Source Prism": "根源棱镜",
    "Blast Hammer: Blazing Red Modification Box": "爆锤·灼红改造箱",
    "Blast Hammer: Blazing Red Modification Part": "爆锤·灼红改造零件",
    "Electrifying Arc Modification Box": "电光飞弧改造箱",
    "Electrifying Arc Modification Part": "电光飞弧改造零件",
    "Elysia Figure Giftbox": "爱莉希雅手办礼盒",
    "Mei's New Year Blessings": "芽衣的新年祝福",
    "Senadina's New Year Blessings": "希娜狄雅的新年祝福",
    "Vita's New Year Blessings": "薇塔的新年祝福",
    "Bianka's New Year Blessings": "比安卡的新年祝福",
    "Thelema's New Year Blessings": "瑟莉姆的新年祝福",
    "Songque's New Year Blessings": "松雀的新年祝福",
    "Shigure Kira's New Year Blessings": "时雨绮罗的新年祝福",
    "Coralie's New Year Blessings": "科拉莉的新年祝福",
    "Helia's New Year Blessings": "赫丽娅的新年祝福",
    "PROMETHEUS's New Year Blessings": "普罗米修斯的新年祝福",
    "Misteln's New Year Blessings": "米丝忒琳的新年祝福",
    "Griseo's New Year Blessings": "格蕾修的新年祝福",
    "10x Carnival Battlesuit Supply Card": "庆典角色补给卡×10",
    "CNY Red Envelope": "新春红包",
    "Summer Splash Outfit Preorder Coupon": "夏日狂欢服装预购券",
    "Art Collection Vol.2: The Moon's Origin and Finality": "画集Vol.2：月之始源与终焉",
}
# Rank-Up Stamp：战斗服英文名 -> 中文名（7.0 命名惯例：<中文名>·晋升印章）
STAMP_CN = {
    "Sixth Serenade": "第六夜想曲",
    "Herrscher of Rebirth": "死生之律者",
    "Miracle ☆ Magical Girl": "奇迹☆魔法少女",
    "Lunar Vow: Crimson Love": "月下誓约·予爱以心",
    "Fenghuang of Vicissitude": "浮生·渡尘之羽",
    "Deepspace Anchor: First Light": "深空定锚·曙光",
    "Mad Pleasure: Shadowbringer": "享乐狂宴·邀影",
    "Lone Destruction: Shadowchaser": "破弃孤光·逐影",
    "Jovial Deception: Shadowdimmer": "瞒天乐游·曙影",
    "Schicksal's Imperative": "天命难逃",
    "Lone Planetfarer": "孑遗千星",
    "Thousand-Faced Maestro: Cameo!": "诡戏千役「友情出演！」",
    "Reign Solaris": "天光驰彻",
    "Ba-Dum! Fiery Wishing Star": "咚！炽愿吉星",
    "Peregrine Sword": "一客逍游",
    "Black Nucleus": "异度黑核侵蚀",
    "Violet Executer": "处刑装·紫苑",
    "Goushinnso Memento": "御神装·勿忘",
    "Blood Rose": "血色玫瑰",
    "Dimension Breaker": "次元边界突破",
    "Lightning Empress": "雷电女王的鬼铠",
}

SLOT_CN = {1: "上", 2: "中", 3: "下"}
SLOT_SUF = {"T": "（上）", "M": "（中）", "B": "（下）"}
SLOT_TAIL = re.compile(r"\s*\((T|M|B)\)\s*$")
CODE_TAIL = re.compile(r"(?:_\d+)+$")
FIREWORKS = "YEARLUCK2019"

# ---------------------------------------------------------------- 基础工具
def load_json(name):
    with io.open(os.path.join(RES, "ExcelOutput", name), "r", encoding="utf-8") as f:
        return json.load(f)

def hx(o):
    if isinstance(o, dict):
        if "Hash" in o:
            return o["Hash"]
        if "hash" in o:
            return o["hash"]
    return None

def strip_code(path):
    if not isinstance(path, str) or not path:
        return ""
    tail = path.replace("\\", "/").split("/")[-1]
    return CODE_TAIL.sub("", tail)

def ok_cn(s):
    return bool(s) and not s.startswith("[未收录]") and s.strip() not in ("", "/")

def write_sheet(ws, header, rows, widths):
    ws.append(header)
    fill = PatternFill("solid", fgColor="1F4E79")
    font = Font(color="FFFFFF", bold=True, size=11)
    for c in range(1, len(header) + 1):
        cell = ws.cell(row=1, column=c)
        cell.fill = fill
        cell.font = font
        cell.alignment = Alignment(horizontal="center", vertical="center")
    for r in rows:
        ws.append(r)
    for i, w in enumerate(widths, start=1):
        ws.column_dimensions[get_column_letter(i)].width = w
    ws.freeze_panes = "A2"
    ws.auto_filter.ref = "A1:%s%d" % (get_column_letter(len(header)), len(rows) + 1)

# ---------------------------------------------------------------- 7.0 产物索引
def load_70():
    rows = list(csv.DictReader(io.open(CSV70, encoding="utf-8-sig")))
    by_id = defaultdict(dict)
    by_code = defaultdict(lambda: defaultdict(list))
    for r in rows:
        by_id[r["类别"]][r["id"]] = r
        if ok_cn(r["中文名"]) and r["内部代号"]:
            by_code[r["类别"]][r["内部代号"]].append(r)
    return by_id, by_code

def main():
    textmap = {r["value"]["hash"]: r["text"] for r in
               json.load(io.open(os.path.join(RES, "TextMap", "TextMapEN.json"), "r", encoding="utf-8"))}
    csv70, code70 = load_70()

    stats = {}

    # ============================================================ 角色
    avatars = sorted(load_json("AvatarData.json"), key=lambda x: x["avatarID"])
    a_rows, a_total = [], []
    a_miss = 0
    for r in avatars:
        aid = r["avatarID"]
        en = (textmap.get(hx(r.get("fullName"))) or "").strip()
        cn = AVATAR_CN.get(aid) or AVATAR_NEW_85.get(aid)
        if not cn:
            c70 = csv70["角色"].get(str(aid), {}).get("中文名")
            if ok_cn(c70):
                cn = c70
        if not cn:
            a_miss += 1
            cn = "[未收录] %s" % (r.get("avatarRegistryKey") or aid)
        rank = {1: "B", 2: "A", 3: "S"}.get(r.get("unlockStar"), "")
        a_rows.append([aid, cn, en, rank, r.get("roleID"), r.get("classID"),
                       r.get("avatarRegistryKey") or ""])
        a_total.append(["角色", aid, cn, en, rank, "role%s" % r.get("roleID"),
                        r.get("avatarRegistryKey") or "", ""])
    stats["角色"] = (len(avatars), a_miss)

    # ============================================================ 武器
    weapons = sorted(load_json("WeaponData.json"), key=lambda x: x["ID"])
    w_rows, w_total = [], []
    w_miss = 0
    for r in weapons:
        wid = r["ID"]
        en = (textmap.get(hx(r.get("displayTitle"))) or "").strip()
        icon = r.get("FHKEEJKGCLF") or ""
        code = strip_code(icon)
        cn = cn_names.WEAPON_CN.get(en) or WEAPON_NEW_85.get(en)
        if not cn:
            c70 = csv70["武器"].get(str(wid), {}).get("中文名")
            if ok_cn(c70):
                cn = c70
        if not cn and code:
            cn = WEAPON_CODE_NEW_85.get(code)
        if not cn:
            for h in code70["武器"].get(code, []):
                if ok_cn(h["中文名"]):
                    cn = h["中文名"]
                    break
        if not cn:
            w_miss += 1
            cn = "[未收录] %s" % (code or wid)
        btype = r.get("BAGPGPONONJ")
        tname = WEAPON_TYPE_CN.get(btype, "类型%s" % btype)
        star = r.get("maxRarity")
        w_rows.append([wid, cn, en, star, tname, code, icon, r.get("KDECDCDKABK") or ""])
        w_total.append(["武器", wid, cn, en, star, tname, code, icon])
    stats["武器"] = (len(weapons), w_miss)

    # ============================================================ 圣痕
    stigs = sorted(load_json("StigmataData.json"), key=lambda x: x["ID"])
    s_rows, s_total = [], []
    s_miss = 0
    for r in stigs:
        sid = r["ID"]
        en_full = (textmap.get(hx(r.get("displayTitle"))) or "").strip()
        m = SLOT_TAIL.search(en_full)
        base = SLOT_TAIL.sub("", en_full).strip()
        icon = r.get("iconPath") or ""
        code = strip_code(icon)
        slot = SLOT_CN.get(r.get("baseType"), "")
        if m:
            slot = {"T": "上", "M": "中", "B": "下"}[m.group(1)]
        cn = None
        if base and base in cn_names.STIGMA_CN:
            cn = cn_names.STIGMA_CN[base] + ("（%s）" % slot if slot else "")
        elif base and base in STIGMA_NEW_85:
            cn = STIGMA_NEW_85[base] + ("（%s）" % slot if slot else "")
        if not cn and code in STIGMA_CODE_NEW_85:
            idx = {"上": 0, "中": 1, "下": 2}.get(slot, 0)
            cn = STIGMA_CODE_NEW_85[code][idx] + ("（%s）" % slot if slot else "")
        if not cn:
            c70 = csv70["圣痕"].get(str(sid), {}).get("中文名")
            if ok_cn(c70):
                cn = c70
        if not cn and code:
            for h in code70["圣痕"].get(code, []):
                if ok_cn(h["中文名"]):
                    cn = h["中文名"]
                    break
        if not cn:
            s_miss += 1
            cn = "[未收录] %s%s" % (code or sid, ("（%s）" % slot) if slot else "")
        s_rows.append([sid, cn, en_full, r.get("maxRarity"), slot or "",
                       r.get("baseType"), code, icon])
        s_total.append(["圣痕", sid, cn, en_full, r.get("maxRarity"), slot or "", code, icon])
    stats["圣痕"] = (len(stigs), s_miss)

    # ============================================================ 材料
    mats = sorted(load_json("MaterialData.json"), key=lambda x: x["ID"])
    m_rows, m_total = [], []
    m_miss = 0
    m_cur = 0
    for r in mats:
        mid = r["ID"]
        en = (textmap.get(hx(r.get("BaseType"))) or "").strip()
        itype = r.get("HNONCEEBAJG") or ""
        icon = r.get("displayDescription") or ""
        if isinstance(icon, dict):
            icon = ""
        code = strip_code(icon)
        star = r.get("HJFPMPMOMFG")
        cn = None
        if itype == "currency":
            m_cur += 1
        elif en:
            try:
                cn = mat_names.material_cn(en, itype)
            except Exception:
                cn = None
        if not cn:
            c70 = csv70["材料"].get(str(mid), {}).get("中文名")
            if ok_cn(c70):
                cn = c70
        if not cn and en:
            cn = MATERIAL_NEW_85.get(en)
        if not cn and en.endswith(" Rank-Up Stamp"):
            b = en[:-len(" Rank-Up Stamp")]
            if b in STAMP_CN:
                cn = STAMP_CN[b] + "·晋升印章"
        if not cn and en.startswith("Firework ["):
            cn = "烟花[%s]" % en[len("Firework ["):-1]
        if not cn:
            m_miss += 1
            cn = "[未收录] %s" % (code if code else "")
            cn = cn.strip()
        m_rows.append([mid, cn, en, star, itype, code, icon])
        m_total.append(["材料", mid, cn, en, star, itype, code, icon])
    stats["材料"] = (len(mats), m_miss)
    stats["材料_currency"] = m_cur

    # ============================================================ 写出 xlsx
    total_rows = w_total + s_total + m_total + a_total
    wb = Workbook()
    ws = wb.active
    ws.title = "总表"
    write_sheet(ws, ["类别", "id", "中文名", "英文名", "星级/阶级", "类型/部位", "内部代号", "iconPath"],
                total_rows, [8, 10, 44, 44, 10, 16, 26, 48])

    ws2 = wb.create_sheet("武器")
    write_sheet(ws2, ["id", "中文名", "英文名", "星级", "武器类型", "内部代号", "iconPath", "模型路径"],
                w_rows, [8, 40, 40, 6, 12, 26, 46, 44])

    ws3 = wb.create_sheet("圣痕")
    write_sheet(ws3, ["id", "中文名", "英文名", "星级", "部位", "baseType", "内部代号", "iconPath"],
                s_rows, [8, 40, 40, 6, 6, 8, 14, 40])

    ws4 = wb.create_sheet("材料")
    write_sheet(ws4, ["id", "中文名", "英文名", "星级", "ItemType", "内部代号", "iconPath"],
                m_rows, [10, 40, 44, 6, 18, 24, 44])

    ws5 = wb.create_sheet("角色")
    write_sheet(ws5, ["id", "中文名", "英文名", "阶级", "roleID", "classID", "avatarRegistryKey"],
                a_rows, [8, 30, 44, 6, 8, 8, 32])

    ws6 = wb.create_sheet("说明")
    notes = [
        ["项目", "内容"],
        ["数据源", "app\\server\\Resources\\ExcelOutput\\（8.5 服务端表）+ app\\server\\Resources\\TextMap\\TextMapEN.json（485,729 条，明文 hash->英文）"],
        ["中文名来源", "① 7.0 cn_names.py / mat_names.py / AVATAR_CN 字典；② 7.0《装备物品ID表.csv》按 id / 内部代号回填；③ 米游社百科（baike.mihoyo.com/bh3/wiki）图鉴清单补 8.0-8.5 新条目；④ 仍未收录标 [未收录] 内部代号"],
        ["总表", "共 %d 行 = 武器 %d + 圣痕 %d + 材料 %d + 角色 %d" % (
            len(total_rows), len(w_rows), len(s_rows), len(m_rows), len(a_rows))],
        ["武器", "id=ID，星级=maxRarity，武器类型取混淆字段 BAGPGPONONJ（1双枪 2太刀 3重炮 4大剑 5十字架 6拳套 7镰刀 8骑枪 9弓箭 10环刃 11梭镖 12驱动核心 13火箭锤 14速射弩 15链刃 16机关杖）；内部代号/iconPath 取 FHKEEJKGCLF；[未收录] %d 行" % w_miss],
        ["圣痕", "id=ID，星级=maxRarity，部位由 baseType(1上/2中/3下) 与英文名 (T)/(M)/(B) 还原；[未收录] %d 行（含 8.5 新增无文本的 S4GM/S4GN/S4GO/S4GP/S3FI/S3FJ/S3FK/S3FL 等）" % s_miss],
        ["材料", "id=ID，名称取 BaseType 的 hash（8.5 该表字段错位：displayTitle 是描述、displayDescription 是 MaterialIcons、iconPath 是 MaterialFigures）；星级取 HJFPMPMOMFG；ItemType 取 HNONCEEBAJG；共 %d 行（其中 currency %d 行，多为 [未收录]）；[未收录] %d 行" % (len(m_rows), m_cur, m_miss)],
        ["角色", "id=avatarID，阶级 unlockStar（1=B 2=A 3=S），名字取 fullName hash；[未收录] %d 行" % a_miss],
        ["8.5 表结构坑", "① MaterialData 字段名与值错位（见上）；② WeaponData 无明文 baseType，在 BAGPGPONONJ；③ 8.5 表混有 11 位大写随机字段名（上游混淆），核心字段仍为明文；④ TextMapEN.json 为英文单语，且早于配置表，8.5 新增条目缺 hash 文本"],
        ["CSV", "doc\\装备物品ID表_8.5.csv 为总表（UTF-8 BOM）"],
    ]
    for row in notes:
        ws6.append(row)
    for c in (1, 2):
        cell = ws6.cell(row=1, column=c)
        cell.fill = PatternFill("solid", fgColor="1F4E79")
        cell.font = Font(color="FFFFFF", bold=True, size=11)
    ws6.column_dimensions["A"].width = 14
    ws6.column_dimensions["B"].width = 120
    for rr in range(2, ws6.max_row + 1):
        ws6.cell(row=rr, column=2).alignment = Alignment(wrap_text=True, vertical="top")
    wb.save(OUT_XLSX)

    with io.open(OUT_CSV, "w", encoding="utf-8-sig", newline="") as f:
        w = csv.writer(f)
        w.writerow(["类别", "id", "中文名", "英文名", "星级/阶级", "类型/部位", "内部代号", "iconPath"])
        for row in total_rows:
            w.writerow(row)

    print("已生成 %s（总表 %d 行）" % (OUT_XLSX, len(total_rows)))
    for k in ["武器", "圣痕", "材料", "角色"]:
        print("  %s %d 行，未收录 %d" % (k, stats[k][0], stats[k][1]))
    print("  材料 currency %d 行" % stats["材料_currency"])
    print("CSV -> %s" % OUT_CSV)

if __name__ == "__main__":
    main()
