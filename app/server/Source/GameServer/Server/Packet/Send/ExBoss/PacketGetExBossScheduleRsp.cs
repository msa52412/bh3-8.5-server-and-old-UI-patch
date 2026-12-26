using KianaBH.GameServer.Game.ExBoss;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.ExBoss;

public class PacketGetExBossScheduleRsp : BasePacket
{
    public PacketGetExBossScheduleRsp() : base(CmdIds.GetExBossScheduleRsp)
    {
        SetData(ExBossService.GetSchedule());
    }
}
