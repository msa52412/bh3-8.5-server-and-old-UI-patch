using KianaBH.Database.Avatar;
using KianaBH.GameServer.Game.Player;
using KianaBH.GameServer.Server.Packet.Send.Avatar;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Avatar;

[Opcode(CmdIds.GetAvatarDataReq)]
public class HandlerGetAvatarDataReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = GetAvatarDataReq.Parser.ParseFrom(data);
        var player = connection.Player!;

        // 老存档/新抽角色统一补齐：角色技能（子技能）全解锁并拉满（参考 7.0 表现）
        player.AvatarManager?.MaxAllAvatarSkills();

        var avatars = req.AvatarIdList.Any(id => id != 0)
            ? req.AvatarIdList
                .Select(id => player.AvatarManager!.GetAvatar((int)id))
                .Where(avatar => avatar != null)
                .ToList()!
            : player.AvatarManager?.AvatarData?.Avatars?.ToList();

        bool isAll = !req.AvatarIdList.Any(id => id != 0);
        await connection.SendPacket(new PacketGetAvatarDataRsp(avatars!, isAll));
    }
}
