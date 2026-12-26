using KianaBH.GameServer.Game.Abyss;
using KianaBH.Proto;
using KianaBH.Util;
using KianaBH.Util.Extensions;

namespace KianaBH.GameServer.Server.Packet.Recv.OpenWorld;

[Opcode(CmdIds.UseOpenworldEndlessItemReq)]
public class HandlerUseOpenworldEndlessItemReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = UseOpenworldEndlessItemReq.Parser.ParseFrom(data);
        var pd = connection.Player.Data;
        int type = OwEndlessProtocol.SelectedOldType;

        var result = OwEndlessItems.Use(pd.Uid, type, req.ItemId, req.ItemNum, req.TargetUid);
        var rsp = new UseOpenworldEndlessItemRsp
        {
            Retcode = result.Code,
            ItemId = result.ItemId,
            BattleId = result.BattleId,
            TargetId = result.TargetId,
            NewInvasionId = result.NewInvasionId
        };

        var state = OwEndlessItems.Get(pd.Uid, type);
        lock (state.Gate)
        {
            state.PurgeEffects();
            foreach (var kv in state.Effects)
                if (kv.Value != 0u)
                    rsp.EffectItemList.Add(new OpenworldEndlessItem { ItemId = kv.Key, Num = kv.Value });
        }

        await OwEndlessProtocol.SendProto(connection, CmdIds.UseOpenworldEndlessItemRsp, rsp);
        await OwEndlessProtocol.SendProto(connection, CmdIds.OpenworldEndlessItemUpdateNotify, OwEndlessItems.BuildNotify(state));

        OwEndlessProtocol.Log.Info($"[Abyss] UseItemRsp uid={pd.Uid} type={type} item={req.ItemId} " +
                                   $"num={req.ItemNum} target={req.TargetUid} retcode={(int)result.Code} " +
                                   $"battle={result.BattleId} effect={rsp.EffectItemList.Count}");
    }
}

[Opcode(CmdIds.TriggerOpenworldEndlessTrapReq)]
public class HandlerTriggerOpenworldEndlessTrapReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = TriggerOpenworldEndlessTrapReq.Parser.ParseFrom(data);
        int type = OwEndlessProtocol.SelectedOldType;
        bool ok = OwEndlessItems.TriggerTrap(connection.Player.Data.Uid, type, req.UniqueId, req.ItemId);

        await OwEndlessProtocol.SendProto(connection, CmdIds.TriggerOpenworldEndlessTrapRsp,
            new TriggerOpenworldEndlessTrapRsp
            {
                Retcode = ok
                    ? TriggerOpenworldEndlessTrapRsp.Types.Retcode.Succ
                    : TriggerOpenworldEndlessTrapRsp.Types.Retcode.Fail
            });
    }
}

[Opcode(CmdIds.OpenworldEndlessChangeAvatarReq)]
public class HandlerOpenworldEndlessChangeAvatarReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = OpenworldEndlessChangeAvatarReq.Parser.ParseFrom(data);
        OwEndlessProtocol.Log.Info($"[Abyss] ChangeAvatar avatars=[{string.Join(",", req.AvatarIdList)}]");
        await OwEndlessProtocol.SendProto(connection, CmdIds.OpenworldEndlessChangeAvatarRsp,
            new OpenworldEndlessChangeAvatarRsp { Retcode = OpenworldEndlessChangeAvatarRsp.Types.Retcode.Succ });
    }
}

[Opcode(CmdIds.ReportOpenworldEndlessDataReq)]
public class HandlerReportOpenworldEndlessDataReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = ReportOpenworldEndlessDataReq.Parser.ParseFrom(data);
        if (connection.Player != null && req.Battle != null && req.Battle.BattleId != 0u)
        {
            // 对齐 7.0：按 battle_id 保存组内小关卡 scene_gear，供 GetOpenworldEndlessStageInnerDataRsp 回传
            int type = OwEndlessProtocol.SelectedOldType;
            var state = OwEndlessState.Get(connection.Player.Data.Uid, type);
            lock (state.Gate)
            {
                state.BattleGear[req.Battle.BattleId] = req.Battle.SceneGear;
            }
            OwEndlessState.Persist();
        }
        OwEndlessProtocol.Log.Info($"[Abyss] ReportData type={(int)req.Type} battle={req.Battle?.BattleId ?? 0u} gear={req.Battle?.SceneGear ?? 0u} invasion={req.Invasion != null}");
        await OwEndlessProtocol.SendProto(connection, CmdIds.ReportOpenworldEndlessDataRsp,
            new ReportOpenworldEndlessDataRsp { Retcode = ReportOpenworldEndlessDataRsp.Types.Retcode.Succ });
    }
}

