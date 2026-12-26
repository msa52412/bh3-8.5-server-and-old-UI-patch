using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Gacha;

public class PacketGetGachaProbRsp : BasePacket
{
    public PacketGetGachaProbRsp(GetGachaProbRsp proto) : base(CmdIds.GetGachaProbRsp)
    {
        SetData(proto);
    }
}
