using KianaBH.Database;
using KianaBH.Database.Player;
using KianaBH.GameServer.Server.Packet.Send.Avatar;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.Avatar;

/// <summary>
/// 更新预设队伍：按 TeamId 写入/覆盖（名称、角色、人偶、武装人偶），落盘后先推全量 GetAvatarTeamDataRsp 再回 UpdateCustomAvatarTeamRsp。
/// </summary>
[Opcode(CmdIds.UpdateCustomAvatarTeamReq)]
public class HandlerUpdateCustomAvatarTeamReq : Handler
{
    private static readonly Logger Log = new("TeamSuite");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = UpdateCustomAvatarTeamReq.Parser.ParseFrom(data);
        var player = connection.Player!;
        var playerData = player.Data;
        playerData.CustomAvatarTeamList ??= [];

        var team = req.Team;
        if (team == null || team.TeamId < 1 || team.TeamId > CustomTeamRecord.MaxTeamId)
        {
            await connection.SendPacket(new PacketUpdateCustomAvatarTeamRsp(UpdateCustomAvatarTeamRsp.Types.Retcode.TeamIdError));
            return;
        }

        var record = CustomTeamRecord.FromProto(team);
        if (record.Name.Length > CustomTeamRecord.MaxNameLen)
            record.Name = record.Name[..CustomTeamRecord.MaxNameLen];
        if (record.AvatarIdList.Count > 3)
            record.AvatarIdList = record.AvatarIdList.Take(3).ToList();
        if (record.ElfIdList.Count > 2)
            record.ElfIdList = record.ElfIdList.Take(2).ToList();

        var existing = playerData.CustomAvatarTeamList.Find(x => x.TeamId == record.TeamId);
        if (existing != null)
        {
            existing.Name = record.Name;
            existing.AvatarIdList = record.AvatarIdList;
            existing.ElfIdList = record.ElfIdList;
            existing.AstraMateId = record.AstraMateId;
            existing.IsUsingAstraMate = record.IsUsingAstraMate;
        }
        else
        {
            if (playerData.CustomAvatarTeamList.Count >= CustomTeamRecord.MaxTeamId)
            {
                await connection.SendPacket(new PacketUpdateCustomAvatarTeamRsp(UpdateCustomAvatarTeamRsp.Types.Retcode.TeamIdError));
                return;
            }
            playerData.CustomAvatarTeamList.Add(record);
        }

        DatabaseHelper.MarkDirty(player.Uid);

        Log.Info($"[Team] 269 Update uid={player.Uid} teamId={record.TeamId} name={record.Name} avatars=[{string.Join(",", record.AvatarIdList)}]");
        await connection.SendPacket(new PacketGetAvatarTeamDataRsp(playerData));
        await connection.SendPacket(new PacketUpdateCustomAvatarTeamRsp());
    }
}
