using KianaBH.Database.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Avatar;

public class PacketGetAvatarEquipSuiteRsp : BasePacket
{
    public PacketGetAvatarEquipSuiteRsp(uint avatarId, IEnumerable<EquipSuiteRecord> suites,
        GetAvatarEquipSuiteRsp.Types.Retcode retcode = GetAvatarEquipSuiteRsp.Types.Retcode.Succ)
        : base(CmdIds.GetAvatarEquipSuiteRsp)
    {
        var proto = new GetAvatarEquipSuiteRsp
        {
            Retcode = retcode,
            AvatarId = avatarId
        };

        proto.EquipSuiteList.AddRange(suites.OrderBy(x => x.SuiteId).Select(x => x.ToProto()));

        SetData(proto);
    }
}
