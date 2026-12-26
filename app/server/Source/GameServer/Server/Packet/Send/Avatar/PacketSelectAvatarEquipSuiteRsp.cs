using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Avatar;

public class PacketSelectAvatarEquipSuiteRsp : BasePacket
{
    public PacketSelectAvatarEquipSuiteRsp(uint suiteId, uint succNum = 0,
        SelectAvatarEquipSuiteRsp.Types.Retcode retcode = SelectAvatarEquipSuiteRsp.Types.Retcode.Succ)
        : base(CmdIds.SelectAvatarEquipSuiteRsp)
    {
        var proto = new SelectAvatarEquipSuiteRsp
        {
            Retcode = retcode,
            SuccNum = succNum,
            SuiteId = suiteId
        };

        SetData(proto);
    }
}
