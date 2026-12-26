using KianaBH.Data;
using KianaBH.Database.Inventory;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Game.Inventory;

/// <summary>
/// 圣痕词缀（Rune）重铸/选择/提升规则，对齐 7.0apk server70 block6_70.py 的实测口径：
/// - 词缀池只用 30xxx/40xxx/50xxx 的「基础ID + 等级(1..3)」新词缀（含 8.5 新增 30230 星尘/SD 属性），不再从全表（含 10xxx~24xxx 旧词缀）随机；
/// - 普通重构：1~3 星随机、强度 10~100；
/// - 定向模具（consume 材料 8305.. 或 special_id 1..16）：固定双词缀 / 浮动双攻 / 攻·辅重构池 / SP减耗；
/// - 双槽（slot 1/2）锁一条（Lock/LockRuneIndex）时保留锁定槽，其余槽随机；
/// - 十连（TimesType=10）返回 10 组待选（unique_id=1..10），单抽 1 组（unique_id=角色圣痕 uniqueId）。
/// </summary>
public static class StigmataAffixService
{
    public const int MaxSlot = 2;
    private static readonly Logger Log = new("Affix");

    // 7.0apk 实机探测校验通过的词缀基础 ID 表（基础ID + tier(1/2/3) 即 AffixList.affixID）
    private static readonly int[] AffixBases =
    [
        30010, 30020, 30030, 30040, 30050, 30060, 30070, 30080, 30090, 30100,
        30110, 30120, 30130, 30140, 30150, 30160, 30170, 30180, 30190, 30200,
        30210, 30220, 30230, 40010, 40020, 40030, 40040, 50010, 50020, 50030, 50040
    ];

    private readonly record struct FixedRune(int RuneId, int Strength);

    // 固定双词缀模具
    private static readonly Dictionary<uint, FixedRune[]> FixedMolds = new()
    {
        [8305] = [new(30063, 100), new(30063, 100)],   // 生物专攻 双 23 攻
        [8306] = [new(30083, 100), new(30083, 100)],   // 异能专攻 双 23 攻
        [8307] = [new(30073, 100), new(30073, 100)],   // 机械专攻 双 23 攻
        [8308] = [new(30193, 100), new(30193, 100)],   // 量子专攻 双 23 攻
        [8311] = [new(30213, 100), new(30213, 100)],   // 虚数专攻 双 23 攻
        [8312] = [new(50033, 100), new(50043, 100)],   // 能量专攻 0.50回能 + 3.20%减耗
        [8313] = [new(30233, 100), new(30233, 100)],   // 星尘专攻 双 23 攻（8.5 新增 SD 属性）
        [121050] = [new(50032, 100), new(50042, 100)], // 能量模具 0.40回能 + 2.70%减耗
    };

    // 浮动双攻模具（3星、0%~57% => 约 15~20 攻）
    private static readonly Dictionary<uint, int> FloatAtkMolds = new()
    {
        [121013] = 30060, // 生物攻击
        [121014] = 30080, // 异能攻击
        [121015] = 30070, // 机械攻击
        [121016] = 30190, // 量子攻击
        [121048] = 30210, // 虚数攻击
        [121052] = 30230, // 星尘攻击（SD，8.5 新增）
    };

    // 通用大类随机模具（必定双三星词缀）
    private static readonly int[] AtkCategoryPool =
    [
        30020, 30030, 30040, 30050, 30060, 30070, 30080, 30090, 30100, 30110,
        30120, 30130, 30140, 30150, 30190, 30200, 30210, 30220, 30230
    ];

    private static readonly int[] SupCategoryPool =
    [
        30010, 40010, 40020, 40030, 40040, 50010, 50020, 50030, 50040
    ];

    private static readonly Dictionary<uint, int[]> CategoryMolds = new()
    {
        [8601] = AtkCategoryPool,       // 重构模具·攻
        [8602] = SupCategoryPool,       // 重构模具·辅助
        [121051] = [50040],             // SP减耗模具
    };

