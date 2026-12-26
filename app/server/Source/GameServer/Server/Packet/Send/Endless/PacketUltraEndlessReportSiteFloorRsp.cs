using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Endless;

public class PacketUltraEndlessReportSiteFloorRsp : BasePacket
{
    public PacketUltraEndlessReportSiteFloorRsp(uint siteId, uint floor, bool isUpFloor, bool ok = true)
        : base(CmdIds.UltraEndlessReportSiteFloorRsp)
    {
        var proto = new UltraEndlessReportSiteFloorRsp
        {
            SiteId = siteId,
            Floor = floor,
            // 原样回客户端上报的 is_up_floor（不能用「是否刷新最高分」顶替，否则没升层也被当成升层）
            IsUpFloor = isUpFloor,
            Retcode = ok
                ? UltraEndlessReportSiteFloorRsp.Types.Retcode.Succ
                : UltraEndlessReportSiteFloorRsp.Types.Retcode.NotInSchedule
        };

        SetData(proto);
    }
}
