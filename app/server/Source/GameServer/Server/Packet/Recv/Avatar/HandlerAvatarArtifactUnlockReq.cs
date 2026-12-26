using KianaBH.Database;
using KianaBH.GameServer.Server.Packet.Send.Avatar;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Avatar;

/// <summary>
/// 增幅核心解锁（旧角色页技能 tab 的增幅按钮）。
/// 对齐 7.0：已有 AvatarArtifact 时保持现状直接回 Succ；没有则补一个 Lv1 且默认开启的增幅核心。
/// 先推送该角色最新 GetAvatarDataRsp（含 AvatarArtifact），再回 AvatarArtifactUnlockRsp。
/// </summary>
[Opcode(CmdIds.AvatarArtifactUnlockReq)]
public class HandlerAvatarArtifactUnlockReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = AvatarArtifactUnlockReq.Parser.ParseFrom(data);
        var player = connection.Player!;
        var avatar = player.AvatarManager?.GetAvatar((int)req.AvatarId);

        if (avatar == null)
        {
            await connection.SendPacket(new PacketAvatarArtifactUnlockRsp(req.AvatarId, req.ArtifactId,
                AvatarArtifactUnlockRsp.Types.Retcode.Fail));
            return;
        }

        if (avatar.AvatarArtifact == null)
        {
            avatar.AvatarArtifact = new KianaBH.Database.Avatar.AvatarArtifactDetail
            {
                ArtifactId = (int)req.ArtifactId,
                ArtifactLevel = 1,
                IsArtifactSwitchOn = true
            };
            DatabaseHelper.MarkDirty(player.Uid);
        }

        await connection.SendPacket(new PacketGetAvatarDataRsp([avatar], false));
        await connection.SendPacket(new PacketAvatarArtifactUnlockRsp(req.AvatarId, req.ArtifactId));
    }
}
