using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Player;

public class PacketSetSelfDescRsp : BasePacket
{
    public PacketSetSelfDescRsp(SetSelfDescRsp.Types.Retcode retcode = SetSelfDescRsp.Types.Retcode.Succ)
        : base(CmdIds.SetSelfDescRsp)
    {
        SetData(new SetSelfDescRsp { Retcode = retcode });
    }
}
