using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Player;

public class PacketNicknameModifyRsp : BasePacket
{
    public PacketNicknameModifyRsp(NicknameModifyRsp.Types.Retcode retcode = NicknameModifyRsp.Types.Retcode.Succ)
        : base(CmdIds.NicknameModifyRsp)
    {
        SetData(new NicknameModifyRsp { Retcode = retcode });
    }
}
