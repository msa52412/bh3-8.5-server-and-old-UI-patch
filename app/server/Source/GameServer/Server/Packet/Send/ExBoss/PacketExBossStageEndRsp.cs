using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.ExBoss;

public class PacketExBossStageEndRsp : BasePacket
{
    public PacketExBossStageEndRsp(ExBossStageEndRsp proto) : base(CmdIds.ExBossStageEndRsp)
    {
        SetData(proto);
    }
}
