using KianaBH.Database.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Avatar;

public class PacketGetAvatarTeamDataRsp : BasePacket
{
    public PacketGetAvatarTeamDataRsp() : base(CmdIds.GetAvatarTeamDataRsp)
    {
        var proto = new GetAvatarTeamDataRsp
        {
            Retcode = GetAvatarTeamDataRsp.Types.Retcode.Succ
        };

        SetData(proto);
    }

    public PacketGetAvatarTeamDataRsp(PlayerData player) : base(CmdIds.GetAvatarTeamDataRsp)
    {
        var proto = new GetAvatarTeamDataRsp
        {
            Retcode = GetAvatarTeamDataRsp.Types.Retcode.Succ
        };

        proto.AvatarTeamList.AddRange(
            (player.AvatarTeamList ?? []).OrderBy(x => x.StageType).Select(x => x.ToProto()));
        proto.CustomAvatarTeamList.AddRange(
            (player.CustomAvatarTeamList ?? []).OrderBy(x => x.TeamId).Select(x => x.ToProto()));

        SetData(proto);
    }
}
