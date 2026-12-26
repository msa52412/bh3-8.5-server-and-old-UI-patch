using KianaBH.Proto;
using KianaBH.Util;
using Newtonsoft.Json;
using SqlSugar;

namespace KianaBH.Database.Player;

/// <summary>
/// 神之键（GrandKey）存档：表 GrandKeySettings（按 Uid 存 JSON 列表）。
/// 参考 7.0 服务端 Common.Database.GrandKeys（列表里存在的 id 才算已解锁）。
/// </summary>
[SugarTable("GrandKeySettings")]
public class GrandKeySettingsData : BaseDatabaseDataHelper
{
    [SugarColumn(IsJson = true)] public List<GrandKeyState> Keys { get; set; } = [];
}

public class GrandKeyState
{
    public uint Id { get; set; }
    public uint Level { get; set; }
    public uint BreachLevel { get; set; }
    public uint UnlockLevel { get; set; }
    public uint ActivateLevel { get; set; }
    public uint EndTime { get; set; }
    public uint ScoinNum { get; set; }
    public uint SkillId { get; set; }
    public uint SkillLastTime { get; set; }
}

/// <summary>
/// 神之键（GrandKey）业务 —— 参考 7.0 GrandKeyService / GrandKeyTuning / GrandKeyReqHandler 等。
///
/// 关键事实（7.0 反编译 + 实测）：
///   * GetGrandKeyRsp.key_list 里出现的 id 才算已解锁（客户端按 id 合并）；
///   * "同步/超限" = GrandKeyBreachReq(757) → GrandKeyBreachRsp(758)，但客户端对 758 的处理是空函数，
///     界面刷新靠随后再推一份完整 GetGrandKeyRsp（Notify 656）；
///   * 等级显示看 Level(tag 5)，"开启"状态看 EndTime(tag 2)；技能必须是真实 SkillId
///     （20101..20110 / 20211.. 等，见 GrandKeyBuff.json），否则技能列表为空；
///   * 同步技能随超限档位解锁（20212 需 breach>=2、20602 需 breach>=1 …）。
///
/// 8.5 配置沿用 7.0 的 GrandKey.json（8 把：201..208；9.2 已到 209，8.5 新增武器映射
/// 可写进 Config/Data/grandkey.json 的 extra_weapons，不用重编译）。
/// </summary>
public static class GrandKeyService
{
    private sealed record KeyDef(uint Id, uint MaxLevel, uint MaxBreach, uint[] Weapons, uint[] NormalSkills, (uint Skill, uint Breach)[] SyncSkills);

    // 7.0 GrandKey.json：maxGrandKeyLv / breachIconList 长度-1 / mainWeaponIdList+SubWeaponmainIDlist
    private static readonly KeyDef[] Defs =
    [
        new(201, 10, 0, [10158], [20101, 20102, 20103, 20104, 20105, 20106, 20107, 20108, 20109, 20110], []),
        new(202, 10, 2, [10163, 10207, 10199, 24014], [20201, 20202, 20203, 20204, 20205, 20206, 20207, 20208, 20209, 20210], [(20211, 1), (20212, 2)]),
        new(203, 10, 1, [20000, 10169], [20301, 20302, 20303, 20304, 20305, 20306, 20307, 20308, 20309, 20310], [(20311, 1)]),
        new(204, 1, 2, [10180, 10222, 10267, 24043], [20401], [(20402, 1), (20403, 2)]),
        new(205, 10, 1, [10211, 10212, 24020], [20501, 20502, 20503, 20504, 20505, 20506, 20507, 20508, 20509, 20510], [(20511, 1)]),
        // 8.5 的 206 在客户端表里有 3 条技能行（20601 属性 / 20602 意识同步1 / 20603 意识同步2），
        // 9.2 raw 的 206 breachIconList 长度 3 → 超限上限 2（7.0 是 2 → 1，已过时）。
        new(206, 1, 2, [10234, 10235, 10284, 24023, 24058], [20601], [(20602, 1), (20603, 2)]),
        new(207, 1, 1, [10247, 10248, 24027], [20701], [(20702, 1)]),
        new(208, 1, 0, [10261, 24038], [20801], []),
        // 209 = 8.5 新增的「星之键」（9.2 raw：maxLv 1、pos 14、breachIconList 长度 7 → 超限上限 6、
        // 7 组主/副武器形态）。客户端本地表有 9 条技能行（20901..20906 + 21001..21003，来自
        // GetActiveSkillList(209)/get_* 实测，均为 Astral Ring Sync 1/2/3，attack +10/+5/+5），
        // 服务端 507 之前完全没下发 209 → 主界面判未解锁。
        new(209, 1, 6,
            [24083, 24095, 24103, 24112, 24115, 24118, 24125, 24084, 24090, 24104, 24113, 24116, 24119, 24126],
            [],
            [(20903, 0), (20902, 0), (20901, 0), (20906, 0), (20905, 0), (20904, 0), (21003, 0), (21002, 0), (21001, 0)]),
    ];