[Opcode(CmdIds.FinishOpenworldEndlessInvasionMonsterReq)]
public class HandlerFinishOpenworldEndlessInvasionMonsterReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = FinishOpenworldEndlessInvasionMonsterReq.Parser.ParseFrom(data);
        var pd = connection.Player.Data;
        int type = OwEndlessProtocol.SelectedOldType;
        uint score = 0u;
        var state = OwEndlessState.Find(pd.Uid, type);
        if (state != null)
        {
            lock (state.Gate) score = state.Score;
        }

        OwEndlessProtocol.Log.Info($"[Abyss] FinishInvasion id={req.Id} battle={req.BattleId} score={score}");
        await OwEndlessProtocol.SendProto(connection, CmdIds.FinishOpenworldEndlessInvasionMonsterRsp,
            new FinishOpenworldEndlessInvasionMonsterRsp
            {
                Retcode = FinishOpenworldEndlessInvasionMonsterRsp.Types.Retcode.Succ,
                Id = req.Id,
                BattleId = req.BattleId,
                TransactionStr = req.TransactionStr,
                Score = score,
                SubScore = 0u
            });
    }
}

[Opcode(CmdIds.GetOpenworldEndlessPlayerWarInfoReq)]
public class HandlerGetOpenworldEndlessPlayerWarInfoReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = GetOpenworldEndlessPlayerWarInfoReq.Parser.ParseFrom(data);
        OwEndlessProtocol.Log.Info($"[Abyss] PlayerWarInfo target={req.TargetUid}");
        await OwEndlessProtocol.SendProto(connection, CmdIds.GetOpenworldEndlessPlayerWarInfoRsp,
            new GetOpenworldEndlessPlayerWarInfoRsp
            {
                Retcode = GetOpenworldEndlessPlayerWarInfoRsp.Types.Retcode.Succ,
                TargetUid = req.TargetUid
            });
    }
}

[Opcode(CmdIds.GetOpenworldEndlessTopGroupReq)]
public class HandlerGetOpenworldEndlessTopGroupReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = GetOpenworldEndlessTopGroupReq.Parser.ParseFrom(data);
        var pd = connection.Player.Data;
        int type = OwEndlessProtocol.ResolveOldAbyssType(req.Type, OwEndlessProtocol.SelectedOldType);
        var (state, _) = OwEndlessState.Ensure(pd.Uid, type);
        var group = OwEndlessConfig.ResolveGroup(type, OwEndlessConfig.DefaultGroupLevel(type));

        uint score, maxScore, groupLevel;
        lock (state.Gate)
        {
            score = state.Score;
            maxScore = state.MaxScore;
            groupLevel = state.GroupLevel != 0u ? state.GroupLevel : (uint)group.GroupLevel;
        }

        var rsp = new GetOpenworldEndlessTopGroupRsp
        {
            Retcode = GetOpenworldEndlessTopGroupRsp.Types.Retcode.Succ,
            Type = (EndlessType)type,
            HardLevel = (uint)group.GroupHardLevel
        };
        rsp.EndlessDataList.Add(new OpenworldEndlessPlayer
        {
            Uid = (uint)pd.Uid,
            Score = score,
            MaxScore = Math.Max(score, maxScore),
            ScoreTime = (uint)Extensions.GetUnixSec(),
            GroupLevel = groupLevel
        });
        rsp.BriefDataList.Add(new PlayerFriendBriefData
        {
            Uid = (uint)pd.Uid,
            Nickname = pd.Name ?? "",
            AvatarId = (uint)(pd.AssistantAvatarId != 0 ? pd.AssistantAvatarId : 101),
            Level = (uint)pd.Level,
            OnlineStatus = 1u
        });

        OwEndlessProtocol.Log.Info($"[Abyss] TopGroup type={type} score={score} groupLevel={groupLevel} hard={group.GroupHardLevel}");
        await OwEndlessProtocol.SendProto(connection, CmdIds.GetOpenworldEndlessTopGroupRsp, rsp);
    }
}