    // 客户端 special_id -> 模具材料 id
    private static readonly Dictionary<uint, uint> SpecialIdToMold = new()
    {
        [1] = 8601, [2] = 8602, [3] = 8601, [4] = 8305, [5] = 8306, [6] = 8307,
        [7] = 8308, [8] = 121013, [9] = 121014, [10] = 121015, [11] = 121016,
        [12] = 8311, [13] = 121048, [14] = 8312, [15] = 121050, [16] = 8312
    };

    private static bool IsKnownMold(uint id)
        => FixedMolds.ContainsKey(id) || FloatAtkMolds.ContainsKey(id) || CategoryMolds.ContainsKey(id);

    private static uint ResolveMoldId(RefineStigmataRuneReq req, StigmataRefineType type)
    {
        var consume = req.ConsumeItemList;
        if (consume != null)
        {
            foreach (var item in consume.ItemList)
            {
                var mid = item.IdOrUniqueId;
                if (IsKnownMold(mid)) return mid;
            }
        }

        var sid = req.SpecialId;
        if (SpecialIdToMold.TryGetValue(sid, out var mapped)) return mapped;
        if (IsKnownMold(sid)) return sid;
        return (type == StigmataRefineType.StigmataRefineSpecial || sid > 0) ? 8601u : 0u;
    }

    private static Rune CopyRune(Rune r) => new() { RuneId = r.RuneId, Strength = r.Strength };

    private static Rune RollRandomRune(int[]? pool = null, bool forceTier3 = false, int pctMin = 10, int pctMax = 100)
    {
        var bases = pool ?? AffixBases;
        int tier = forceTier3 ? 3 : Random.Shared.Next(1, 4);
        int pct = Random.Shared.Next(pctMin, pctMax + 1);

        int start = bases.Length > 0 ? Random.Shared.Next(bases.Length) : 0;
        for (int i = 0; i < bases.Length; i++)
        {
            int runeId = bases[(start + i) % bases.Length] + tier;
            if (GameData.AffixListData.Count == 0 || GameData.AffixListData.ContainsKey(runeId))
                return new Rune { RuneId = runeId, Strength = pct };
        }

        // 兜底：从 8.5 AffixList 新词缀（>=30000）中任取一条合法 ID
        var keys = GameData.AffixListData.Keys.Where(k => k >= 30000).ToArray();
        int fallbackId = keys.Length > 0 ? keys[Random.Shared.Next(keys.Length)] : 30013;
        return new Rune { RuneId = fallbackId, Strength = pct };
    }

    private static Rune RollMoldRune(uint moldId, int slotIndex)
    {
        if (FixedMolds.TryGetValue(moldId, out var fixedRunes))
        {
            var pick = fixedRunes[Math.Min(slotIndex, fixedRunes.Length - 1)];
            return new Rune { RuneId = pick.RuneId, Strength = pick.Strength };
        }

        if (FloatAtkMolds.TryGetValue(moldId, out var baseAtk))
            return RollRandomRune([baseAtk], forceTier3: true, pctMin: 0, pctMax: 57);

        if (CategoryMolds.TryGetValue(moldId, out var pool))
            return RollRandomRune(pool, forceTier3: true, pctMin: 10, pctMax: 100);

        return RollRandomRune();
    }

    private static Rune RollAnyRune(uint moldId, int slotIndex)
        => moldId != 0 && IsKnownMold(moldId) ? RollMoldRune(moldId, slotIndex) : RollRandomRune();

