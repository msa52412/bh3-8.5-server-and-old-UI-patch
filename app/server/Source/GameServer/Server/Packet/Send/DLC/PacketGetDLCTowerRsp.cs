using KianaBH.GameServer.Game.OpenWorld;
using KianaBH.GameServer.Game.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.DLC;

public class PacketGetDLCTowerRsp : BasePacket
{
    public PacketGetDLCTowerRsp(PlayerInstance player) : base(CmdIds.GetDLCTowerRsp)
    {
        var st = OwOpenWorld70.GetDlcState(player.Data);
        var sched = OwOpenWorld70.Config.DlcTowerSchedule;
        var proto = new GetDLCTowerRsp
        {
            Retcode = GetDLCTowerRsp.Types.Retcode.Succ,
            ScheduleId = sched.Id == 0 ? 485 : sched.Id,
            Progress = st.TowerProgress,
            MaxProgress = st.TowerMaxProgress,
            TowerCostTime = 0,
            AvatarReviveTimes = 0
        };
        foreach (var fs in st.TowerFloorScores.OrderBy(x => x.Floor))
            proto.FloorMaxScoreList.Add(new DLCTowerFloorMaxScore { Floor = fs.Floor, MaxScore = fs.MaxScore });
        SetData(proto);
    }
}
