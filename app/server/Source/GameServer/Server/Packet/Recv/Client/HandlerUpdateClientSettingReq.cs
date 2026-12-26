using KianaBH.Database;
using KianaBH.GameServer.Server.Packet.Send.Client;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Client;

/// <summary>
/// 客户端设置更新。目前主要处理增幅核心开关（CLIENT_SETTING_AVATAR_ARTIFACT）：
/// 翻转/设置对应角色 AvatarArtifact.IsArtifactSwitchOn 并回 GetClientSettingRsp（带全部增幅开关状态）。
/// </summary>
[Opcode(CmdIds.UpdateClientSettingReq)]
public class HandlerUpdateClientSettingReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = UpdateClientSettingReq.Parser.ParseFrom(data);
        var player = connection.Player!;

        if (req.AvatarArtifactSwitch != null)
        {
            var avatar = player.AvatarManager?.GetAvatar((int)req.AvatarArtifactSwitch.AvatarId);
            if (avatar?.AvatarArtifact != null)
            {
                avatar.AvatarArtifact.IsArtifactSwitchOn = req.AvatarArtifactSwitch.IsArtifactSwitchOn;
                DatabaseHelper.MarkDirty(player.Uid);
            }
        }

        await connection.SendPacket(new PacketGetClientSettingRsp(req.ClientSettingType,
            player.AvatarManager?.AvatarData?.Avatars));
    }
}
