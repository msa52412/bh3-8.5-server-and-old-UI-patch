using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Player;

public class PacketSetCustomHeadRsp : BasePacket
{
    public PacketSetCustomHeadRsp(SetCustomHeadRsp.Types.Retcode retcode = SetCustomHeadRsp.Types.Retcode.Succ)
        : base(CmdIds.SetCustomHeadRsp)
    {
        SetData(new SetCustomHeadRsp { Retcode = retcode });
    }
}