    /// <summary>
    /// 重铸：把结果写入 item.WaitSelectRuneLists / WaitSelectRuneGroupLists（待客户端 Select 确认）。
    /// 不扣材料（与 7.0apk 参考一致，当前 8.5 沙箱材料为 9999 锁定）。
    /// </summary>
    public static RefineStigmataRuneRsp.Types.Retcode Refine(ItemData item, RefineStigmataRuneReq req)
    {
        var type = req.Type;
        int times = req.TimesType == StigmataRefineTimesType.StigmataRefineTimesTen ? 10 : 1;
        if (req.TimesType is not (StigmataRefineTimesType.None
            or StigmataRefineTimesType.StigmataRefineTimesOne
            or StigmataRefineTimesType.StigmataRefineTimesTen))
            return RefineStigmataRuneRsp.Types.Retcode.Fail;

        if (times == 10 && type is not (StigmataRefineType.StigmataRefineNormal or StigmataRefineType.StigmataRefineLock))
            return RefineStigmataRuneRsp.Types.Retcode.Fail;

        int oldSlots = item.SlotNum;
        if (oldSlots < 0 || oldSlots > MaxSlot) return RefineStigmataRuneRsp.Types.Retcode.Fail;

        int slots = oldSlots;
        switch (type)
        {
            case StigmataRefineType.StigmataRefineNormal:
                if (oldSlots == 0) return RefineStigmataRuneRsp.Types.Retcode.StigmataNotIdentify;
                break;
            case StigmataRefineType.StigmataRefineAddSlot:
                if (oldSlots >= MaxSlot) return RefineStigmataRuneRsp.Types.Retcode.Fail;
                if (oldSlots == 1 && item.RuneLists.Count != 1)
                    return RefineStigmataRuneRsp.Types.Retcode.StigmataNotIdentify;
                slots = oldSlots + 1;
                break;
            case StigmataRefineType.StigmataRefineSpecial:
                // 定向模具材料说明为「4星、已开2个词缀槽」的圣痕
                if (oldSlots != MaxSlot) return RefineStigmataRuneRsp.Types.Retcode.SlotLack;
                break;
            case StigmataRefineType.StigmataRefineLock:
                if (oldSlots != MaxSlot || item.RuneLists.Count != MaxSlot)
                    return RefineStigmataRuneRsp.Types.Retcode.SlotLack;
                if (req.LockRuneIndex > 1) return RefineStigmataRuneRsp.Types.Retcode.LockIndexError;
                break;
            default:
                return RefineStigmataRuneRsp.Types.Retcode.Fail;
        }

        if (times == 10 && slots != MaxSlot) return RefineStigmataRuneRsp.Types.Retcode.SlotLack;

        // 锁定槽：Lock 类型缺省 lock_rune_index=0（proto3 省默认值）；其余类型 0xFFFFFFFF 表示不锁
        int lockIdx = -1;
        if (type == StigmataRefineType.StigmataRefineLock)
            lockIdx = (int)req.LockRuneIndex;
        else if (req.LockRuneIndex != uint.MaxValue && req.LockRuneIndex < (uint)slots)
            lockIdx = (int)req.LockRuneIndex;

        if (lockIdx >= 0 && item.RuneLists.Count <= lockIdx)
            return RefineStigmataRuneRsp.Types.Retcode.LockIndexError;

        uint moldId = ResolveMoldId(req, type);

        // 单槽圣痕普通重构累计 10 次顶满后开第 2 槽
        uint refineValue = (uint)item.RefineValue;
        int rollingSlots = slots;
        if (type == StigmataRefineType.StigmataRefineNormal && oldSlots == 1)
        {
            refineValue = Math.Min(10u, refineValue + 1);
            if (refineValue >= 10) rollingSlots = MaxSlot;
        }

        var groups = new List<RuneGroup>();
        for (int g = 0; g < times; g++)
        {
            var runes = new List<Rune>();
            for (int slot = 0; slot < rollingSlots; slot++)
            {
                Rune rune;
                if (lockIdx == slot)
                    rune = CopyRune(item.RuneLists[slot]);
                else if (type == StigmataRefineType.StigmataRefineAddSlot && oldSlots == 1 && slot == 0)
                    rune = CopyRune(item.RuneLists[0]); // 1→2 扩槽保留原第 1 条
                else
                    rune = RollAnyRune(moldId, slot);
                runes.Add(rune);
            }

            uint groupId = times == 10 ? (uint)(g + 1) : req.UniqueId;
            groups.Add(new RuneGroup
            {
                UniqueId = (int)groupId,
                RuneLists = runes
            });
        }

        item.SlotNum = rollingSlots;
        item.RefineValue = (int)refineValue;
        item.WaitSelectRuneLists = groups[0].RuneLists.Select(CopyRune).ToList();
        item.WaitSelectRuneGroupLists = groups;

        Log.Info($"[Affix] 193 Refine uid={item.UniqueId} type={type} times={times} slots={oldSlots}->{rollingSlots} special={req.SpecialId} lock={lockIdx} mold={moldId} groups={groups.Count} first=[{string.Join(",", groups[0].RuneLists.Select(r => $"{r.RuneId}@{r.Strength}"))}] progress={refineValue}");
        return RefineStigmataRuneRsp.Types.Retcode.Succ;
    }

