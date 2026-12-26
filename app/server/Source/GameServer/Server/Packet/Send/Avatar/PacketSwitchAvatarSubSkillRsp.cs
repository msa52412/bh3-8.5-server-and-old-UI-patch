using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Avatar;

public class PacketSwitchAvatarSubSkillRsp : BasePacket
{
    public PacketSwitchAvatarSubSkillRsp(SwitchAvatarSubSkillRsp.Types.Retcode retcode = SwitchAvatarSubSkillRsp.Types.Retcode.Succ)
        : base(CmdIds.SwitchAvatarSubSkillRsp)
    {
        var proto = new SwitchAvatarSubSkillRsp
        {
            Retcode = retcode
        };

        SetData(proto);
    }
}
