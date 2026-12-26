using KianaBH.Database.Player;
using KianaBH.GameServer.Game.OpenWorld;
using KianaBH.GameServer.Server.Packet.Recv.OpenWorld;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.DLC;

// 7.0apk block7_70.py / block9_70.py 对齐的后崩坏书第二章（ScDLC / DLC2）协议

[Opcode(CmdIds.GetScDLCReq)]
public class HandlerGetScDLCReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetScDLCRsp, OwOpenWorld70.BuildScDlcRsp(connection.Player));
    }
}

[Opcode(CmdIds.UpdateScDLCFeverSuiteReq)]
public class HandlerUpdateScDLCFeverSuiteReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = UpdateScDLCFeverSuiteReq.Parser.ParseFrom(data);
        var st = OwOpenWorld70.GetScDlcState(connection.Player.Data);
        uint sid = req.SuiteId == 0 ? 1u : req.SuiteId;
        var suite = st.Suites.FirstOrDefault(x => x.SuiteId == sid);
        if (suite == null)
        {
            suite = new ScDlcSuiteRecord { SuiteId = sid };
            st.Suites.Add(suite);
        }
        suite.SuiteName = string.IsNullOrEmpty(req.SuiteName) ? $"方案{sid}" : req.SuiteName;
        suite.SkillChipIdList = req.SkillChipIdList.ToList();
        OwOpenWorld70.Save(connection.Player);
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.UpdateScDLCFeverSuiteRsp,
            new UpdateScDLCFeverSuiteRsp { Retcode = UpdateScDLCFeverSuiteRsp.Types.Retcode.Succ });
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetScDLCRsp, OwOpenWorld70.BuildScDlcRsp(connection.Player));
    }
}

[Opcode(CmdIds.ActiveScDLCFeverSuiteReq)]
public class HandlerActiveScDLCFeverSuiteReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = ActiveScDLCFeverSuiteReq.Parser.ParseFrom(data);
        var st = OwOpenWorld70.GetScDlcState(connection.Player.Data);
        st.ActiveSuiteId = req.SuiteId == 0 ? 1u : req.SuiteId;
        OwOpenWorld70.Save(connection.Player);
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.ActiveScDLCFeverSuiteRsp,
            new ActiveScDLCFeverSuiteRsp { Retcode = ActiveScDLCFeverSuiteRsp.Types.Retcode.Succ });
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetScDLCRsp, OwOpenWorld70.BuildScDlcRsp(connection.Player));
    }
}

[Opcode(CmdIds.ScDLCActiveFeverAbilityReq)]
public class HandlerScDLCActiveFeverAbilityReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = ScDLCActiveFeverAbilityReq.Parser.ParseFrom(data);
        var st = OwOpenWorld70.GetScDlcState(connection.Player.Data);
        st.ActiveAbilityGroups = req.AbilityGroupIdList.Where(g => g is >= 1 and <= 4).Take(2).ToList();
        OwOpenWorld70.Save(connection.Player);
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.ScDLCActiveFeverAbilityRsp,
            new ScDLCActiveFeverAbilityRsp { Retcode = ScDLCActiveFeverAbilityRsp.Types.Retcode.Succ });
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetScDLCRsp, OwOpenWorld70.BuildScDlcRsp(connection.Player));
    }
}

[Opcode(CmdIds.EquipScDLCAvatarTalentReq)]
public class HandlerEquipScDLCAvatarTalentReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = EquipScDLCAvatarTalentReq.Parser.ParseFrom(data);
        var st = OwOpenWorld70.GetScDlcState(connection.Player.Data);
        var av = st.Avatars.FirstOrDefault(x => x.AvatarId == req.AvatarId);
        if (av != null)
        {
            av.Equipped = req.EquipTalentList.ToList();
            OwOpenWorld70.Save(connection.Player);
        }
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.EquipScDLCAvatarTalentRsp,
            new EquipScDLCAvatarTalentRsp { Retcode = EquipScDLCAvatarTalentRsp.Types.Retcode.Succ });
    }
}

[Opcode(CmdIds.LevelUpScDLCAvatarReq)]
public class HandlerLevelUpScDLCAvatarReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = LevelUpScDLCAvatarReq.Parser.ParseFrom(data);
        var st = OwOpenWorld70.GetScDlcState(connection.Player.Data);
        var av = st.Avatars.FirstOrDefault(x => x.AvatarId == req.AvatarId);
        if (av != null && av.Level < 90)
        {
            av.Level++;
            OwOpenWorld70.Save(connection.Player);
        }
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.LevelUpScDLCAvatarRsp,
            new LevelUpScDLCAvatarRsp { Retcode = LevelUpScDLCAvatarRsp.Types.Retcode.Succ });
    }
}

