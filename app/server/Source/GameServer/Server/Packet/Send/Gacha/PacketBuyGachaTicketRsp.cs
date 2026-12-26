using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Gacha;

public class PacketBuyGachaTicketRsp : BasePacket
{
    public PacketBuyGachaTicketRsp(BuyGachaTicketRsp proto) : base(CmdIds.BuyGachaTicketRsp)
    {
        SetData(proto);
    }
}
