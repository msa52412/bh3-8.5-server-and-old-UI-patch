using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Endless;

public class PacketUltraEndlessEnterSiteRsp : BasePacket
{
    public PacketUltraEndlessEnterSiteRsp(uint siteId, bool inSchedule = true) : base(CmdIds.UltraEndlessEnterSiteRsp)
    {
        var proto = new UltraEndlessEnterSiteRsp
        {
            SiteId = siteId,
            Retcode = inSchedule
                ? UltraEndlessEnterSiteRsp.Types.Retcode.Succ
                : UltraEndlessEnterSiteRsp.Types.Retcode.NotInSchedule
        };

        SetData(proto);
    }
}
