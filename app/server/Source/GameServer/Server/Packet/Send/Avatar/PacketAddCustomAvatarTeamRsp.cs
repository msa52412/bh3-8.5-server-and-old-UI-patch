using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Avatar;

public class PacketAddCustomAvatarTeamRsp : BasePacket
{
    public PacketAddCustomAvatarTeamRsp(AddCustomAvatarTeamRsp.Types.Retcode retcode = AddCustomAvatarTeamRsp.Types.Retcode.Succ)
        : base(CmdIds.AddCustomAvatarTeamRsp)
    {
        var proto = new AddCustomAvatarTeamRsp
        {
            Retcode = retcode
        };

        SetData(proto);
    }
}