[Opcode(CmdIds.LevelUpScDLCTalentReq)]
public class HandlerLevelUpScDLCTalentReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = LevelUpScDLCTalentReq.Parser.ParseFrom(data);
        var st = OwOpenWorld70.GetScDlcState(connection.Player.Data);
        var av = st.Avatars.FirstOrDefault(x => x.AvatarId == req.AvatarId);
        var t = av?.Talents.FirstOrDefault(x => x.TalentId == req.TalentId);
        if (t != null && t.TalentLevel < 5)
        {
            t.TalentLevel++;
            OwOpenWorld70.Save(connection.Player);
        }
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.LevelUpScDLCTalentRsp,
            new LevelUpScDLCTalentRsp { Retcode = LevelUpScDLCTalentRsp.Types.Retcode.Succ });
    }
}

[Opcode(CmdIds.GetScDLCTowerReq)]
public class HandlerGetScDLCTowerReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var st = OwOpenWorld70.GetScDlcState(connection.Player.Data);
        var sched = OwOpenWorld70.Config.ScDlcTowerSchedule;
        uint maxFloor = sched.MaxFloor == 0 ? 43u : sched.MaxFloor;
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetScDLCTowerRsp,
            new GetScDLCTowerRsp
            {
                Retcode = GetScDLCTowerRsp.Types.Retcode.Succ,
                ScheduleId = sched.Id == 0 ? 254u : sched.Id,
                CurFloor = st.TowerCurFloor,
                MaxFloor = maxFloor,
                MaxScore = st.TowerMaxScore,
                AvatarReviveTimes = 0,
                ScDlcFeverScore = 0,
                ScDlcClimaxScore = 0,
                MaxCanSweepFloor = st.TowerCurFloor
            });
    }
}

[Opcode(CmdIds.ScDLCTowerStageBeginReq)]
public class HandlerScDLCTowerStageBeginReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var st = OwOpenWorld70.GetScDlcState(connection.Player.Data);
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.ScDLCTowerStageBeginRsp,
            new ScDLCTowerStageBeginRsp { Retcode = ScDLCTowerStageBeginRsp.Types.Retcode.Succ, CurFloor = st.TowerCurFloor + 1 });
    }
}

[Opcode(CmdIds.ScDLCTowerStageEndReq)]
public class HandlerScDLCTowerStageEndReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = ScDLCTowerStageEndReq.Parser.ParseFrom(data);
        var st = OwOpenWorld70.GetScDlcState(connection.Player.Data);
        uint maxFloor = OwOpenWorld70.Config.ScDlcTowerSchedule.MaxFloor;
        if (maxFloor == 0) maxFloor = 43;
        uint floor = req.Floor != 0 ? req.Floor : st.TowerCurFloor + 1;
        if (req.EndStatus == StageEndStatus.StageWin)
        {
            st.TowerCurFloor = Math.Min(maxFloor, Math.Max(st.TowerCurFloor, floor));
            st.TowerMaxScore = Math.Max(st.TowerMaxScore, req.Score);
            OwOpenWorld70.Save(connection.Player);
        }
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.ScDLCTowerStageEndRsp,
            new ScDLCTowerStageEndRsp
            {
                Retcode = ScDLCTowerStageEndRsp.Types.Retcode.Succ,
                RewardData = new RewardData(),
                Score = req.Score,
                Floor = st.TowerCurFloor,
                SettleFloor = floor
            });
    }
}

[Opcode(CmdIds.GetScDLCTowerRankReq)]
public class HandlerGetScDLCTowerRankReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetScDLCTowerRankRsp,
            new GetScDLCTowerRankRsp { Retcode = GetScDLCTowerRankRsp.Types.Retcode.Succ, RankPercent = 0, Rank = 1 });
    }
}

[Opcode(CmdIds.ScDLCSweepTowerReq)]
public class HandlerScDLCSweepTowerReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.ScDLCSweepTowerRsp,
            new ScDLCSweepTowerRsp { Retcode = ScDLCSweepTowerRsp.Types.Retcode.Succ });
    }
}

// ---- 后崩坏书第二章：剧情 / 每日委托 / 挑战奖励 / 支援 / 复活等补齐（7.0apk 只做回显；不阻塞界面流程） ----

[Opcode(CmdIds.FinishScDLCPlotReq)]
public class HandlerFinishScDLCPlotReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = FinishScDLCPlotReq.Parser.ParseFrom(data);
        OwOpenWorldProtocol.Log.Info($"[ScDLC] FinishScDLCPlotReq id={req.Id} -> Succ");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.FinishScDLCPlotRsp,
            new FinishScDLCPlotRsp { Retcode = FinishScDLCPlotRsp.Types.Retcode.Succ });
    }
}

