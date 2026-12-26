using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Avatar;

public class PacketDelAvatarEquipSuiteRsp : BasePacket
{
    public PacketDelAvatarEquipSuiteRsp(uint avatarId, uint suiteId,
        DelAvatarEquipSuiteRsp.Types.Retcode retcode = DelAvatarEquipSuiteRsp.Types.Retcode.Succ)
        : base(CmdIds.DelAvatarEquipSuiteRsp)
    {
        var proto = new DelAvatarEquipSuiteRsp
        {
            Retcode = retcode,
            AvatarId = avatarId,
            SuiteId = suiteId
        };

        SetData(proto);
    }
}
