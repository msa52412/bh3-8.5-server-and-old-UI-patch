using KianaBH.Database;
using KianaBH.GameServer.Server.Packet.Send.Avatar;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.Avatar;

/// <summary>
/// 删除装备方案：移除后落盘，先推该角色最新 GetAvatarEquipSuiteRsp 再回 DelAvatarEquipSuiteRsp。
/// </summary>
[Opcode(CmdIds.DelAvatarEquipSuiteReq)]
public class HandlerDelAvatarEquipSuiteReq : Handler
{
    private static readonly Logger Log = new("TeamSuite");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = DelAvatarEquipSuiteReq.Parser.ParseFrom(data);
        var player = connection.Player!;
        var playerData = player.Data;
        playerData.AvatarEquipSuiteList ??= [];

        var removed = playerData.AvatarEquipSuiteList.RemoveAll(x => x.AvatarId == req.AvatarId && x.SuiteId == req.SuiteId);
        if (removed == 0)
        {
            await connection.SendPacket(new PacketDelAvatarEquipSuiteRsp(req.AvatarId, req.SuiteId, DelAvatarEquipSuiteRsp.Types.Retcode.SuiteNotExist));
            return;
        }

        DatabaseHelper.MarkDirty(player.Uid);

        var suites = playerData.AvatarEquipSuiteList.Where(x => x.AvatarId == req.AvatarId).ToList();
        Log.Info($"[Suite] 1620 Del uid={player.Uid} avatar={req.AvatarId} suite={req.SuiteId} remain={suites.Count}");
        await connection.SendPacket(new PacketGetAvatarEquipSuiteRsp(req.AvatarId, suites));
        await connection.SendPacket(new PacketDelAvatarEquipSuiteRsp(req.AvatarId, req.SuiteId));
    }
}