    private static readonly KeyDef[] DefMap = Defs;

    private static readonly object Gate = new();
    private static string _cfgKey = "";
    private static Tuning _tuning = new();

    private sealed class Tuning
    {
        [JsonProperty("unlock_all")] public bool UnlockAll { get; set; } = true;
        [JsonProperty("unlock_by_weapon")] public bool UnlockByWeapon { get; set; } = true;
        [JsonProperty("default_level")] public uint DefaultLevel { get; set; } = 1;
        [JsonProperty("force_max_level")] public bool ForceMaxLevel { get; set; } = true;
        [JsonProperty("force_max_breach")] public bool ForceMaxBreach { get; set; } = true;
        // 7.0 结论：开启是玩家手动动作（759），Sync 绝不自动补 EndTime，否则界面永远显示已开启/生效时间只读
        [JsonProperty("auto_activate_skill")] public bool AutoActivateSkill { get; set; }
        // 7.0 结论：Sync 不能把玩家用 763 选好的技能强制覆盖回同步技能，否则切换后立刻被 507 改回去
        [JsonProperty("auto_sync_skill")] public bool AutoSyncSkill { get; set; }
        [JsonProperty("force_level")] public uint ForceLevel { get; set; }
        [JsonProperty("max_level")] public uint MaxLevel { get; set; }
        [JsonProperty("skill_days")] public int SkillDays { get; set; }
        [JsonProperty("extra_weapons")] public Dictionary<string, uint[]>? ExtraWeapons { get; set; }
    }

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private static Tuning LoadTuning()
    {
        try
        {
            string path = Path.Combine(ConfigManager.Config.Path.DataPath, "grandkey.json");
            if (!File.Exists(path))
            {
                _cfgKey = "";
                _tuning = new Tuning();
                return _tuning;
            }
            string text = File.ReadAllText(path);
            if (text == _cfgKey) return _tuning;
            _tuning = JsonConvert.DeserializeObject<Tuning>(text) ?? new Tuning();
            _cfgKey = text;
            return _tuning;
        }
        catch
        {
            _cfgKey = "";
            _tuning = new Tuning();
            return _tuning;
        }
    }

    private static uint MaxLevelOf(KeyDef def, Tuning t)
        => t.MaxLevel > 0u ? t.MaxLevel : def.MaxLevel;

    /// <summary>GrandKeyLevel.json：解锁武器等级要求（201/202/203/205 有阶梯，其余 999）。</summary>
    private static uint UnlockWeaponLevel(uint keyId, uint level)
    {
        if (keyId is 201 or 202 or 203 or 205)
        {
            uint[] table = [30, 30, 30, 35, 35, 40, 45, 50, 50, 999];
            int idx = (int)Math.Clamp(level, 1u, (uint)table.Length) - 1;
            return table[idx];
        }
        return 999u;
    }

    private static IEnumerable<uint> WeaponsOf(KeyDef def, Tuning t)
    {
        foreach (uint w in def.Weapons) yield return w;
        if (t.ExtraWeapons != null && t.ExtraWeapons.TryGetValue(def.Id.ToString(), out uint[]? extra) && extra != null)
        {
            foreach (uint w in extra) if (w != 0u) yield return w;
        }
    }

    private static bool IsValidSkill(KeyDef def, uint skillId)
    {
        if (skillId == 0u) return false;
        if (def.NormalSkills.Contains(skillId)) return true;
        return def.SyncSkills.Any(s => s.Skill == skillId);
    }

