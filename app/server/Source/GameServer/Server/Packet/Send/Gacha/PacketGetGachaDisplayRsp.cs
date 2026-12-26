using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Gacha;

public class PacketGetGachaDisplayRsp : BasePacket
{
    public PacketGetGachaDisplayRsp(GetGachaDisplayRsp proto) : base(CmdIds.GetGachaDisplayRsp)
    {
        SetData(proto);
    }
}
