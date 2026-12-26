using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Item;

public class PacketPromoteStigmataRuneRsp : BasePacket
{
    public PacketPromoteStigmataRuneRsp(PromoteStigmataRuneRsp.Types.Retcode retcode = PromoteStigmataRuneRsp.Types.Retcode.Succ)
        : base(CmdIds.PromoteStigmataRuneRsp)
    {
        var proto = new PromoteStigmataRuneRsp
        {
            Retcode = retcode
        };

        SetData(proto);
    }
}
