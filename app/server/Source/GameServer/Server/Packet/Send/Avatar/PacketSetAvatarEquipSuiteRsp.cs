using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Avatar;

public class PacketSetAvatarEquipSuiteRsp : BasePacket
{
    public PacketSetAvatarEquipSuiteRsp(uint suiteId, SetAvatarEquipSuiteRsp.Types.Retcode retcode = SetAvatarEquipSuiteRsp.Types.Retcode.Succ)
        : base(CmdIds.SetAvatarEquipSuiteRsp)
    {
        var proto = new SetAvatarEquipSuiteRsp
        {
            Retcode = retcode,
            SuiteId = suiteId
        };

        SetData(proto);
    }
}