    private static uint PickSkill(KeyDef def, uint level, uint breach)
    {
        // 仅在存档技能为空/非法时兜底，正常不覆盖玩家选择（与 7.0 GrandKeyService.Sync 一致）
        if (def.NormalSkills.Length == 0)
        {
            var sync0 = def.SyncSkills.Where(s => s.Breach <= breach).OrderByDescending(s => s.Breach).FirstOrDefault();
            if (sync0.Skill != 0u) return sync0.Skill;
            return def.SyncSkills.Length > 0 ? def.SyncSkills[0].Skill : 0u;
        }
        int idx = (int)Math.Clamp(level, 1u, (uint)def.NormalSkills.Length) - 1;
        return def.NormalSkills[idx];
    }

    public static GrandKeySettingsData GetOrCreate(uint uid)
    {
        lock (Gate)
        {
            GrandKeySettingsData row = DatabaseHelper.GetInstanceOrCreateNew<GrandKeySettingsData>((int)uid);
            row.Keys ??= [];
            return row;
        }
    }

    /// <summary>按配置补齐应解锁的神之键并把等级/超限/技能拉满。返回存档行。</summary>
    public static GrandKeySettingsData Sync(uint uid, IReadOnlyCollection<uint>? ownedWeapons)
    {
        lock (Gate)
        {
            Tuning t = LoadTuning();
            GrandKeySettingsData row = GetOrCreate(uid);
            bool dirty = false;

            foreach (KeyDef def in Defs)
            {
                uint maxLv = MaxLevelOf(def, t);
                uint targetLv = t.ForceMaxLevel ? maxLv : (t.ForceLevel > 0u ? Math.Min(t.ForceLevel, maxLv) : 0u);
                uint targetBreach = t.ForceMaxBreach ? def.MaxBreach : 0u;

                GrandKeyState? k = row.Keys.FirstOrDefault(x => x.Id == def.Id);
                if (k == null)
                {
                    bool unlocked = t.UnlockAll
                        || (t.UnlockByWeapon && ownedWeapons != null && WeaponsOf(def, t).Any(ownedWeapons.Contains));
                    if (!unlocked) continue;

                    uint startLv = targetLv > 0u ? targetLv : Math.Clamp(t.DefaultLevel == 0u ? 1u : t.DefaultLevel, 1u, maxLv);
                    k = new GrandKeyState
                    {
                        Id = def.Id,
                        Level = startLv,
                        BreachLevel = targetBreach,
                        UnlockLevel = UnlockWeaponLevel(def.Id, startLv),
                        ActivateLevel = 0u,
                        EndTime = 0u,
                        ScoinNum = 0u,
                        SkillId = 0u,
                        SkillLastTime = 0u
                    };
                    row.Keys.Add(k);
                    dirty = true;
                }

                if (k.Level == 0u) { k.Level = 1u; dirty = true; }
                if (k.Level > maxLv) { k.Level = maxLv; dirty = true; }
                if (k.BreachLevel > def.MaxBreach) { k.BreachLevel = def.MaxBreach; dirty = true; }
                if (targetLv > 0u && k.Level != targetLv) { k.Level = targetLv; dirty = true; }
                if (t.ForceMaxBreach && k.BreachLevel != def.MaxBreach) { k.BreachLevel = def.MaxBreach; dirty = true; }

                uint ul = UnlockWeaponLevel(def.Id, k.Level);
                if (k.UnlockLevel != ul) { k.UnlockLevel = ul; dirty = true; }
                if (k.ActivateLevel != 0u) { k.ActivateLevel = 0u; dirty = true; }

                // 只在技能为空/不属于这把神之键时兜底；玩家通过 763 切换后的 skill_id 必须原样保留
                if (!IsValidSkill(def, k.SkillId))
                {
                    uint pick = PickSkill(def, k.Level, k.BreachLevel);
                    if (t.AutoSyncSkill)
                    {
                        uint sync = def.SyncSkills.Where(x => x.Breach <= k.BreachLevel)
                            .OrderByDescending(x => x.Breach).Select(x => x.Skill).FirstOrDefault();
                        if (sync != 0u) pick = sync;
                    }
                    if (pick != 0u && k.SkillId != pick) { k.SkillId = pick; dirty = true; }
                }

                // 默认不自动开启（auto_activate_skill=false）：开启/时长由客户端 759 写入，
                // 关闭由 755 清 EndTime；保留开关仅作兼容，skill_days<=0 时也不补时间
                if (t.AutoActivateSkill && t.SkillDays > 0)
                {
                    uint end = (uint)(Now + (long)t.SkillDays * 86400L);
                    if (k.EndTime < end)
                    {
                        k.EndTime = end;
                        k.SkillLastTime = end;
                        dirty = true;
                    }
                }
            }

            if (dirty) DatabaseHelper.MarkDirty((int)uid);
            return row;
        }
    }

