using KianaBH.Data;
using KianaBH.Data.Excel;
using KianaBH.GameServer.Game.Player;
using KianaBH.Proto;
using KianaBH.Util;
using Newtonsoft.Json;

namespace KianaBH.GameServer.Game.ExBoss;

/// <summary>
/// 记忆战场（ExBoss）运行期状态，参考 7.0 单机版 ExBossService：
///   - 开放 RankId=104 下全部 Boss（按 BossName 归并，同一个 Boss 的普通/强化变体只保留最高级的一条链）；
///   - 每个 Boss 只取最高难度：Current 直接指向链尾（SSS/最高级），可任选链内难度进入；
///   - 同一个 Boss 只保留最高分（Score = max）；
///   - 每周二 04:00（UTC+8）换期，不留结算期（私服随时可打）。
/// 8.5 资源目录没有 ExBossConfig / ExBossMonsterSchedule / ExBossMonsterScoreReward 等表，
/// 段位、排期 ID、挑战次数用固定常量（与客户端现有硬编码口径一致）。
/// 状态落盘到 Config/Data/exboss_state.json，服务端重启不丢进度。
/// </summary>
public static class ExBossService
{
    private static readonly Logger Log = new("ExBoss");

    public const uint RankId = 104u;
    public const uint ScheduleId = 10407u;
    /// <summary>挑战次数锁定为 99（不扣次数，界面始终显示 99 次可用）。</summary>
    public const uint CurMaxEnterTimes = 99u;
    public const int MinLevel = 38;
    /// <summary>单个 Boss 最多锁定角色数（7.0 口径）。</summary>
    private const int MaxLockSlots = 6;

    // ------------------------------------------------------------------ 状态模型

    public sealed class BossState
    {
        public uint Root { get; set; }
        public uint Current { get; set; }
        public uint Score { get; set; }
        public uint BonusScore { get; set; }
        public List<uint> Cleared { get; set; } = new();
        public List<uint> Avatars { get; set; } = new();
        public List<uint> Weapons { get; set; } = new();
        public List<uint> Stigmata { get; set; } = new();
        public List<uint> LastTeam { get; set; } = new();
    }

    public sealed class WeekState
    {
        public long Week { get; set; }
        public long Day { get; set; }
        public uint Used { get; set; }
        public Dictionary<uint, BossState> Bosses { get; set; } = new();
    }

    private sealed class Attempt
    {
        public long Week;
        public uint BossId;
        public uint Root;
        public bool Training;
        public uint[] Avatars = Array.Empty<uint>();
        public uint[] Weapons = Array.Empty<uint>();
        public uint[] Stigmata = Array.Empty<uint>();
    }

    private sealed class ChainInfo
    {
        public uint Root;
        public string Name = "";
        public List<ExBossMonsterDataExcel> Levels = new();
    }

    private static readonly object Gate = new();
    private static readonly object FileGate = new();
    private static readonly Dictionary<uint, WeekState> Store = new();
    private static readonly Dictionary<uint, Attempt> Attempts = new();
    private static bool _loaded;

    private static string StatePath =>
        Path.Combine(ConfigManager.Config.Path.DataPath, "exboss_state.json");

    // ------------------------------------------------------------------ 周期

    /// <summary>本周记忆战场时间窗：周二 04:00（UTC+8）到下周二 04:00 前 1 秒，不留结算期。</summary>
    private static (long Start, long End) Bounds()
    {
        var now = DateTimeOffset.UtcNow;
        var local = now.ToOffset(TimeSpan.FromHours(8));
        var date = new DateTimeOffset(local.Year, local.Month, local.Day, 4, 0, 0, TimeSpan.FromHours(8));
        int days = ((int)local.DayOfWeek - (int)DayOfWeek.Tuesday + 7) % 7;
        var start = date.AddDays(-days);
        if (local < start) start = start.AddDays(-7);
        long end = start.AddDays(7).ToUnixTimeSeconds() - 1;
        return (start.ToUnixTimeSeconds(), end);
    }

    private static long Day => (DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 4 * 3600) / 86400;

    // ------------------------------------------------------------------ Boss 链

    private static List<ChainInfo>? _chains;
    private static Dictionary<uint, ChainInfo>? _chainByBoss;

