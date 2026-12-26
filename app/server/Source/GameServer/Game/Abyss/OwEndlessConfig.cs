namespace KianaBH.GameServer.Game.Abyss;

/// <summary>
/// 旧开放世界深渊（迪拉克之海 Type=2 / 量子奇点 Type=3）的按模式取数规则。
/// 所有从「模式」派生的数据一律带 type 参数，迪拉克 / 量子 / 其他深渊状态互相独立。
/// </summary>
public static class OwEndlessConfig
{
    // EndlessType 线值（与客户端 proto.EndlessType 一致；8.5 服务端枚举只保留了 3 个名字，这里用数值）
    public const int TypeNone = 0;
    public const int TypeNormal = 1;
    public const int TypeOpenworld = 2;
    public const int TypeQuantum = 3;
    public const int TypeUltra = 4;
    public const int TypeGreedy = 5;
    public const int TypeFront = 6;

    public const int DefaultDiracGroupLevel = 34;
    public const uint DefaultDiracBattleConfigId = 10001u;
    public const uint DefaultQuantumBattleConfigId = 400061u;
    public const uint DisplayHardLevel = 460u;
    // 周期窗口改为动态（2026-12-24）：结束/关闭统一 = 当前时间 + 7 天，避免固定时间戳（原 4102415999）
    // 被客户端当成过期/溢出；开始时间按 3 天一期锚在 CST 04:00（对齐 7.0 _ow_period 锚点，避免 0 显示成 1970）。
    public static uint PeriodBegin
    {
        get
        {
            const long span = 3 * 86400;
            const long shift = 4 * 3600;   // CST 04:00 = UTC 20:00，相对 UTC 零点的偏移
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return (uint)(((now + shift) / span) * span - shift);
        }
    }

