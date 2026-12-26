using KianaBH.Database.Avatar;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Client;

public class PacketGetClientSettingRsp : BasePacket
{
    public PacketGetClientSettingRsp(uint ClientSettingType, IEnumerable<AvatarInfo>? avatars = null) : base(CmdIds.GetClientSettingRsp)
    {
        var proto = new GetClientSettingRsp
        {
            Retcode = GetClientSettingRsp.Types.Retcode.Succ,
            ClientSettingType = ClientSettingType,
            IsWeeklyGuideSwitchOn = true,
        };

        // 增幅核心开关状态列表（CLIENT_SETTING_AVATAR_ARTIFACT）
        if (avatars != null)
        {
            foreach (var avatar in avatars)
            {
                if (avatar.AvatarArtifact == null) continue;
                proto.AvatarArtifactSwitchList.Add(new AvatarArtifactSwitch
                {
                    AvatarId = (uint)avatar.AvatarId,
                    IsArtifactSwitchOn = avatar.AvatarArtifact.IsArtifactSwitchOn
                });
            }
        }

        SetData(proto);
    }
}
