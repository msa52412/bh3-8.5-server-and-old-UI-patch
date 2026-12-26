using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Test;

public class PacketGrandKeyActivateSkillRsp : BasePacket
{
    public PacketGrandKeyActivateSkillRsp(GrandKeyActivateSkillRsp.Types.Retcode retcode)
        : base(CmdIds.GrandKeyActivateSkillRsp)
    {
        SetData(new GrandKeyActivateSkillRsp { Retcode = retcode });
    }
}
