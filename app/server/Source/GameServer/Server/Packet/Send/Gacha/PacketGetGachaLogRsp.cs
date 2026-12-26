using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Gacha;

public class PacketGetGachaLogRsp : BasePacket
{
    public PacketGetGachaLogRsp(GetGachaLogRsp proto) : base(CmdIds.GetGachaLogRsp)
    {
        SetData(proto);
    }
}