    private static List<ChainInfo> Chains()
    {
        if (_chains != null) return _chains;
        lock (Gate)
        {
            if (_chains != null) return _chains;

            var rows = GameData.ExBossMonsterData.Values
                .Where(x => x.ConfigID == (int)RankId && x.BossId > 0 && x.MonsterLevel > 0)
                .ToList();

            // 链根 = BossId - MonsterLevel（1021..1026 -> 1020；1006..1010 -> 1005），按等级升序
            var raw = rows
                .GroupBy(x => x.BossId - x.MonsterLevel)
                .Select(g => new ChainInfo
                {
                    Root = (uint)g.Key,
                    Name = g.OrderBy(x => x.MonsterLevel).First().BossName ?? "",
                    Levels = g.OrderBy(x => x.MonsterLevel).ToList()
                })
                .ToList();

            // 同一个 Boss（同名）的多个变体（普通 / 强化 1.2x 等）只保留最高级的一条链：
            // 先比最高等级，等级相同时优先「普通」变体（基础分较低，不带 1.2x UP 属性），
            // 再比链根，避免把强化 UP 版当成本体显示。
            var dedup = raw
                .GroupBy(c => string.IsNullOrEmpty(c.Name) ? ("#" + c.Root) : c.Name)
                .Select(g => g
                    .OrderByDescending(c => c.Levels.Max(l => l.MonsterLevel))
                    .ThenBy(c => c.Levels.Max(l => l.MonsterBaseScore))
                    .ThenBy(c => c.Levels.Sum(l => l.MonsterBaseScore))
                    .ThenBy(c => c.Root)
                    .First())
                .OrderBy(c => c.Root)
                .ToList();

            _chainByBoss = new Dictionary<uint, ChainInfo>();
            foreach (var c in dedup)
                foreach (var l in c.Levels)
                    _chainByBoss[(uint)l.BossId] = c;

            _chains = dedup;
            Log.Info($"[ExBoss] Boss 链就绪 rank={RankId} 原始链={raw.Count} 去重后={dedup.Count}");
            return _chains;
        }
    }

    private static ChainInfo? FindChain(uint bossId)
    {
        Chains();
        return _chainByBoss!.TryGetValue(bossId, out var c) ? c : null;
    }

    private static BossState NewBoss(ChainInfo c) => new()
    {
        Root = c.Root,
        // 只取最高级：Current 直接指向该 Boss 链的最高难度
        Current = (uint)c.Levels[^1].BossId
    };

    private static WeekState CreateState(long week)
    {
        var st = new WeekState { Week = week, Day = Day };
        foreach (var c in Chains())
            st.Bosses[c.Root] = NewBoss(c);
        return st;
    }

    // ------------------------------------------------------------------ 取状态

    private static WeekState GetState(uint uid)
    {
        EnsureLoaded();
        lock (Gate)
        {
            var (start, _) = Bounds();
            if (!Store.TryGetValue(uid, out var st) || st.Week != start)
            {
                st = CreateState(start);
                Store[uid] = st;
                Attempts.Remove(uid);
                Persist();
            }
            else
            {
                if (st.Day != Day)
                {
                    st.Day = Day;
                    st.Used = 0;
                    Persist();
                }
                // 老存档 / 规则变化后补全缺失的 Boss 链
                bool added = false;
                foreach (var c in Chains())
                {
                    if (st.Bosses.ContainsKey(c.Root)) continue;
                    st.Bosses[c.Root] = NewBoss(c);
                    added = true;
                }
                if (added) Persist();
            }
            return st;
        }
    }

    // ------------------------------------------------------------------ 协议实现

    public static GetExBossScheduleRsp GetSchedule()
    {
        var (start, _) = Bounds();
        // 结束时间动态 = 当前时间 + 7 天（防止过期；原为本周二 04:00 起算的下周二 04:00 - 1s，剩余不足 7 天）
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return new GetExBossScheduleRsp
        {
            Retcode = GetExBossScheduleRsp.Types.Retcode.Succ,
            BeginTime = (uint)start,
            EndTime = (uint)(now + 7L * 86400),
            MinLevel = MinLevel,
            RankId = RankId,
            ScheduleId = ScheduleId
        };
    }

