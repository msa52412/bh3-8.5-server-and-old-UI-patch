using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.ExBoss;

public class PacketExBossStageBeginRsp : BasePacket
{
    public PacketExBossStageBeginRsp(ExBossStageBeginRsp proto) : base(CmdIds.ExBossStageBeginRsp)
    {
        SetData(proto);
    }
}
