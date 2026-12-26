using System.Collections.Concurrent;
using KianaBH.Proto;
using KianaBH.Util;
using Newtonsoft.Json;

namespace KianaBH.GameServer.Game.Abyss;

/// <summary>
/// 旧深渊（迪拉克之海 Type=2 / 量子奇点 Type=3）的运行时进度。
/// 键为 (uid, type)：迪拉克 / 量子 / 超弦 / 贪婪各自独立，不共用光标与分数。
/// 超弦空间仍走 PlayerData.Abyss，本类完全不碰它。
///
/// 2026-12-18 改成「内存 + 落盘」（文件 Config/Data/abyss_state.json）。
/// 原来纯内存，服务端一重启分数/已完成组/组内进度全丢，
/// 用户看到的就是「保存进度退出后进度没了」。
/// </summary>
public sealed class OwEndlessState
{
    private static readonly Logger Log = new("Abyss");
    private static readonly ConcurrentDictionary<(int Uid, int Type), OwEndlessState> Store = new();

    // ---- 落盘 ----
    private static readonly object FileGate = new();
    private static bool _loaded;

    private static string StatePath =>
        Path.Combine(ConfigManager.Config.Path.DataPath, "abyss_state.json");

    private sealed class Dto
    {
        public uint BattleConfigId { get; set; }
        public int SplitIndex { get; set; }
        public uint CurGroupId { get; set; }
        public uint MonsterProgress { get; set; }
        public uint Score { get; set; }
        public uint MaxScore { get; set; }
        public uint GroupLevel { get; set; }
        public uint LastBattleId { get; set; }
        public List<uint> FinishedGroups { get; set; } = new();
        public Dictionary<uint, uint> GroupBonus { get; set; } = new();
        public Dictionary<uint, uint> GroupProgress { get; set; } = new();
        // 量子奇点：已完成但进度不满 10000 的组保留部分进度（对应 7.0 quantum_partial）
        public Dictionary<uint, uint> PartialProgress { get; set; } = new();
        // 组内小关卡（ReportOpenworldEndlessDataReq）上报的 scene_gear，按 battle_id 保存
        public Dictionary<uint, uint> BattleGear { get; set; } = new();
    }

    public readonly object Gate = new();
    public int Type;
    public uint BattleConfigId;
    public int SplitIndex;
    public uint CurGroupId;
    public uint MonsterProgress;
    public uint Score;
    public uint MaxScore;
    public readonly Dictionary<uint, uint> GroupBonus = new();
    /// <summary>按组保存的探索进度（key = 客户端上报的 group_id，0..10000）。
    /// 玩家可以从任一可挑战组进入，进度必须记在「那一组」上，不能只记一个全局值。</summary>
    public readonly Dictionary<uint, uint> GroupProgress = new();
    /// <summary>量子奇点：已完成组的残余进度（&lt;10000 才记录；缺省视为 10000）。</summary>
    public readonly Dictionary<uint, uint> PartialProgress = new();
    /// <summary>组内小关卡上报的 scene_gear（key = battle_id）。</summary>
    public readonly Dictionary<uint, uint> BattleGear = new();
    public uint GroupLevel;
    public readonly List<uint> FinishedGroups = new();
    public uint LastBattleId;

    public static OwEndlessState Get(int uid, int type)
    {
        EnsureLoaded();
        return Store.GetOrAdd((uid, type), _ => new OwEndlessState { Type = type });
    }

    public static OwEndlessState? Find(int uid, int type)
    {
        EnsureLoaded();
        return Store.TryGetValue((uid, type), out var state) ? state : null;
    }

    public static bool Reset(int uid, int type)
    {
        EnsureLoaded();
        bool removed = Store.TryRemove((uid, type), out _);
        Persist();
        Log.Info($"[Abyss] Reset uid={uid} type={type} removed={removed}");
        return removed;
    }

    /// <summary>清空某个模式（迪拉克 2 / 量子 3）全部账号的进度，返回清掉的条数。
    /// GM 切换配置 ID 时用：换盘等于重来，不能把上一套配置的分数/完成组留在新配置上。</summary>
    public static int ResetType(int type)
    {
        EnsureLoaded();
        int removed = 0;
        foreach (var key in Store.Keys.Where(k => k.Type == type).ToList())
            if (Store.TryRemove(key, out _)) removed++;
        Persist();
        Log.Info($"[Abyss] ResetType type={type} removed={removed}");
        return removed;
    }