    /// <summary>
    /// 8.5 的 GrandKey 新增 unlock_skill_list(tag 9)：客户端用这份列表给技能卡片判「已解锁」。
    /// 7.0 没有这个字段，只靠单个 skill 槽位，所以在 8.5 客户端上会出现
    /// 「属性技能已解锁、意识同步未解锁」的现象 —— 这里按等级/超限档位把所有已解锁技能都填进去。
    /// </summary>
    private static List<uint> UnlockedSkills(KeyDef def, GrandKeyState k)
    {
        var list = new List<uint>();
        for (int i = 0; i < def.NormalSkills.Length && (uint)(i + 1) <= k.Level; i++)
        {
            if (def.NormalSkills[i] != 0u) list.Add(def.NormalSkills[i]);
        }
        foreach ((uint skill, uint breach) in def.SyncSkills)
        {
            if (skill != 0u && breach <= k.BreachLevel && !list.Contains(skill)) list.Add(skill);
        }
        return list;
    }

    private static GrandKey ToProto(GrandKeyState k)
    {
        var proto = new GrandKey
        {
            Id = k.Id,
            EndTime = k.EndTime,
            UnlockLevel = k.UnlockLevel,
            ScoinNum = k.ScoinNum,
            Level = k.Level,
            BreachLevel = k.BreachLevel,
            ActivateLevel = k.ActivateLevel,
            Skill = new GrandKeySkill
            {
                KeyId = k.Id,
                SkillId = k.SkillId,
                LastTime = k.SkillLastTime
            }
        };

        KeyDef? def = DefMap.FirstOrDefault(d => d.Id == k.Id);
        if (def != null)
        {
            foreach (uint sid in UnlockedSkills(def, k)) proto.UnlockSkillList.Add(sid);
        }
        return proto;
    }

    public static GetGrandKeyRsp BuildRsp(uint uid, IReadOnlyCollection<uint>? ownedWeapons)
    {
        GrandKeySettingsData row = Sync(uid, ownedWeapons);
        var rsp = new GetGrandKeyRsp
        {
            Retcode = GetGrandKeyRsp.Types.Retcode.Succ,
            IsAll = true
        };
        foreach (GrandKeyState k in row.Keys.OrderBy(x => x.Id))
        {
            rsp.KeyList.Add(ToProto(k));
        }
        return rsp;
    }

    public static string Describe(GrandKeySettingsData row)
        => string.Join(",", row.Keys.OrderBy(x => x.Id).Select(k => $"{k.Id}:Lv{k.Level}/Br{k.BreachLevel}/End{k.EndTime}/Sk{k.SkillId}"));

    /// <summary>753 升级。满级时按 7.0 经验回 SUCC + 当前等级，不报错。</summary>
    public static GrandKeyLevelUpRsp.Types.Retcode LevelUp(uint uid, uint keyId, IReadOnlyCollection<uint>? ownedWeapons, out uint level)
    {
        lock (Gate)
        {
            Tuning t = LoadTuning();
            GrandKeySettingsData row = Sync(uid, ownedWeapons);
            level = 0u;
            GrandKeyState? k = row.Keys.FirstOrDefault(x => x.Id == keyId);
            KeyDef? def = DefMap.FirstOrDefault(d => d.Id == keyId);
            if (k == null || def == null) return GrandKeyLevelUpRsp.Types.Retcode.Fail;

            uint maxLv = MaxLevelOf(def, t);
            level = k.Level;
            if (k.Level >= maxLv) return GrandKeyLevelUpRsp.Types.Retcode.Succ;

            k.Level += 1u;
            k.UnlockLevel = UnlockWeaponLevel(keyId, k.Level);
            if (k.ActivateLevel < k.Level) k.ActivateLevel = k.Level;
            if (t.AutoSyncSkill)
            {
                uint best = PickSkill(def, k.Level, k.BreachLevel);
                if (best != 0u) k.SkillId = best;
            }
            DatabaseHelper.MarkDirty((int)uid);
            level = k.Level;
            return GrandKeyLevelUpRsp.Types.Retcode.Succ;
        }
    }

