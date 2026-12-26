using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Item;

public class PacketSelectNewStigmataRuneRsp : BasePacket
{
    public PacketSelectNewStigmataRuneRsp(uint selectUniqueId, bool isSelect,
        SelectNewStigmataRuneRsp.Types.Retcode retcode = SelectNewStigmataRuneRsp.Types.Retcode.Succ)
        : base(CmdIds.SelectNewStigmataRuneRsp)
    {
        var proto = new SelectNewStigmataRuneRsp
        {
            Retcode = retcode,
            SelectUniqueId = selectUniqueId,
            IsSelect = isSelect
        };

        SetData(proto);
    }
}
