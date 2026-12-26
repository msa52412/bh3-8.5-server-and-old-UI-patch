using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Gacha;

public class PacketTakeGachaExRewardRsp : BasePacket
{
    public PacketTakeGachaExRewardRsp(TakeGachaExRewardRsp proto) : base(CmdIds.TakeGachaExRewardRsp)
    {
        SetData(proto);
    }
}
