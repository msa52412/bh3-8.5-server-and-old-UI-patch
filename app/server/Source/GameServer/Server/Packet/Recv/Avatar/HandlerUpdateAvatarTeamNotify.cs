using KianaBH.Database;
using KianaBH.Database.Player;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Avatar;

/// <summary>
/// 关卡队伍变更通知（客户端 -> 服务端，无回包）：按 StageType 覆盖保存 AvatarIdList。
/// 此前无处理器，日志持续报 No handler found for UpdateAvatarTeamNotify(49)。
/// </summary>
[Opcode(CmdIds.UpdateAvatarTeamNotify)]
public class HandlerUpdateAvatarTeamNotify : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var notify = UpdateAvatarTeamNotify.Parser.ParseFrom(data);
        var team = notify.Team;
        if (team == null) return;

        var player = connection.Player!;
        var playerData = player.Data;
        playerData.AvatarTeamList ??= [];

        var ids = team.AvatarIdList.ToList();
        var existing = playerData.AvatarTeamList.Find(x => x.StageType == team.StageType);
        if (existing != null)
        {
            existing.AvatarIdList = ids;
        }
        else
        {
            playerData.AvatarTeamList.Add(new StageTeamRecord
            {
                StageType = team.StageType,
                AvatarIdList = ids
            });
        }

        DatabaseHelper.MarkDirty(player.Uid);
        await Task.CompletedTask;
    }
}