    /// <summary>
    /// 选择（isSelect=true 应用候选，false 放弃候选保留旧词缀）。
    /// 兼容 select_unique_id 缺省(0)：回退用圣痕 uniqueId 匹配，再回退第一组。
    /// </summary>
    public static bool ApplySelection(ItemData item, bool isSelect, uint selectUniqueId, uint stigmataUniqueId)
    {
        if (!isSelect)
        {
            item.WaitSelectRuneLists.Clear();
            item.WaitSelectRuneGroupLists.Clear();
            return true;
        }

        if (item.WaitSelectRuneGroupLists.Count > 0)
        {
            int target = (int)(selectUniqueId != 0 ? selectUniqueId : stigmataUniqueId);
            var picked = item.WaitSelectRuneGroupLists.Find(x => x.UniqueId == target)
                         ?? item.WaitSelectRuneGroupLists.Find(x => x.UniqueId == (int)stigmataUniqueId)
                         ?? item.WaitSelectRuneGroupLists[0];
            item.RuneLists = picked.RuneLists.Select(CopyRune).ToList();
            item.WaitSelectRuneLists.Clear();
            item.WaitSelectRuneGroupLists.Clear();
            Log.Info($"[Affix] 195 Select uid={item.UniqueId} isSelect=true sel={selectUniqueId} group={picked.UniqueId} runes=[{string.Join(",", item.RuneLists.Select(r => $"{r.RuneId}@{r.Strength}"))}]");
            return true;
        }

        if (item.WaitSelectRuneLists.Count > 0)
        {
            item.RuneLists = item.WaitSelectRuneLists.Select(CopyRune).ToList();
            item.WaitSelectRuneLists.Clear();
            return true;
        }

        return false;
    }

    /// <summary>
    /// 词缀提升：每条词缀强度 +15（封顶 100），对齐 7.0apk PromoteStigmataRune 口径。
    /// </summary>
    public static PromoteStigmataRuneRsp.Types.Retcode Promote(ItemData item)
    {
        if (item.RuneLists == null || item.RuneLists.Count == 0)
            return PromoteStigmataRuneRsp.Types.Retcode.Fail;

        item.RuneLists = item.RuneLists
            .Select(r => new Rune { RuneId = r.RuneId, Strength = Math.Min(100, r.Strength + 15) })
            .ToList();
        item.SlotNum = Math.Max(item.SlotNum, item.RuneLists.Count);
        item.WaitSelectRuneLists.Clear();
        item.WaitSelectRuneGroupLists.Clear();
        Log.Info($"[Affix] 332 Promote uid={item.UniqueId} runes=[{string.Join(",", item.RuneLists.Select(r => $"{r.RuneId}@{r.Strength}"))}]");
        return PromoteStigmataRuneRsp.Types.Retcode.Succ;
    }
}
