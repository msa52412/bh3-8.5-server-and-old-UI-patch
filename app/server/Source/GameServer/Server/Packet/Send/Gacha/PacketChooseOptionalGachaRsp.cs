using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Gacha;

public class PacketChooseOptionalGachaRsp : BasePacket
{
    public PacketChooseOptionalGachaRsp(ChooseOptionalGachaRsp proto) : base(CmdIds.ChooseOptionalGachaRsp)
    {
        SetData(proto);
    }
}