    public static GetExBossInfoRsp GetInfo(uint uid)
    {
        lock (Gate)
        {
            var st = GetState(uid);
            var info = new ExBossInfo
            {
                // 挑战次数锁定为 99：EnterTimes=0、CurMaxEnterTimes=99
                EnterTimes = 0u,
                ScheduleId = ScheduleId,
                NowScheduleId = ScheduleId,
                RankId = RankId,
                CurMaxEnterTimes = CurMaxEnterTimes,
                MaxSweepLevel = 0u
            };

            foreach (var c in Chains())
            {
                if (!st.Bosses.TryGetValue(c.Root, out var b)) continue;

                void Fill(ExBossIdInfo x)
                {
                    x.BossId = b.Current;
                    x.Score = b.Score;
                    x.BossTimesScore = (uint)b.Cleared.Count;
                    x.AvatarIdList.AddRange(b.Avatars);
                    x.WeaponIdList.AddRange(b.Weapons);
                    x.StigmataIdList.AddRange(b.Stigmata);
                    x.LastAvatarIdList.AddRange(b.LastTeam);
                }

                // 只填 BossIdList；8.5 proto 的 ExBossList 是另一套「Ex/解锁分」列表，
                // 两边都填会让客户端把 Boss 列表重复渲染一遍并出现 int.MaxValue 解锁分。
                var idInfo = new ExBossIdInfo();
                Fill(idInfo);
                info.BossIdList.Add(idInfo);

                foreach (var meta in c.Levels)
                {
                    info.SingleBossScoreRewardList.Add(new ExBossSingleBossScoreReward
                    {
                        BossId = (uint)meta.BossId,
                        MaxSettleScore = meta.MonsterLevel >= 6 ? b.BonusScore : 0u
                    });
                }
            }

            return new GetExBossInfoRsp
            {
                Retcode = GetExBossInfoRsp.Types.Retcode.Succ,
                BossInfo = info
            };
        }
    }

    public static ExBossStageBeginRsp Begin(PlayerInstance player, ExBossStageBeginReq req)
    {
        ExBossStageBeginRsp Fail(ExBossStageBeginRsp.Types.Retcode c) => new() { Retcode = c };

        lock (Gate)
        {
            uint uid = (uint)player.Uid;
            if (player.Data.Level < MinLevel) return Fail(ExBossStageBeginRsp.Types.Retcode.FeatureLimit);

            var chain = FindChain(req.BossId);
            if (chain == null) return Fail(ExBossStageBeginRsp.Types.Retcode.NoAvailableBoss);

            var st = GetState(uid);
            // 挑战次数锁定 99，不做次数耗尽拦截

            var ids = req.AvatarIdList.Where(x => x != 0).ToList();
            if (ids.Count != ids.Distinct().Count()) return Fail(ExBossStageBeginRsp.Types.Retcode.DupAvatar);
            if (ids.Count < 1 || ids.Count > 3) return Fail(ExBossStageBeginRsp.Types.Retcode.AvatarError);

            var owned = player.AvatarManager!.AvatarData.Avatars;
            if (ids.Any(id => !owned.Any(a => a.AvatarId == (int)id && a.Star > 0)))
                return Fail(ExBossStageBeginRsp.Types.Retcode.AvatarError);

            if (!st.Bosses.TryGetValue(chain.Root, out var boss))
            {
                boss = NewBoss(chain);
                st.Bosses[chain.Root] = boss;
            }

            if (!req.IsTraining && boss.Avatars.Union(ids).Count() > MaxLockSlots)
                return Fail(ExBossStageBeginRsp.Types.Retcode.LackLockSlot);

            var picked = owned.Where(a => ids.Contains((uint)a.AvatarId)).ToList();
            uint[] weapons = picked.Select(a => (uint)a.WeaponUniqueId).Where(x => x != 0).Distinct().ToArray();
            uint[] stigmata = picked
                .SelectMany(a => a.Stigmata.Values.Select(v => (uint)v))
                .Where(x => x != 0).Distinct().ToArray();

            Attempts[uid] = new Attempt
            {
                Week = st.Week,
                BossId = req.BossId,
                Root = chain.Root,
                Training = req.IsTraining,
                Avatars = ids.ToArray(),
                Weapons = weapons,
                Stigmata = stigmata
            };

            Log.Info($"[ExBoss] Begin uid={uid} boss={req.BossId} root={chain.Root} training={req.IsTraining} " +
                     $"avatars=[{string.Join(",", ids)}] used={st.Used}/{CurMaxEnterTimes}");

            return new ExBossStageBeginRsp
            {
                Retcode = ExBossStageBeginRsp.Types.Retcode.Succ,
                StageTransactionStr = Guid.NewGuid().ToString("N")
            };
        }
    }