[Opcode(CmdIds.EndlessSelectTypeReq)]
public class HandlerEndlessSelectTypeReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = EndlessSelectTypeReq.Parser.ParseFrom(data);
        int v = (int)req.EndlessType;
        if (v >= OwEndlessConfig.TypeNormal && v <= OwEndlessConfig.TypeFront)
        {
            OwEndlessConfig.SelectedType = v;
            OwTuning.SaveSelectedType((uint)v);   // 参考 7.0：写回 abyss_ow.json，重启保留
        }
        OwEndlessProtocol.Log.Info($"[Abyss] SelectType type={v} level={req.Level} -> selected={OwEndlessConfig.SelectedType}");
        await OwEndlessProtocol.SendProto(connection, CmdIds.EndlessSelectTypeRsp,
            new EndlessSelectTypeRsp
            {
                Retcode = EndlessSelectTypeRsp.Types.Retcode.Succ,
                EndlessType = req.EndlessType
            });
    }
}

[Opcode(CmdIds.GetLastEndlessRewardDataReq)]
public class HandlerGetLastEndlessRewardDataReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var pd = connection.Player.Data;
        int type = OwEndlessProtocol.SelectedOldType;
        var group = OwEndlessConfig.ResolveGroup(type, OwEndlessConfig.DefaultGroupLevel(type));
        uint score = 0u;
        var state = OwEndlessState.Find(pd.Uid, type);
        if (state != null)
        {
            lock (state.Gate) score = state.Score;
        }

        await OwEndlessProtocol.SendProto(connection, CmdIds.GetLastEndlessRewardDataRsp,
            new GetLastEndlessRewardDataRsp
            {
                Retcode = GetLastEndlessRewardDataRsp.Types.Retcode.Succ,
                BeginTime = 0u,
                GroupLevel = (uint)group.GroupLevel,
                CurGroupLevel = (uint)group.GroupLevel,
                Rank = 0u,
                ProgressOrScore = score,
                RewardType = (EndlessRewardType)2,
                RewardId = 0u,
                Type = (uint)type
            });
    }
}

[Opcode(CmdIds.TakeEndlessBaseRewardReq)]
public class HandlerTakeEndlessBaseRewardReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = TakeEndlessBaseRewardReq.Parser.ParseFrom(data);
        int type = OwEndlessProtocol.ResolveOldAbyssType(req.Type, OwEndlessProtocol.SelectedOldType);
        OwEndlessProtocol.Log.Info($"[Abyss] TakeBaseReward type={type}");
        await OwEndlessProtocol.SendProto(connection, CmdIds.TakeEndlessBaseRewardRsp,
            new TakeEndlessBaseRewardRsp
            {
                Retcode = TakeEndlessBaseRewardRsp.Types.Retcode.Succ,
                RewardProgress = 0u,
                Type = (EndlessType)type
            });
    }
}

/// <summary>4540 —— 旧深渊地图内单场战斗开始（纯上报 Notify，不回包；照抄 7.0 只记日志）。</summary>
[Opcode(CmdIds.OpenworldFightBeginNotify)]
public class HandlerOpenworldFightBeginNotify : Handler
{
    public override Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = OpenworldFightBeginNotify.Parser.ParseFrom(data);
        OwEndlessProtocol.Log.Info($"[Abyss] FightBegin map={req.MapId} area={req.AreaId} " +
                                   $"stage={(int)req.StageType} sub={req.SubAreaName} monster={req.MonsterName}");
        return Task.CompletedTask;
    }
}

/// <summary>4541 —— 旧深渊地图内单场战斗结束（纯上报 Notify，不回包；照抄 7.0 只记日志）。</summary>
[Opcode(CmdIds.OpenworldFightEndNotify)]
public class HandlerOpenworldFightEndNotify : Handler
{
    public override Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = OpenworldFightEndNotify.Parser.ParseFrom(data);
        OwEndlessProtocol.Log.Info($"[Abyss] FightEnd map={req.MapId} area={req.AreaId} " +
                                   $"stage={(int)req.StageType} sub={req.SubAreaName} status={(int)req.FightEndStatus} " +
                                   $"revive={req.ReviveTimes} cost={req.CostTime} kill={req.MonsterKillInfo}");
        return Task.CompletedTask;
    }
}
