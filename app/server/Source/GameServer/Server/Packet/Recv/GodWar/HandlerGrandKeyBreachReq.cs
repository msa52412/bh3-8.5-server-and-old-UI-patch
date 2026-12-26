using KianaBH.Database.Player;
using KianaBH.GameServer.Server.Packet.Send.GodWar;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.GodWar;

/// <summary>
/// 757 神之键超限 —— 界面上点「同步」发的就是这个（参考 7.0 GrandKeyBreachReqHandler）。
/// 客户端对 758 的处理是空函数，必须再推一份 507 才会刷新界面。
/// 已到超限上限时回 SUCC + 当前档位（幂等，不报错），仍补推一次 507。
/// </summary>
[Opcode(CmdIds.GrandKeyBreachReq)]
public class HandlerGrandKeyBreachReq : Handler
{
    private static readonly Logger Log = new("GrandKey");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = GrandKeyBreachReq.Parser.ParseFrom(data);
        uint uid = GrandKeyHandlerUtil.Uid(connection);
        List<uint> weapons = GrandKeyHandlerUtil.OwnedWeapons(connection);

        GrandKeyBreachRsp.Types.Retcode ret = GrandKeyService.Breach(uid, req.KeyId, weapons, out uint breach);
        Log.Info($"[GrandKey] Breach uid={uid} key={req.KeyId} -> ret={(int)ret} breach={breach}");
        await connection.SendPacket(new PacketGrandKeyBreachRsp(ret, req.KeyId, breach));

        if (ret == GrandKeyBreachRsp.Types.Retcode.Succ)
        {
            await GrandKeyHandlerUtil.PushMainInfo(connection);
        }
    }
}
