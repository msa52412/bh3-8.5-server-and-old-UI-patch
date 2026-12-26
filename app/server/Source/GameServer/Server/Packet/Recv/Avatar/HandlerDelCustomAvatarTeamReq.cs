using KianaBH.Database;
using KianaBH.Database.Player;
using KianaBH.GameServer.Server.Packet.Send.Avatar;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.Avatar;

/// <summary>
/// 删除预设队伍：移除后落盘，先推全量 GetAvatarTeamDataRsp 再回 DelCustomAvatarTeamRsp。
/// </summary>
[Opcode(CmdIds.DelCustomAvatarTeamReq)]
public class HandlerDelCustomAvatarTeamReq : Handler
{
    private static readonly Logger Log = new("TeamSuite");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = DelCustomAvatarTeamReq.Parser.ParseFrom(data);
        var player = connection.Player!;
        var playerData = player.Data;
        playerData.CustomAvatarTeamList ??= [];

        if (req.TeamId < 1 || req.TeamId > CustomTeamRecord.MaxTeamId)
        {
            await connection.SendPacket(new PacketDelCustomAvatarTeamRsp(DelCustomAvatarTeamRsp.Types.Retcode.TeamIdError));
            return;
        }

        var removed = playerData.CustomAvatarTeamList.RemoveAll(x => x.TeamId == req.TeamId);
        if (removed == 0)
        {
            await connection.SendPacket(new PacketDelCustomAvatarTeamRsp(DelCustomAvatarTeamRsp.Types.Retcode.TeamIdError));
            return;
        }

        DatabaseHelper.MarkDirty(player.Uid);

        Log.Info($"[Team] 1711 Del uid={player.Uid} teamId={req.TeamId} remain={playerData.CustomAvatarTeamList.Count}");
        await connection.SendPacket(new PacketGetAvatarTeamDataRsp(playerData));
        await connection.SendPacket(new PacketDelCustomAvatarTeamRsp());
    }
}
