using KianaBH.Database;
using KianaBH.Database.Avatar;
using KianaBH.GameServer.Server.Packet.Send.Avatar;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Avatar;

/// <summary>
/// 角色技能开关（旧角色页技能 tab 的可开关子技能）。
/// 语义对齐 7.0 SwitchAvatarSubSkillReqHandler：按 avatarId/skillId/subSkillId 找到子技能并翻转 IsMask，
/// 先下发该角色最新 GetAvatarDataRsp，再回 SwitchAvatarSubSkillRsp(Succ)。
/// </summary>
[Opcode(CmdIds.SwitchAvatarSubSkillReq)]
public class HandlerSwitchAvatarSubSkillReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = SwitchAvatarSubSkillReq.Parser.ParseFrom(data);
        var player = connection.Player!;
        var avatar = player.AvatarManager?.GetAvatar((int)req.AvatarId);

        if (avatar == null)
        {
            await connection.SendPacket(new PacketSwitchAvatarSubSkillRsp(SwitchAvatarSubSkillRsp.Types.Retcode.AvatarNotExist));
            return;
        }

        var skill = avatar.SkillList.Find(s => s.SkillId == (int)req.SkillId);
        if (skill == null)
        {
            await connection.SendPacket(new PacketSwitchAvatarSubSkillRsp(SwitchAvatarSubSkillRsp.Types.Retcode.SkillNotExist));
            return;
        }

        var sub = skill.SubSkillList.Find(s => s.SubSkillId == (int)req.SubSkillId);
        if (sub == null)
        {
            await connection.SendPacket(new PacketSwitchAvatarSubSkillRsp(SwitchAvatarSubSkillRsp.Types.Retcode.SubSkillNotExist));
            return;
        }

        sub.IsMask = !sub.IsMask;
        DatabaseHelper.MarkDirty(player.Uid);

        await connection.SendPacket(new PacketGetAvatarDataRsp([avatar], false));
        await connection.SendPacket(new PacketSwitchAvatarSubSkillRsp(SwitchAvatarSubSkillRsp.Types.Retcode.Succ));
    }
}
