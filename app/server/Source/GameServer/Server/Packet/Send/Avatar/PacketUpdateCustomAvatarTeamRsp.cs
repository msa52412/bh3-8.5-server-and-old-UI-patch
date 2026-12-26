using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Avatar;

public class PacketUpdateCustomAvatarTeamRsp : BasePacket
{
    public PacketUpdateCustomAvatarTeamRsp(UpdateCustomAvatarTeamRsp.Types.Retcode retcode = UpdateCustomAvatarTeamRsp.Types.Retcode.Succ)
        : base(CmdIds.UpdateCustomAvatarTeamRsp)
    {
        var proto = new UpdateCustomAvatarTeamRsp
        {
            Retcode = retcode
        };

        SetData(proto);
    }
}
