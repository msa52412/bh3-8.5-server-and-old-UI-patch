using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.OpenWorld;

public class PacketGetOpenworldQuestActivityRsp : BasePacket
{
    public PacketGetOpenworldQuestActivityRsp(uint mapId = 0) : base(CmdIds.GetOpenworldQuestActivityRsp)
    {
        // 7.0apk：7.0 无活动时回 retcode=Succ、activity_id=0（map_id 字段 8.5 响应里没有）
        var proto = new GetOpenworldQuestActivityRsp
        {
            Retcode = GetOpenworldQuestActivityRsp.Types.Retcode.Succ,
            ActivityId = 0,
            TotalScore = 0,
            CycleQuestTakenNum = 0
        };
        SetData(proto);
    }
}
