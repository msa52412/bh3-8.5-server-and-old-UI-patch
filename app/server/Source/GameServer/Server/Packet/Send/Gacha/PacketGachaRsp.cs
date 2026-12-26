using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Gacha;

public class PacketGachaRsp : BasePacket
{
    public PacketGachaRsp(GachaRsp proto) : base(CmdIds.GachaRsp)
    {
        SetData(proto);
    }
}