    /// <summary>本期结束时间：动态 = 当前时间 + 7 天（防止过期）。</summary>
    public static uint PeriodEnd => (uint)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 7L * 86400);

    /// <summary>关闭时间与结束时间对齐。</summary>
    public static uint PeriodClose => PeriodEnd;
    public const uint InvasionId = 1u;

    /// <summary>客户端 3462 / GM 页面选择的深渊类型（2=迪拉克 / 3=量子 / 4=超弦）。
    /// 启动时从 abyss_ow.json 的 selected_type 恢复（参考 7.0 AbyssConfig.SelectedEndlessType），
    /// 否则服务端重启后又会回到迪拉克，表现就是「切换不生效」。</summary>
    private static int _selectedType;
    public static int SelectedType
    {
        get
        {
            if (_selectedType == 0)
            {
                uint v = OwTuning.SelectedType;
                _selectedType = (v == TypeOpenworld || v == TypeQuantum || v == TypeUltra) ? (int)v : TypeOpenworld;
            }
            return _selectedType;
        }
        set => _selectedType = value;
    }

    private static readonly uint[] DiracSafeLevels = { 21u, 22u, 23u, 24u, 31u, 32u, 33u, 34u, 35u };
    private static readonly uint[] QuantumSafeLevels =
        { 11u, 12u, 13u, 14u, 21u, 22u, 23u, 24u, 31u, 32u, 33u, 34u, 35u };

    public sealed class SplitBattle
    {
        public uint GroupScoreId;
        public bool IsBoss;
        public int LayerId;
    }

    public static bool IsOldAbyss(uint type)
        => type == TypeOpenworld || type == TypeQuantum;

    public static uint[] SafeLevels(int type)
        => type == TypeQuantum ? QuantumSafeLevels : DiracSafeLevels;

    public static int DefaultGroupLevel(int type)
        => OwTuning.GroupLevel != 0u ? (int)OwTuning.GroupLevel : DefaultDiracGroupLevel;

    public static OwEndlessTables.GroupRow ResolveGroup(int type, int wantLevel)
    {
        uint[] levels = SafeLevels(type);
        uint safe = levels
            .Where(lv => lv >= (uint)wantLevel)
            .DefaultIfEmpty(levels.Max())
            .Min();
        var exact = OwEndlessTables.Groups
            .FirstOrDefault(r => r.GroupLevel == (int)safe && r.Type == type);
        if (exact != null) return exact;

        var ladder = OwEndlessTables.Groups
            .Where(r => r.Type == type)
            .OrderBy(r => r.GroupLevel)
            .ToList();
        var up = ladder.FirstOrDefault(r => r.GroupLevel >= safe);
        if (up != null) return up;
        if (ladder.Count > 0) return ladder[^1];

        return new OwEndlessTables.GroupRow
        {
            GroupLevel = (int)safe,
            Type = type,
            PlayerGroup = type == TypeQuantum ? 1 : 2,
            GroupHardLevel = 1,
            MaxCapacity = 20,
            PromoteRank = 7,
            ExtraScore = 1000
        };
    }

    public static int LadderTop(int type, int playerGroup)
    {
        var rows = OwEndlessTables.Groups
            .Where(r => r.Type == type && r.PlayerGroup == playerGroup)
            .Select(r => r.GroupLevel)
            .ToList();
        return rows.Count > 0 ? rows.Max() : DefaultGroupLevel(type);
    }

    public static uint EffectiveHardLevel(int type, uint tableHardLevel)
    {
        // 网页 GM 可改扰动温度（abyss_ow.json）：量子优先 qt_hard_level，迪拉克用 hard_level
        uint over = type == TypeQuantum && OwTuning.QtHardLevel != 0u
            ? OwTuning.QtHardLevel
            : OwTuning.HardLevel;
        if (over != 0u) return over;
        _ = tableHardLevel;
        return DisplayHardLevel;
    }

    public static uint BattleHardLevel(int type, uint tableHardLevel)
    {
        uint hard = EffectiveHardLevel(type, tableHardLevel);
        if (type == TypeQuantum && hard > 8u) return Math.Min(tableHardLevel, 8u);
        return hard;
    }

    public static uint ResolveRequestedBattleConfigId(int type, uint hardLevel, int groupLevel = 0)
    {
        uint chosen = 0u;
        // 网页 GM 覆盖：abyss_ow.json 的 battle_config_id / qt_battle_config_id
        uint tuningId = type == TypeQuantum ? OwTuning.QtBattleConfigId : OwTuning.BattleConfigId;
        if (tuningId != 0u)
        {
            var tuned = OwEndlessTables.BattleConfigs.FirstOrDefault(r => r.BattleConfigID == (int)tuningId);
            if (tuned != null && tuned.EndlessConfigType == type) chosen = tuningId;
        }

        if (chosen == 0u)
        {
            uint overrideId = type == TypeQuantum ? DefaultQuantumBattleConfigId : DefaultDiracBattleConfigId;
            if (overrideId != 0u)
            {
                var manual = OwEndlessTables.BattleConfigs.FirstOrDefault(r => r.BattleConfigID == (int)overrideId);
                if (manual != null && manual.EndlessConfigType == type) chosen = overrideId;
            }
        }
        if (chosen == 0u) chosen = PickGeneric(type, hardLevel);

        // 对齐 7.0 apk ow_battle_config：迪拉克已审计配置与当前组别不兼容时回退默认 10001，
        // 否则客户端可能刷不出怪（普通池无候选或积分买不起精英怪）。
        if (type == TypeOpenworld && groupLevel > 0
            && DiracCompat.TryGetValue(chosen, out int[]? allowed)
            && Array.IndexOf(allowed, groupLevel) < 0
            && OwEndlessTables.BattleConfigs.Any(r => r.BattleConfigID == (int)DefaultDiracBattleConfigId && r.EndlessConfigType == type))
        {
            chosen = DefaultDiracBattleConfigId;
        }
        return chosen;
    }

    /// <summary>7.0 apk _OW_DIRAC_COMPAT：值 = 该配置下能正常刷怪的 group_level。</summary>
    private static readonly Dictionary<uint, int[]> DiracCompat = new()
    {
        [1100] = new[] { 23, 24, 32, 33, 34, 35 },
        [2100] = new[] { 23, 24, 32, 33, 34, 35 },
        [3100] = new[] { 22, 23, 24, 31, 32, 33, 34, 35 },
        [10001] = new[] { 21, 22, 23, 24, 31, 32, 33, 34, 35 },
    };

    private static uint PickGeneric(int type, uint hardLevel)
    {
        _ = hardLevel;
        var rows = OwEndlessTables.BattleConfigs
            .Where(r => r.EndlessConfigType == type && r.AreaIDList != null && r.AreaIDList.Length > 0)
            .OrderBy(r => r.BattleConfigID)
            .ToList();
        return rows.Count > 0 ? (uint)rows[0].BattleConfigID : 0u;
    }

    public static OwEndlessTables.BattleConfigRow? BattleConfig(uint battleConfigId)
    {
        return battleConfigId == 0u
            ? null
            : OwEndlessTables.BattleConfigs.FirstOrDefault(r => r.BattleConfigID == (int)battleConfigId);
    }

    public static OwEndlessTables.AreaScoreConfigRow? AreaScoreConfig(int type, uint battleConfigId)
    {
        var cfg = BattleConfig(battleConfigId);
        if (cfg == null || cfg.EndlessConfigType != type) return null;
        return OwEndlessTables.AreaScoreConfigs
            .FirstOrDefault(r => r.AreaScoreConfigID == cfg.AreaScoreConfigID && r.Type == type);
    }

    public static SplitBattle[] SplitBattles(int type, uint battleConfigId)
    {
        var row = AreaScoreConfig(type, battleConfigId);
        if (row?.SplitBattles == null) return [];
        return row.SplitBattles.Select(s => new SplitBattle
        {
            GroupScoreId = (uint)s.GroupScoreId,
            IsBoss = s.IsBoss,
            LayerId = s.LayerId
        }).ToArray();
    }

    public static int IndexOf(SplitBattle[] splits, uint groupId)
    {
        for (int i = 0; i < splits.Length; i++)
            if (splits[i].GroupScoreId == groupId) return i;
        return -1;
    }

    public static int IndexOfReported(int type, uint battleConfigId, SplitBattle[] splits, uint reportedId)
    {
        for (int i = 0; i < splits.Length; i++)
        {
            if (ReportedGroupId(type, battleConfigId, splits[i]) == reportedId) return i;
            if (splits[i].GroupScoreId == reportedId) return i;
        }
        return -1;
    }

    public static uint GroupScore(uint groupId)
        => OwEndlessTables.GroupScores.TryGetValue(groupId, out uint score) ? score : 0u;

    public static uint BossGroupOf(int type, uint battleConfigId, int layerId)
    {
        var asc = AreaScoreConfig(type, battleConfigId);
        int[]? boss = asc?.BossScoreConfig;
        if (boss == null || layerId < 0 || layerId >= boss.Length) return 0u;
        return (uint)boss[layerId];
    }

    public static int LayerOfBoss(int type, uint battleConfigId, uint groupId)
    {
        var asc = AreaScoreConfig(type, battleConfigId);
        if (asc == null) return -1;

        int[]? boss = asc.BossScoreConfig;
        if (boss != null && boss.Length > 0)
        {
            for (int i = 0; i < boss.Length; i++)
                if ((uint)boss[i] == groupId) return i;
            return -1;
        }

        // 对齐 7.0 _ow_groups：迪拉克只有 boss_groups 才是 Boss（每层末位普通组不是 Boss，
        // 否则普通组完成包会以额外分 0 覆盖 boss_extra_score）；只有量子奇点才回退到 SplitBattles。
        if (type == TypeQuantum && asc.SplitBattles != null)
        {
            foreach (var split in asc.SplitBattles)
            {
                if (split.IsBoss && (uint)split.GroupScoreId == groupId)
                    return split.LayerId;
            }
        }
        return -1;
    }

    /// <summary>group_id 是否属于当前战斗配置的合法组（客户端上报的组 id 或 split 自身 id）。</summary>
    public static bool IsValidGroup(int type, uint battleConfigId, uint groupId)
    {
        if (groupId == 0u) return false;
        foreach (var split in SplitBattles(type, battleConfigId))
        {
            if (ReportedGroupId(type, battleConfigId, split) == groupId) return true;
            if (split.GroupScoreId == groupId) return true;
        }
        return false;
    }

    public static uint[] GroupsUpToLayer(int type, uint battleConfigId, int layerId)
    {
        var asc = AreaScoreConfig(type, battleConfigId);
        var splits = asc?.SplitBattles;
        if (splits == null || splits.Length == 0) return [];

        List<uint> list = [];
        foreach (var split in splits)
        {
            if (split.LayerId > layerId) continue;
            uint gid = (uint)split.GroupScoreId;
            if (gid != 0u && !list.Contains(gid)) list.Add(gid);
        }

        int[] boss = asc!.BossScoreConfig ?? [];
        for (int i = 0; i <= layerId && i < boss.Length; i++)
        {
            uint bid = (uint)boss[i];
            if (bid != 0u && !list.Contains(bid)) list.Add(bid);
        }
        return list.ToArray();
    }

    public static uint ScoreUpToLayer(int type, uint battleConfigId, int layerId)
    {
        uint sum = 0u;
        foreach (uint gid in GroupsUpToLayer(type, battleConfigId, layerId)) sum += GroupScore(gid);
        return sum;
    }

    public static uint ReportedGroupId(int type, uint battleConfigId, SplitBattle split)
    {
        if (split.IsBoss)
        {
            uint boss = BossGroupOf(type, battleConfigId, split.LayerId);
            if (boss != 0u) return boss;
        }
        return split.GroupScoreId;
    }
}
