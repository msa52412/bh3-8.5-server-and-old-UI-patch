using KianaBH.GameServer.Server.Packet.Send.Item;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Item;

/// <summary>
/// 词缀提升（332）：按 7.0apk 口径每条词缀强度 +15（封顶 100），成功后先推装备数据再回 PromoteStigmataRuneRsp。
/// </summary>
[Opcode(CmdIds.PromoteStigmataRuneReq)]
public class HandlerPromoteStigmataRuneReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = PromoteStigmataRuneReq.Parser.ParseFrom(data);
        var player = connection.Player!;

        var retcode = await player.InventoryManager!.PromoteRune((int)req.UniqueId);
        await connection.SendPacket(new PacketPromoteStigmataRuneRsp(retcode));
    }
}