[Opcode(CmdIds.GetScDLCSelectDailyQuestReq)]
public class HandlerGetScDLCSelectDailyQuestReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetScDLCSelectDailyQuestRsp,
            new GetScDLCSelectDailyQuestRsp { Retcode = GetScDLCSelectDailyQuestRsp.Types.Retcode.Succ });
    }
}

[Opcode(CmdIds.RefreshScDLCDailyQuestReq)]
public class HandlerRefreshScDLCDailyQuestReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.RefreshScDLCDailyQuestRsp,
            new RefreshScDLCDailyQuestRsp { Retcode = RefreshScDLCDailyQuestRsp.Types.Retcode.Succ });
    }
}

[Opcode(CmdIds.AcceptScDLCDailyQuestReq)]
public class HandlerAcceptScDLCDailyQuestReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = AcceptScDLCDailyQuestReq.Parser.ParseFrom(data);
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.AcceptScDLCDailyQuestRsp,
            new AcceptScDLCDailyQuestRsp
            {
                Retcode = AcceptScDLCDailyQuestRsp.Types.Retcode.Succ,
                Quest = new OpenworldQuest { Id = req.QuestId, Status = OpenworldQuestStatus.OpenworldQuestDoing }
            });
    }
}

[Opcode(CmdIds.FinishScDLCDailyQuestReq)]
public class HandlerFinishScDLCDailyQuestReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = FinishScDLCDailyQuestReq.Parser.ParseFrom(data);
        var rsp = new FinishScDLCDailyQuestRsp
        {
            Retcode = FinishScDLCDailyQuestRsp.Types.Retcode.Succ,
            QuestId = req.QuestId,
            CostTime = req.CostTime
        };
        rsp.FinishChallengeList.AddRange(req.FinishChallengeList);
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.FinishScDLCDailyQuestRsp, rsp);
    }
}

[Opcode(CmdIds.TakeScDLCDailyQuestRewardReq)]
public class HandlerTakeScDLCDailyQuestRewardReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = TakeScDLCDailyQuestRewardReq.Parser.ParseFrom(data);
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.TakeScDLCDailyQuestRewardRsp,
            new TakeScDLCDailyQuestRewardRsp
            {
                Retcode = TakeScDLCDailyQuestRewardRsp.Types.Retcode.Succ,
                QuestId = req.QuestId,
                RewardData = new RewardData()
            });
    }
}

[Opcode(CmdIds.TakeScDLCChallengeRewardReq)]
public class HandlerTakeScDLCChallengeRewardReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.TakeScDLCChallengeRewardRsp,
            new TakeScDLCChallengeRewardRsp { Retcode = TakeScDLCChallengeRewardRsp.Types.Retcode.Succ });
    }
}

[Opcode(CmdIds.ModifyScDLCNameReq)]
public class HandlerModifyScDLCNameReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = ModifyScDLCNameReq.Parser.ParseFrom(data);
        if (!string.IsNullOrWhiteSpace(req.Name))
        {
            connection.Player.Data.Name = req.Name.Trim();
            OwOpenWorld70.Save(connection.Player);
        }
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.ModifyScDLCNameRsp,
            new ModifyScDLCNameRsp { Retcode = ModifyScDLCNameRsp.Types.Retcode.Succ });
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetScDLCRsp, OwOpenWorld70.BuildScDlcRsp(connection.Player));
    }
}

[Opcode(CmdIds.AddScDLCSupportNPCExpReq)]
public class HandlerAddScDLCSupportNPCExpReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.AddScDLCSupportNPCExpRsp,
            new AddScDLCSupportNPCExpRsp { Retcode = AddScDLCSupportNPCExpRsp.Types.Retcode.Succ });
    }
}

[Opcode(CmdIds.ScDLCReviveAvatarReq)]
public class HandlerScDLCReviveAvatarReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.ScDLCReviveAvatarRsp,
            new ScDLCReviveAvatarRsp { Retcode = ScDLCReviveAvatarRsp.Types.Retcode.Succ });
    }
}

[Opcode(CmdIds.ScDLCTowerReviveAvatarReq)]
public class HandlerScDLCTowerReviveAvatarReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.ScDLCTowerReviveAvatarRsp,
            new ScDLCTowerReviveAvatarRsp
            {
                Retcode = ScDLCTowerReviveAvatarRsp.Types.Retcode.Succ,
                ReviveTimes = 0
            });
    }
}
