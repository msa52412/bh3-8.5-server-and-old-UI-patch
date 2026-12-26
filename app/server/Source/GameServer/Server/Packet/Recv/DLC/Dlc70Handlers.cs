using KianaBH.Database.Player;
using KianaBH.GameServer.Game.OpenWorld;
using KianaBH.GameServer.Server.Packet.Recv.OpenWorld;
using KianaBH.GameServer.Server.Packet.Send.DLC;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.DLC;

// 7.0apk block9_70.py 对齐的后崩坏书（APHO1 / DLC）补充协议

[Opcode(CmdIds.EquipDLCAvatarTalentReq)]
public class HandlerEquipDLCAvatarTalentReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = EquipDLCAvatarTalentReq.Parser.ParseFrom(data);
        var st = OwOpenWorld70.GetDlcState(connection.Player.Data);
        var av = st.Avatars.FirstOrDefault(x => x.AvatarId == req.AvatarId);
        bool ok = av != null && req.EquipTalentList.All(id => id == 0 || av.Talents.Any(t => t.TalentId == id));
        if (ok)
        {
            av!.Equipped = req.EquipTalentList.Where(id => id != 0).ToList();
            OwOpenWorld70.Save(connection.Player);
        }
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.EquipDLCAvatarTalentRsp,
            new EquipDLCAvatarTalentRsp { Retcode = ok ? EquipDLCAvatarTalentRsp.Types.Retcode.Succ : EquipDLCAvatarTalentRsp.Types.Retcode.Fail });
        if (ok) await connection.SendPacket(new PacketGetDLCAvatarRsp(connection.Player));
    }
}

[Opcode(CmdIds.SwitchDLCAvatarTalentReq)]
public class HandlerSwitchDLCAvatarTalentReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = SwitchDLCAvatarTalentReq.Parser.ParseFrom(data);
        bool ok = OwOpenWorld70.DlcSwitchTalent(connection.Player.Data, req.AvatarId, req.TalentId);
        if (ok) OwOpenWorld70.Save(connection.Player);
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.SwitchDLCAvatarTalentRsp,
            new SwitchDLCAvatarTalentRsp { Retcode = ok ? SwitchDLCAvatarTalentRsp.Types.Retcode.Succ : SwitchDLCAvatarTalentRsp.Types.Retcode.Fail });
        if (ok) await connection.SendPacket(new PacketGetDLCAvatarRsp(connection.Player));
    }
}

[Opcode(CmdIds.LevelUpDLCAvatarTalentReq)]
public class HandlerLevelUpDLCAvatarTalentReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = LevelUpDLCAvatarTalentReq.Parser.ParseFrom(data);
        var st = OwOpenWorld70.GetDlcState(connection.Player.Data);
        bool ok = false;
        foreach (var av in st.Avatars)
        {
            var t = av.Talents.FirstOrDefault(x => x.TalentId == req.TalentId);
            if (t == null) continue;
            if (req.TargetLevel > t.Level)
            {
                t.Level = req.TargetLevel;
                ok = true;
                OwOpenWorld70.Save(connection.Player);
            }
            break;
        }
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.LevelUpDLCAvatarTalentRsp,
            new LevelUpDLCAvatarTalentRsp
            {
                Retcode = ok ? LevelUpDLCAvatarTalentRsp.Types.Retcode.Succ : LevelUpDLCAvatarTalentRsp.Types.Retcode.Fail,
                TalentId = req.TalentId
            });
        if (ok) await connection.SendPacket(new PacketGetDLCAvatarRsp(connection.Player));
    }
}

[Opcode(CmdIds.DLCTowerStageBeginReq)]
public class HandlerDLCTowerStageBeginReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var st = OwOpenWorld70.GetDlcState(connection.Player.Data);
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.DLCTowerStageBeginRsp,
            new DLCTowerStageBeginRsp { Retcode = DLCTowerStageBeginRsp.Types.Retcode.Succ, Progress = st.TowerProgress });
    }
}

[Opcode(CmdIds.DLCTowerStageEndReq)]
public class HandlerDLCTowerStageEndReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = DLCTowerStageEndReq.Parser.ParseFrom(data);
        var st = OwOpenWorld70.GetDlcState(connection.Player.Data);
        uint maxFloor = OwOpenWorld70.Config.DlcTowerSchedule.MaxFloor;
        if (maxFloor == 0) maxFloor = 23;
        uint floor = req.Progress != 0 ? req.Progress : st.TowerProgress + 1;
        int score = Math.Max(1000, 10000 - (int)req.StagePassTime * 10);
        bool isNew = false;
        if (req.EndStatus == StageEndStatus.StageWin)
        {
            if (floor > st.TowerProgress) st.TowerProgress = Math.Min(maxFloor, floor);
            if (st.TowerProgress > st.TowerMaxProgress) st.TowerMaxProgress = st.TowerProgress;
            var prev = st.TowerFloorScores.FirstOrDefault(x => x.Floor == floor);
            if (prev == null)
            {
                st.TowerFloorScores.Add(new DlcFloorScoreRecord { Floor = floor, MaxScore = (uint)score });
                isNew = true;
            }
            else if (score > prev.MaxScore)
            {
                prev.MaxScore = (uint)score;
                isNew = true;
            }
            OwOpenWorld70.Save(connection.Player);
        }
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.DLCTowerStageEndRsp,
            new DLCTowerStageEndRsp
            {
                Retcode = DLCTowerStageEndRsp.Types.Retcode.Succ,
                Progress = st.TowerProgress,
                EndProgress = st.TowerProgress,
                Score = (uint)score,
                IsNewRecord = isNew,
                RewardData = new RewardData()
            });
    }
}

[Opcode(CmdIds.ResetDLCTowerProgressReq)]
public class HandlerResetDLCTowerProgressReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var st = OwOpenWorld70.GetDlcState(connection.Player.Data);
        st.TowerProgress = 0;
        OwOpenWorld70.Save(connection.Player);
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.ResetDLCTowerProgressRsp,
            new ResetDLCTowerProgressRsp { Retcode = ResetDLCTowerProgressRsp.Types.Retcode.Succ });
    }
}

[Opcode(CmdIds.GetDLCTowerRankReq)]
public class HandlerGetDLCTowerRankReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetDLCTowerRankRsp,
            new GetDLCTowerRankRsp
            {
                Retcode = GetDLCTowerRankRsp.Types.Retcode.Succ,
                RankData = new RankShowData { IsFeatureClosed = false, MyRankType = 1, MyScore = 0, MyRank = 1 }
            });
    }
}