    // ------------------------------------------------------------------ 落盘

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        lock (FileGate)
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(StatePath)) return;
                var raw = JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, Dto>>>(
                    File.ReadAllText(StatePath));
                if (raw == null) return;
                int count = 0;
                foreach (var uidPair in raw)
                {
                    if (!int.TryParse(uidPair.Key, out int uid) || uidPair.Value == null) continue;
                    foreach (var typePair in uidPair.Value)
                    {
                        if (!int.TryParse(typePair.Key, out int type)) continue;
                        var d = typePair.Value;
                        if (d == null) continue;
                        var st = new OwEndlessState
                        {
                            Type = type,
                            BattleConfigId = d.BattleConfigId,
                            SplitIndex = d.SplitIndex,
                            CurGroupId = d.CurGroupId,
                            MonsterProgress = d.MonsterProgress,
                            Score = d.Score,
                            MaxScore = d.MaxScore,
                            GroupLevel = d.GroupLevel,
                            LastBattleId = d.LastBattleId
                        };
                        if (d.FinishedGroups != null) st.FinishedGroups.AddRange(d.FinishedGroups);
                        if (d.GroupBonus != null)
                            foreach (var kv in d.GroupBonus) st.GroupBonus[kv.Key] = kv.Value;
                        if (d.GroupProgress != null)
                            foreach (var kv in d.GroupProgress) st.GroupProgress[kv.Key] = kv.Value;
                        if (d.PartialProgress != null)
                            foreach (var kv in d.PartialProgress) st.PartialProgress[kv.Key] = kv.Value;
                        if (d.BattleGear != null)
                            foreach (var kv in d.BattleGear) st.BattleGear[kv.Key] = kv.Value;
                        Store[(uid, type)] = st;
                        count++;
                    }
                }
                Log.Info($"[Abyss] restored {count} progress entries from {StatePath}");
            }
            catch (Exception ex)
            {
                Log.Warn($"[Abyss] load abyss_state.json failed: {ex.Message}");
            }
        }
    }

    /// <summary>不要在 lock(state.Gate) 内调用（内部拿 FileGate）。</summary>
    public static void Persist()
    {
        EnsureLoaded();
        lock (FileGate)
        {
            try
            {
                var raw = new Dictionary<string, Dictionary<string, Dto>>();
                foreach (var kv in Store)
                {
                    string uidKey = kv.Key.Uid.ToString();
                    if (!raw.TryGetValue(uidKey, out var per))
                    {
                        per = new Dictionary<string, Dto>();
                        raw[uidKey] = per;
                    }
                    var s = kv.Value;
                    uint[] finished;
                    Dictionary<uint, uint> bonus;
                    Dictionary<uint, uint> progress;
                    Dictionary<uint, uint> partial;
                    Dictionary<uint, uint> gear;
                    try { finished = s.FinishedGroups.ToArray(); } catch { finished = []; }
                    try { bonus = new Dictionary<uint, uint>(s.GroupBonus); } catch { bonus = new(); }
                    try { progress = new Dictionary<uint, uint>(s.GroupProgress); } catch { progress = new(); }
                    try { partial = new Dictionary<uint, uint>(s.PartialProgress); } catch { partial = new(); }
                    try { gear = new Dictionary<uint, uint>(s.BattleGear); } catch { gear = new(); }
                    per[kv.Key.Type.ToString()] = new Dto
                    {
                        BattleConfigId = s.BattleConfigId,
                        SplitIndex = s.SplitIndex,
                        CurGroupId = s.CurGroupId,
                        MonsterProgress = s.MonsterProgress,
                        Score = s.Score,
                        MaxScore = s.MaxScore,
                        GroupLevel = s.GroupLevel,
                        LastBattleId = s.LastBattleId,
                        FinishedGroups = new List<uint>(finished),
                        GroupBonus = bonus,
                        GroupProgress = progress,
                        PartialProgress = partial,
                        BattleGear = gear
                    };
                }
                string? dir = Path.GetDirectoryName(StatePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(StatePath, JsonConvert.SerializeObject(raw, Formatting.Indented));
            }
            catch (Exception ex)
            {
                Log.Warn($"[Abyss] write abyss_state.json failed: {ex.Message}");
            }
        }
    }

    // ------------------------------------------------------------------ 逻辑

    /// <summary>取状态并保证已对齐到当前模式的真实战斗配置。</summary>
    public static (OwEndlessState State, OwEndlessConfig.SplitBattle[] Splits) Ensure(int uid, int type)
    {
        var group = OwEndlessConfig.ResolveGroup(type, OwEndlessConfig.DefaultGroupLevel(type));
        uint hard = OwEndlessConfig.BattleHardLevel(type, (uint)group.GroupHardLevel);
        uint cfgId = OwEndlessConfig.ResolveRequestedBattleConfigId(type, hard, group.GroupLevel);
        var splits = OwEndlessConfig.SplitBattles(type, cfgId);
        var state = Get(uid, type);
        lock (state.Gate)
        {
            state.Align(type, cfgId, splits);
            state.GroupLevel = (uint)group.GroupLevel;
        }
        return (state, splits);
    }

    public void Align(int type, uint battleConfigId, OwEndlessConfig.SplitBattle[] splits)
    {
        if (BattleConfigId != battleConfigId)
        {
            BattleConfigId = battleConfigId;
            SplitIndex = 0;
            CurGroupId = 0u;
            MonsterProgress = 0u;
            Score = 0u;
            MaxScore = 0u;
            FinishedGroups.Clear();
            GroupBonus.Clear();
            GroupProgress.Clear();
            PartialProgress.Clear();
            BattleGear.Clear();
            LastBattleId = 0u;
        }

        if (splits.Length == 0)
        {
            SplitIndex = 0;
            CurGroupId = 0u;
            return;
        }

        if (SplitIndex < 0) SplitIndex = 0;
        if (SplitIndex >= splits.Length) SplitIndex = splits.Length - 1;

        uint fromCursor = OwEndlessConfig.ReportedGroupId(type, battleConfigId, splits[SplitIndex]);
        if (CurGroupId == 0u || FinishedGroups.Contains(CurGroupId))
            CurGroupId = fromCursor;

        NormalizeFinished(type, battleConfigId);
    }

    public void NormalizeFinished(int type, uint battleConfigId)
    {
        int[]? boss = OwEndlessConfig.AreaScoreConfig(type, battleConfigId)?.BossScoreConfig;
        if (boss != null)
        {
            for (int layer = boss.Length - 1; layer >= 0; layer--)
            {
                if (!FinishedGroups.Contains((uint)boss[layer])) continue;
                foreach (uint gid in OwEndlessConfig.GroupsUpToLayer(type, battleConfigId, layer))
                {
                    if (!FinishedGroups.Contains(gid)) FinishedGroups.Add(gid);
                }
            }
        }

        uint sum = 0u;
        foreach (uint gid in FinishedGroups) sum += OwEndlessConfig.GroupScore(gid);
        foreach (uint v in GroupBonus.Values) sum += v;

        if (sum != Score)
        {
            Log.Info($"[Abyss] rescore type={type} {Score} -> {sum} finished={FinishedGroups.Count}");
            Score = sum;
        }
        if (Score > MaxScore) MaxScore = Score;
    }

    /// <summary>
    /// 记录某组的组内进度（3448 SetOpenworldEndlessMonsterGroupProgress）。
    /// 进度必须落在请求里的 group_id 上，并把当前光标指向该组：
    /// 玩家可以从任意可挑战组进入，之前只写一个全局 MonsterProgress 再借光标(101)下发，
    /// 退出重进时进度会挂到别的组上（打的是 102，显示成 101 有进度、102 清零）。
    /// 返回该组此前的旧进度（用于 3449 old_progress）。
    /// </summary>
    /// <summary>
    /// 记录某组的组内进度（3448 SetOpenworldEndlessMonsterGroupProgress）。
    /// 对齐 7.0：已完成组返回 HAS_FINISHED(4) 不改值；进度倒退返回 PROGRESS_ERROR(3) 不改值。
    /// code: 0=Succ 3=ProgressError 4=HasFinished；stored = 拒绝/接受后该组实际保存的进度。
    /// </summary>
    public uint SetGroupProgress(uint groupId, uint progress, out int code, out uint stored)
    {
        if (progress > 10000u) progress = 10000u;
        code = 0;
        if (groupId == 0u)
        {
            uint prev = MonsterProgress;
            if (progress < prev)
            {
                code = 3;
                stored = prev;
                return prev;
            }
            MonsterProgress = progress;
            stored = progress;
            return prev;
        }

        if (FinishedGroups.Contains(groupId))
        {
            code = 4;
            stored = PartialProgress.TryGetValue(groupId, out uint pp) ? pp : 10000u;
            return stored;
        }

        uint old = GroupProgress.TryGetValue(groupId, out uint p)
            ? p
            : (groupId == CurGroupId ? MonsterProgress : 0u);
        if (progress < old)
        {
            code = 3;
            stored = old;
            return old;
        }
        GroupProgress[groupId] = progress;
        CurGroupId = groupId;
        MonsterProgress = progress;
        stored = progress;
        return old;
    }

    /// <summary>
    /// 构造 monster_group_list —— 客户端判断「哪些组已完成」唯一看 progress &gt; 9999。
    /// forceCurrentPlayable=true 用于 3419 主数据，让光标所在场始终可挑战。
    /// groupProgress：各组已保存的探索进度（0..10000）。
    /// </summary>
    public static List<OpenworldEndlessMonsterGroup> BuildGroupList(
        int type, uint battleConfigId, uint curGroupId, uint curProgress,
        IReadOnlyCollection<uint>? finished, bool forceCurrentPlayable = false,
        IReadOnlyDictionary<uint, uint>? groupProgress = null,
        IReadOnlyDictionary<uint, uint>? partialProgress = null)
    {
        List<OpenworldEndlessMonsterGroup> list = [];
        HashSet<uint> done = finished == null ? [] : new HashSet<uint>(finished);
        uint cur = curProgress > 10000u ? 10000u : curProgress;

        var splitBattles = OwEndlessConfig.SplitBattles(type, battleConfigId);
        HashSet<uint> effective = new(done);
        foreach (var split in splitBattles)
        {
            if (!split.IsBoss) continue;
            uint rid = OwEndlessConfig.ReportedGroupId(type, battleConfigId, split);
            if (!done.Contains(rid)) continue;
            if (forceCurrentPlayable && rid == curGroupId) continue;
            effective.Add(split.GroupScoreId);
        }

        HashSet<uint> emitted = [];
        void Emit(uint gid)
        {
            if (gid == 0u || !emitted.Add(gid)) return;
            uint progress;
            if (effective.Contains(gid))
            {
                // 已完成组：默认 10000；量子奇点若有残余进度（<10000）则保留（对齐 7.0 _ow_progress）
                progress = partialProgress != null && partialProgress.TryGetValue(gid, out uint pp) ? pp : 10000u;
            }
            else if (forceCurrentPlayable && gid == curGroupId)
            {
                progress = cur;
            }
            else if (groupProgress != null && groupProgress.TryGetValue(gid, out uint gp) && gp > 0u)
            {
                progress = gp > 10000u ? 10000u : gp;
            }
            else
            {
                progress = gid == curGroupId ? cur : 0u;
            }
            list.Add(new OpenworldEndlessMonsterGroup
            {
                GroupId = gid,
                Progress = progress,
                OldProgress = progress
            });
        }

        foreach (var split in splitBattles)
        {
            Emit(OwEndlessConfig.ReportedGroupId(type, battleConfigId, split));
            if (split.IsBoss) Emit(split.GroupScoreId);
        }
        Emit(curGroupId);
        return list;
    }

    public uint Advance(int type, uint battleConfigId, OwEndlessConfig.SplitBattle[] splits,
        uint groupId, uint extraScore, uint quantumProgress, out bool isBoss, out int bossLayer,
        out uint[] newlyFinished, out uint nextGroup)
    {
        List<uint> added = [];
        uint gain = 0u;
        uint bonus = 0u;

        bossLayer = OwEndlessConfig.LayerOfBoss(type, battleConfigId, groupId);
        isBoss = bossLayer >= 0;
        bool wasFinished = FinishedGroups.Contains(groupId);

        // 额外分封顶：对齐 7.0，只有 Boss 组计额外分，且不超过该组等级配置的 ExtraScore（非 Boss 恒 0）
        uint extraCap = 1000u;
        var grow = OwEndlessTables.Groups.FirstOrDefault(r => r.Type == type && r.GroupLevel == (int)GroupLevel);
        if (grow != null && grow.ExtraScore > 0) extraCap = (uint)grow.ExtraScore;

        if (isBoss)
        {
            foreach (uint gid in OwEndlessConfig.GroupsUpToLayer(type, battleConfigId, bossLayer))
            {
                if (FinishedGroups.Contains(gid)) continue;
                FinishedGroups.Add(gid);
                added.Add(gid);
                gain += OwEndlessConfig.GroupScore(gid);
            }

            uint oldBonus = GroupBonus.TryGetValue(groupId, out uint ob) ? ob : 0u;
            uint want = Math.Min(extraScore, extraCap);
            uint newBonus = want > oldBonus ? want : oldBonus;
            bonus = newBonus - oldBonus;
            if (bonus > 0u) GroupBonus[groupId] = newBonus;
            gain += bonus;
        }
        else if (wasFinished)
        {
            Log.Info($"[Abyss] group {groupId} already finished, no score");
        }
        else
        {
            FinishedGroups.Add(groupId);
            added.Add(groupId);
            gain = OwEndlessConfig.GroupScore(groupId);
        }

        Score += gain;
        if (Score > MaxScore) MaxScore = Score;
        newlyFinished = added.ToArray();

        // 已完成的组不再保留组内探索进度
        foreach (uint gid in added) GroupProgress.Remove(gid);
        foreach (uint gid in added) if (gid != groupId) PartialProgress.Remove(gid);

        int cursor = SplitIndex;
        foreach (uint gid in added)
        {
            int ix = OwEndlessConfig.IndexOfReported(type, battleConfigId, splits, gid);
            if (ix >= 0 && ix + 1 > cursor) cursor = ix + 1;
        }
        if (cursor > splits.Length) cursor = splits.Length;
        SplitIndex = cursor;
        MonsterProgress = 0u;

        if (type == OwEndlessConfig.TypeQuantum && (!wasFinished || CurGroupId == 0u || CurGroupId == groupId))
        {
            // 对齐 7.0 量子奇点：quantum_monster_progress<10000 时保留残余进度并把光标留在该组；
            // 满进度则推进到下一个未完成或有残余进度的组；全通后停在最后一组（进度 10000）。
            uint qp = quantumProgress == 0u ? 10000u : Math.Min(quantumProgress, 10000u);
            if (qp < 10000u) PartialProgress[groupId] = qp;
            else PartialProgress.Remove(groupId);

            if (qp < 10000u)
            {
                CurGroupId = groupId;
                MonsterProgress = qp;
            }
            else
            {
                uint next = 0u, nextProg = 0u;
                foreach (var sp in splits)
                {
                    uint gid = OwEndlessConfig.ReportedGroupId(type, battleConfigId, sp);
                    if (!FinishedGroups.Contains(gid) || PartialProgress.ContainsKey(gid))
                    {
                        next = gid;
                        nextProg = PartialProgress.TryGetValue(gid, out uint pp) ? pp : 0u;
                        break;
                    }
                }
                if (next == 0u && splits.Length > 0)
                {
                    next = OwEndlessConfig.ReportedGroupId(type, battleConfigId, splits[^1]);
                    nextProg = PartialProgress.TryGetValue(next, out uint pp2) ? pp2 : 10000u;
                }
                CurGroupId = next;
                MonsterProgress = nextProg;
            }
            nextGroup = CurGroupId;
            return gain;
        }

        nextGroup = 0u;
        for (int i = 0; i < splits.Length; i++)
        {
            uint gid = OwEndlessConfig.ReportedGroupId(type, battleConfigId, splits[i]);
            if (!FinishedGroups.Contains(gid)) { nextGroup = gid; break; }
        }
        if (nextGroup == 0u && splits.Length > 0)
            nextGroup = OwEndlessConfig.ReportedGroupId(type, battleConfigId, splits[^1]);

        CurGroupId = nextGroup;
        MonsterProgress = 0u;
        return gain;
    }
}
