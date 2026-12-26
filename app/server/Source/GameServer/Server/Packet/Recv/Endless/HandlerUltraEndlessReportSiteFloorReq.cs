using KianaBH.Data;
using KianaBH.GameServer.Game.Abyss;
using KianaBH.GameServer.Server.Packet.Send.Endless;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.Endless;

/// <summary>
/// 5206 超弦空间上报一层分数（参考 7.0 UltraEndlessReportSiteFloorReqHandler）。
/// 校验 site 在当期生效站点链里、floor 属于该站点；分数夹到 UltraEndlessFloor.MaxScore，
/// 只保留历史最高并落盘 Config/Data/ultra_endless_state.json。
/// </summary>
[Opcode(CmdIds.UltraEndlessReportSiteFloorReq)]
public class HandlerUltraEndlessReportSiteFloorReq : Handler
{
    private static readonly Logger Log = new("Ultra");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = UltraEndlessReportSiteFloorReq.Parser.ParseFrom(data);
        int uid = connection.Player.Data.Uid;

        var sites = UltraEndlessSites.Active();
        var site = sites.FirstOrDefault(s => (uint)s.SiteID == req.SiteId);
        Data.Excel.UltraEndlessFloorExcel? floor = null;
        if (site != null && GameData.UltraEndlessFloorData.TryGetValue(site.StageID, out var floors))
        {
            floor = floors.FirstOrDefault(f => (uint)f.FloorID == req.Floor);
        }
        if (site == null || floor == null)
        {
            Log.Warn($"[Ultra] 5206 ReportSiteFloor uid={uid} site={req.SiteId} floor={req.Floor} 不在当期站点/层里，拒绝");
            await connection.SendPacket(new PacketUltraEndlessReportSiteFloorRsp(req.SiteId, req.Floor, req.IsUpFloor, false));
            return;
        }

        uint score = Math.Min(req.Score, (uint)Math.Max(0, floor.MaxScore));
        UltraEndlessState state = UltraEndlessState.Get(uid);
        bool newBest = state.Report(req.SiteId, req.Floor, score);
        if (newBest) UltraEndlessState.Persist();

        Log.Info($"[Ultra] 5206 ReportSiteFloor uid={uid} site={req.SiteId} floor={req.Floor} " +
                 $"score={score}/{floor.MaxScore} up={req.IsUpFloor} newBest={newBest} " +
                 $"siteTotal={state.SiteScore(req.SiteId)} total={state.TotalScore()}");

        await connection.SendPacket(new PacketUltraEndlessReportSiteFloorRsp(req.SiteId, req.Floor, req.IsUpFloor, true));
    }
}
