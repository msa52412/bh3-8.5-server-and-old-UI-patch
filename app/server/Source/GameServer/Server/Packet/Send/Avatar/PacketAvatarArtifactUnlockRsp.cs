using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Avatar;

public class PacketAvatarArtifactUnlockRsp : BasePacket
{
    public PacketAvatarArtifactUnlockRsp(uint avatarId, uint artifactId,
        AvatarArtifactUnlockRsp.Types.Retcode retcode = AvatarArtifactUnlockRsp.Types.Retcode.Succ)
        : base(CmdIds.AvatarArtifactUnlockRsp)
    {
        var proto = new AvatarArtifactUnlockRsp
        {
            Retcode = retcode,
            AvatarId = avatarId,
            ArtifactId = artifactId
        };

        SetData(proto);
    }
}
