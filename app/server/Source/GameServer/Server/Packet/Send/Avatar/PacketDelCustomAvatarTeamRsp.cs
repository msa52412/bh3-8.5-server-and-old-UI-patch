using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Avatar;

public class PacketDelCustomAvatarTeamRsp : BasePacket
{
    public PacketDelCustomAvatarTeamRsp(DelCustomAvatarTeamRsp.Types.Retcode retcode = DelCustomAvatarTeamRsp.Types.Retcode.Succ)
        : base(CmdIds.DelCustomAvatarTeamRsp)
    {
        var proto = new DelCustomAvatarTeamRsp
        {
            Retcode = retcode
        };

        SetData(proto);
    }
}
