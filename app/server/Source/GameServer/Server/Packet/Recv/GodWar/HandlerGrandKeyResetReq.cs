using KianaBH.Database.Player;
using KianaBH.GameServer.Server.Packet.Send.GodWar;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.GodWar;

/// <summary>
/// 755 神之键重置（关闭技能，参考 7.0 GrandKeyResetReqHandler）。
/// 7.0 原逻辑：清掉请求里 key_id_list 对应神之键的 end_time，回 756 后再推完整 507 刷新界面。
/// </summary>
[Opcode(CmdIds.GrandKeyResetReq)]
public class HandlerGrandKeyResetReq : Handler
{
    private static readonly Logger Log = new("GrandKey");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = GrandKeyResetReq.Parser.ParseFrom(data);
        uint uid = GrandKeyHandlerUtil.Uid(connection);
        List<uint> weapons = GrandKeyHandlerUtil.OwnedWeapons(connection);
        GrandKeyResetRsp.Types.Retcode ret = GrandKeyService.Reset(uid, req.KeyIdList, weapons);
        Log.Info($"[GrandKey] Reset uid={uid} keys=[{string.Join(",", req.KeyIdList)}] -> ret={(int)ret}");
        if (ret == GrandKeyResetRsp.Types.Retcode.Succ)
        {
            // 同 759：先推 507 更新本地模型，再回 756 触发页面重绘
            await GrandKeyHandlerUtil.PushMainInfo(connection);
        }
        await connection.SendPacket(new PacketGrandKeyResetRsp(ret, req.KeyIdList));
    }
}
