using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Player;

public class PacketSetFrameUseRsp : BasePacket
{
    public PacketSetFrameUseRsp(uint frameId, SetFrameUseRsp.Types.Retcode retcode = SetFrameUseRsp.Types.Retcode.Succ)
        : base(CmdIds.SetFrameUseRsp)
    {
        SetData(new SetFrameUseRsp { Retcode = retcode, FrameId = frameId });
    }
}
