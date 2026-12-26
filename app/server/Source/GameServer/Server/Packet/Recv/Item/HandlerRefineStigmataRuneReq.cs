using KianaBH.GameServer.Server.Packet.Send.Item;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Item;

/// <summary>
/// 圣痕词缀重铸（193）：普通/扩槽/定向模具/锁定，规则见 StigmataAffixService。
/// 服务端先推 GetEquipmentDataRsp（待选词缀列表随圣痕下发），再回 RefineStigmataRuneRsp。
/// </summary>
[Opcode(CmdIds.RefineStigmataRuneReq)]
public class HandlerRefineStigmataRuneReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = RefineStigmataRuneReq.Parser.ParseFrom(data);
        var player = connection.Player!;

        var retcode = await player.InventoryManager!.GenerateRune(req);
        await connection.SendPacket(new PacketRefineStigmataRuneRsp(player, req, retcode));
    }
}
