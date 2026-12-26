using KianaBH.GameServer.Game;
using KianaBH.GameServer.Game.Abyss;
using KianaBH.GameServer.Game.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;
using KianaBH.Util;
using KianaBH.Util.Extensions;

namespace KianaBH.GameServer.Server.Packet.Send.OpenWorld;

public class PacketGetOpenworldEndlessDataRsp : BasePacket
{
    private static readonly Logger Log = new("Abyss");

    public PacketGetOpenworldEndlessDataRsp(PlayerInstance player, EndlessType reqType, uint level)
        : base(CmdIds.GetOpenworldEndlessDataRsp)
    {
        SetData(Build(player, reqType, level));
    }

    public static GetOpenworldEndlessDataRsp Build(PlayerInstance player, EndlessType reqType, uint level)
    {
        var data = player.Data;
        int type = (int)reqType;
        if (type == OwEndlessConfig.TypeNone)
        {
            // 对齐 7.0：请求未带 type 时跟随当前选择（量子/迪拉克），而不是固定回退迪拉克
            int sel = OwEndlessConfig.SelectedType;
            type = sel == OwEndlessConfig.TypeOpenworld || sel == OwEndlessConfig.TypeQuantum
                ? sel
                : OwEndlessConfig.TypeOpenworld;
        }

        uint uid = (uint)data.Uid;
        string nick = string.IsNullOrEmpty(data.Name) ? data.Name ?? "" : data.Name!;
        uint avatarId = (uint)(data.AssistantAvatarId != 0 ? data.AssistantAvatarId : 101);
        uint headId = (uint)data.HeadIcon;
        uint frameId = (uint)data.HeadFrame;

        // 非旧深渊（超弦/贪婪等）：保持最小合法应答，不触碰它们各自的状态。
        if (!OwEndlessConfig.IsOldAbyss((uint)type))
        {
            return new GetOpenworldEndlessDataRsp
            {
                Retcode = GetOpenworldEndlessDataRsp.Types.Retcode.Succ,
                Type = (EndlessType)type,
                GroupId = 1u,
                BeginTime = OwEndlessConfig.PeriodBegin,
                EndTime = OwEndlessConfig.PeriodEnd,
                CloseTime = OwEndlessConfig.PeriodClose,
                RandomSeed = 1u,
                HardLevel = level
            };
        }

        var group = OwEndlessConfig.ResolveGroup(type, OwEndlessConfig.DefaultGroupLevel(type));
        int topLevel = OwEndlessConfig.LadderTop(type, group.PlayerGroup);
        uint topNum = group.MaxCapacity > 0 ? (uint)group.MaxCapacity : 20u;
        uint promoteNum = group.PromoteRank > 0 ? (uint)group.PromoteRank : 7u;
        uint hardOut = OwEndlessConfig.EffectiveHardLevel(type, (uint)group.GroupHardLevel);
        uint battleHard = OwEndlessConfig.BattleHardLevel(type, (uint)group.GroupHardLevel);
        uint battleConfigId = OwEndlessConfig.ResolveRequestedBattleConfigId(type, battleHard, group.GroupLevel);
        var battleCfg = OwEndlessConfig.BattleConfig(battleConfigId);
        var splits = OwEndlessConfig.SplitBattles(type, battleConfigId);

        var state = OwEndlessState.Get(data.Uid, type);
        uint stateScore, stateMaxScore, stateProgress, stateGroup, stateGroupLevel;
        uint[] stateFinished;
        Dictionary<uint, uint> progressSnap, partialSnap, bonusSnap;
        lock (state.Gate)
        {
            state.Align(type, battleConfigId, splits);
            state.GroupLevel = (uint)group.GroupLevel;
            stateScore = state.Score;
            stateMaxScore = state.MaxScore;
            stateProgress = state.MonsterProgress;
            stateGroup = state.CurGroupId;
            // 当前组进度：量子残余进度优先，其次按组保存的进度；已完成组按 10000
            if (stateGroup != 0u)
            {
                if (state.PartialProgress.TryGetValue(stateGroup, out uint pp)) stateProgress = pp;
                else if (state.GroupProgress.TryGetValue(stateGroup, out uint saved)) stateProgress = saved;
                else if (state.FinishedGroups.Contains(stateGroup)) stateProgress = 10000u;
            }
            stateGroupLevel = state.GroupLevel;
            stateFinished = state.FinishedGroups.ToArray();
            progressSnap = new Dictionary<uint, uint>(state.GroupProgress);
            partialSnap = new Dictionary<uint, uint>(state.PartialProgress);
            bonusSnap = new Dictionary<uint, uint>(state.GroupBonus);
        }

        // 额外分口径（对齐 7.0）：最终 Boss 未完成 → 满额潜在额外分；已完成 → 各 Boss 组实际额外分合计；
        // 量子奇点若合计为 0 回退满额（防客户端 300/0 除零）
        uint groupExtra = group.ExtraScore > 0 ? (uint)group.ExtraScore : 1000u;
        uint bossExtra;
        var bossSplits = splits.Where(s => s.IsBoss).ToArray();
        if (bossSplits.Length == 0)
        {
            bossExtra = groupExtra;
        }
        else
        {
            uint finalBoss = OwEndlessConfig.ReportedGroupId(type, battleConfigId, bossSplits[^1]);
            if (!stateFinished.Contains(finalBoss))
            {
                bossExtra = groupExtra;
            }
            else
            {
                uint sum = 0u;
                foreach (var bs in bossSplits)
                {
                    uint rid = OwEndlessConfig.ReportedGroupId(type, battleConfigId, bs);
                    if (bonusSnap.TryGetValue(rid, out uint b)) sum += b;
                }
                if (type == OwEndlessConfig.TypeQuantum && sum == 0u) sum = groupExtra;
                bossExtra = sum;
            }
        }

        var rsp = new GetOpenworldEndlessDataRsp
        {
            Retcode = GetOpenworldEndlessDataRsp.Types.Retcode.Succ,
            Type = (EndlessType)type,
            GroupId = 1u,
            GroupLevel = stateGroupLevel != 0u ? stateGroupLevel : (uint)group.GroupLevel,
            BeginTime = OwEndlessConfig.PeriodBegin,
            EndTime = OwEndlessConfig.PeriodEnd,
            CloseTime = OwEndlessConfig.PeriodClose,
            RandomSeed = (uint)((((long)uid * 2654435761L) ^ battleConfigId) & 0x7fffffffL),
            BattleConfigId = battleConfigId,
            HardLevel = hardOut,
            BossExtraScore = bossExtra,
            CurTopGroupLevel = (uint)topLevel,
            TopGroupPlayerNum = topNum,
            TopGroupPromoteUnlockPlayerNum = promoteNum,
            InvasionId = OwEndlessConfig.InvasionId,
            IsJustJoin = 0u
        };

        // 分组名单 + brief（对齐 7.0：只回自己一条，不再编造 20 人假排行）
        uint now = (uint)Extensions.GetUnixSec();
        rsp.EndlessDataList.Add(new OpenworldEndlessPlayer
        {
            Uid = uid,
            Score = stateScore,
            MaxScore = Math.Max(stateScore, stateMaxScore),
            ScoreTime = now,
            GroupLevel = rsp.GroupLevel,
            RewardProgress = 0u,
            UnfinishedMonsterMaxProgress = 0u,
            GreedyMaxFinishFloor = 0u
        });
        rsp.BriefDataList.Add(new PlayerFriendBriefData
        {
            Uid = uid,
            Nickname = nick,
            Level = (uint)data.Level,
            AvatarId = avatarId,
            CustomHeadId = headId,
            FrameId = frameId,
            MpLevel = 0u,
            OnlineStatus = 1u
        });

        if (type == OwEndlessConfig.TypeQuantum)
        {
            rsp.QuantumEndless = new QuantumEndless
            {
                CurMonsterGroup = stateGroup,
                MonsterProgress = stateProgress,
                FinishMonsterNum = (uint)stateFinished.Length
            };
        }
        else if (type == OwEndlessConfig.TypeGreedy)
        {
            rsp.GreedyEndless = new GreedyEndless
            {
                IsNeedEnroll = false,
                FloorConfigId = 0u,
                RewardConfigId = 0u,
                CurFloor = 0u,
                MaxFinishFloor = 0u
            };
        }

        foreach (uint gid in stateFinished) rsp.FinishMonsterGroupList.Add(gid);
        foreach (var grp in OwEndlessState.BuildGroupList(type, battleConfigId, stateGroup, stateProgress, stateFinished, forceCurrentPlayable: true, progressSnap, partialSnap))
            rsp.MonsterGroupList.Add(grp);

        var items = OwEndlessItems.Get(data.Uid, type);
        OwEndlessItems.FillMainRsp(items, rsp);

        Log.Info($"[Abyss] DataRsp type={type} level={level} group={group.GroupLevel} " +
                 $"battleCfg={battleConfigId} configType={battleCfg?.EndlessConfigType ?? -1} " +
                 $"areas={battleCfg?.AreaIDList?.Length ?? 0} hard={hardOut} top={topLevel} " +
                 $"score={stateScore} curGroup={stateGroup} progress={stateProgress} " +
                 $"finished={stateFinished.Length}/{splits.Length} groups={rsp.MonsterGroupList.Count} " +
                 $"roster={rsp.EndlessDataList.Count} items={rsp.ItemList.Count} traps={rsp.TrapItemShowIdList.Count} " +
                 $"uid={uid} nick={nick}");
        return rsp;
    }
}
