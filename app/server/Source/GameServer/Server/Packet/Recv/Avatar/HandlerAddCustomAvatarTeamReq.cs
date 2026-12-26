using KianaBH.Database;
using KianaBH.Database.Player;
using KianaBH.GameServer.Server.Packet.Send.Avatar;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.Avatar;

/// <summary>
/// 新增预设队伍（空队伍）：服务端分配最小可用 TeamId(1..10)，落盘后先推全量 GetAvatarTeamDataRsp，再回 AddCustomAvatarTeamRsp。
/// 客户端添加预设队伍后会同时等待 1710 与 48，只回 Rsp 不推数据会一直卡住。
/// </summary>
[Opcode(CmdIds.AddCustomAvatarTeamReq)]
public class HandlerAddCustomAvatarTeamReq : Handler
{
    private static readonly Logger Log = new("TeamSuite");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var player = connection.Player!;
        var playerData = player.Data;
        playerData.CustomAvatarTeamList ??= [];

        var used = playerData.CustomAvatarTeamList.Select(x => x.TeamId).ToHashSet();
        uint teamId = 0;
        for (uint id = 1; id <= CustomTeamRecord.MaxTeamId; id++)
        {
            if (!used.Contains(id))
            {
                teamId = id;
                break;
            }
        }

        if (teamId == 0)
        {
            Log.Info($"[Team] 1709 Add uid={player.Uid} 队伍已满 limit={CustomTeamRecord.MaxTeamId}");
            await connection.SendPacket(new PacketAddCustomAvatarTeamRsp(AddCustomAvatarTeamRsp.Types.Retcode.CustomAvatarTeamNumLimit));
            return;
        }

        playerData.CustomAvatarTeamList.Add(new CustomTeamRecord
        {
            TeamId = teamId,
            Name = $"队伍{teamId}"
        });
        DatabaseHelper.MarkDirty(player.Uid);

        Log.Info($"[Team] 1709 Add uid={player.Uid} -> teamId={teamId} count={playerData.CustomAvatarTeamList.Count}");
        await connection.SendPacket(new PacketGetAvatarTeamDataRsp(playerData));
        await connection.SendPacket(new PacketAddCustomAvatarTeamRsp());
    }
}