    public static ExBossStageEndRsp End(uint uid, ExBossStageEndReq req)
    {
        lock (Gate)
        {
            var result = new ExBossStageEndRsp
            {
                Retcode = ExBossStageEndRsp.Types.Retcode.NotBegin,
                BossId = req.BossId,
                EndStatus = req.EndStatus
            };

            if (!Attempts.TryGetValue(uid, out var attempt) || attempt.BossId != req.BossId)
                return result;

            var st = GetState(uid);
            if (attempt.Week != st.Week)
            {
                Attempts.Remove(uid);
                result.Retcode = ExBossStageEndRsp.Types.Retcode.NotOpen;
                return result;
            }
            if (!Enum.IsDefined(typeof(StageEndStatus), req.EndStatus)) return result;

            var chain = FindChain(req.BossId);
            if (chain == null || !st.Bosses.TryGetValue(chain.Root, out var boss))
            {
                Attempts.Remove(uid);
                return result;
            }

            var meta = chain.Levels.FirstOrDefault(l => (uint)l.BossId == req.BossId);
            if (meta == null)
            {
                Attempts.Remove(uid);
                return result;
            }

            if (!attempt.Training && req.EndStatus != StageEndStatus.StageExit)
            {
                // 次数锁定 99，不扣次数、不因次数拦截
                foreach (var x in attempt.Avatars) if (!boss.Avatars.Contains(x)) boss.Avatars.Add(x);
                foreach (var x in attempt.Weapons) if (!boss.Weapons.Contains(x)) boss.Weapons.Add(x);
                foreach (var x in attempt.Stigmata) if (!boss.Stigmata.Contains(x)) boss.Stigmata.Add(x);
                boss.LastTeam = attempt.Avatars.ToList();

                if (req.EndStatus == StageEndStatus.StageWin)
                {
                    if (!boss.Cleared.Contains(req.BossId)) boss.Cleared.Add(req.BossId);

                    // 参考 7.0：分数上限 = 基础分 + 时间加成（无排期 UP 表，不再乘 1.2）
                    uint cap = (uint)Math.Max(0, meta.MonsterBaseScore + meta.ExtraTimeScore);
                    uint score = Math.Min(req.Score, cap);
                    if (meta.MonsterLevel >= 6 && score > boss.BonusScore) boss.BonusScore = score;
                    // 同一个 Boss 只保留最高分
                    if (score > boss.Score) boss.Score = score;
                    // 只取最高级：Current 始终指向链尾最高难度
                    boss.Current = (uint)chain.Levels[^1].BossId;
                }

                Persist();
                Log.Info($"[ExBoss] End uid={uid} boss={req.BossId} status={req.EndStatus} reqScore={req.Score} " +
                         $"cap={meta.MonsterBaseScore + meta.ExtraTimeScore} score={boss.Score} " +
                         $"used={st.Used}/{CurMaxEnterTimes} cleared={boss.Cleared.Count}/{chain.Levels.Count}");
            }

            Attempts.Remove(uid);
            result.Retcode = ExBossStageEndRsp.Types.Retcode.Succ;
            return result;
        }
    }

    public static GetExBossRankRsp GetRank(uint uid, uint bossId, uint rankId)
    {
        lock (Gate)
        {
            var st = GetState(uid);
            uint score;
            if (bossId == 0u || bossId >= uint.MaxValue - 1)
            {
                score = 0;
                foreach (var b in st.Bosses.Values) score += b.Score;
            }
            else
            {
                var chain = FindChain(bossId);
                score = chain != null && st.Bosses.TryGetValue(chain.Root, out var b) ? b.Score : 0u;
            }

            return new GetExBossRankRsp
            {
                Retcode = GetExBossRankRsp.Types.Retcode.Succ,
                BossId = bossId,
                RankId = rankId == 0u ? RankId : rankId,
                RankData = new RankShowData
                {
                    MyRank = score > 0u ? 1u : 0u,
                    MyRankType = 1u,
                    MyScore = score,
                    IsFeatureClosed = false
                }
            };
        }
    }

    public static ExBossSweepRsp Sweep(uint bossId)
    {
        // 8.5 资源无扫荡等级配置，MaxSweepLevel 恒为 0；真被点到时明确回 Fail，避免界面转圈
        return new ExBossSweepRsp
        {
            Retcode = ExBossSweepRsp.Types.Retcode.Fail,
            BossId = bossId
        };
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
                var raw = JsonConvert.DeserializeObject<Dictionary<string, WeekState>>(File.ReadAllText(StatePath));
                if (raw == null) return;
                int count = 0;
                foreach (var kv in raw)
                {
                    if (!uint.TryParse(kv.Key, out uint uid) || kv.Value == null) continue;
                    Store[uid] = kv.Value;
                    count++;
                }
                Log.Info($"[ExBoss] 读取状态 {Path.GetFileName(StatePath)}: {count} 个账号");
            }
            catch (Exception ex)
            {
                Log.Warn($"[ExBoss] 读取 {Path.GetFileName(StatePath)} 失败: {ex.Message}");
            }
        }
    }

    public static void Persist()
    {
        lock (FileGate)
        {
            try
            {
                var dir = Path.GetDirectoryName(StatePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var dto = Store.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value);
                File.WriteAllText(StatePath, JsonConvert.SerializeObject(dto, Formatting.Indented));
            }
            catch (Exception ex)
            {
                Log.Warn($"[ExBoss] 写入 {Path.GetFileName(StatePath)} 失败: {ex.Message}");
            }
        }
    }
}