    /// <summary>757 超限（界面上的「同步」）。满档回 SUCC + 当前档位。</summary>
    public static GrandKeyBreachRsp.Types.Retcode Breach(uint uid, uint keyId, IReadOnlyCollection<uint>? ownedWeapons, out uint breachLevel)
    {
        lock (Gate)
        {
            Tuning t = LoadTuning();
            GrandKeySettingsData row = Sync(uid, ownedWeapons);
            breachLevel = 0u;
            GrandKeyState? k = row.Keys.FirstOrDefault(x => x.Id == keyId);
            KeyDef? def = DefMap.FirstOrDefault(d => d.Id == keyId);
            if (k == null || def == null) return GrandKeyBreachRsp.Types.Retcode.Fail;

            breachLevel = k.BreachLevel;
            if (k.BreachLevel >= def.MaxBreach) return GrandKeyBreachRsp.Types.Retcode.Succ;

            k.BreachLevel += 1u;
            if (t.AutoSyncSkill)
            {
                uint best = PickSkill(def, k.Level, k.BreachLevel);
                if (best != 0u) k.SkillId = best;
            }
            DatabaseHelper.MarkDirty((int)uid);
            breachLevel = k.BreachLevel;
            return GrandKeyBreachRsp.Types.Retcode.Succ;
        }
    }

    /// <summary>759 激活技能（开启）。lastTime 是时长（秒），换算成绝对到期时间写进 EndTime。</summary>
    public static GrandKeyActivateSkillRsp.Types.Retcode ActivateSkill(uint uid, IEnumerable<GrandKeySkill> skills, IReadOnlyCollection<uint>? ownedWeapons)
    {
        lock (Gate)
        {
            GrandKeySettingsData row = Sync(uid, ownedWeapons);
            bool dirty = false;
            foreach (GrandKeySkill s in skills)
            {
                GrandKeyState? k = row.Keys.FirstOrDefault(x => x.Id == s.KeyId);
                if (k == null) continue;
                // 8.5 的 759 可能只带 key_id + last_time（skill_id=0），此时沿用当前已选技能
                if (s.SkillId != 0u) k.SkillId = s.SkillId;
                uint now = (uint)Now;
                uint end = s.LastTime;
                if (end != 0u && end < now) end = now + end;
                k.SkillLastTime = end;
                k.EndTime = end;
                dirty = true;
            }
            if (dirty) DatabaseHelper.MarkDirty((int)uid);
            return GrandKeyActivateSkillRsp.Types.Retcode.Succ;
        }
    }

    /// <summary>763 换技能。到期时间跟着钥匙的 EndTime 走。</summary>
    public static GrandKeySetSkillRsp.Types.Retcode SetSkill(uint uid, IEnumerable<GrandKeySkill> skills, IReadOnlyCollection<uint>? ownedWeapons)
    {
        lock (Gate)
        {
            GrandKeySettingsData row = Sync(uid, ownedWeapons);
            bool dirty = false;
            foreach (GrandKeySkill s in skills)
            {
                GrandKeyState? k = row.Keys.FirstOrDefault(x => x.Id == s.KeyId);
                if (k == null) continue;
                KeyDef? def = DefMap.FirstOrDefault(d => d.Id == k.Id);
                if (def == null || !IsValidSkill(def, s.SkillId)) continue;
                k.SkillId = s.SkillId;
                k.SkillLastTime = k.EndTime;
                dirty = true;
            }
            if (dirty) DatabaseHelper.MarkDirty((int)uid);
            return GrandKeySetSkillRsp.Types.Retcode.Succ;
        }
    }

    /// <summary>755 重置（关闭技能）：清空 EndTime，界面回到未开启，可重新选择时长开启（参考 7.0 GrandKeyResetReq）。</summary>
    public static GrandKeyResetRsp.Types.Retcode Reset(uint uid, IEnumerable<uint> keyIds, IReadOnlyCollection<uint>? ownedWeapons)
    {
        lock (Gate)
        {
            GrandKeySettingsData row = Sync(uid, ownedWeapons);
            bool dirty = false;
            foreach (uint id in keyIds)
            {
                GrandKeyState? k = row.Keys.FirstOrDefault(x => x.Id == id);
                if (k == null) continue;
                k.EndTime = 0u;
                k.SkillLastTime = 0u;
                dirty = true;
            }
            if (dirty) DatabaseHelper.MarkDirty((int)uid);
            return GrandKeyResetRsp.Types.Retcode.Succ;
        }
    }
}
