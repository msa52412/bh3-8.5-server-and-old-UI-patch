using KianaBH.GameServer.Game.Abyss;
using KianaBH.GameServer.Server.Packet.Send.Endless;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.Endless;

[Opcode(CmdIds.UltraEndlessEnterSiteReq)]
public class HandlerUltraEndlessEnterSiteReq : Handler
{
    private static readonly Logger Log = new("Ultra");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = UltraEndlessEnterSiteReq.Parser.ParseFrom(data);
        bool ok = UltraEndlessSites.ContainsSite(req.SiteId);
        Log.Info($"[Ultra] 5204 EnterSite uid={connection.Player?.Data.Uid} site={req.SiteId} ok={ok}");
        await connection.SendPacket(new PacketUltraEndlessEnterSiteRsp(req.SiteId, ok));
    }
}
