using KianaBH.GameServer.Game.Gacha;
using KianaBH.GameServer.Server.Packet.Send.Gacha;
using KianaBH.GameServer.Server.Packet.Send.Player;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Gacha;

/// <summary>用水晶买补给卡（4704），回包顺序对齐 7.0apk：Rsp → GetMainDataRsp → GetEquipmentDataRsp。</summary>
[Opcode(CmdIds.BuyGachaTicketReq)]
public class HandlerBuyGachaTicketReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = BuyGachaTicketReq.Parser.ParseFrom(data);
        var player = connection.Player!;

        var rsp = await GachaService.BuyTicket(player, req);
        await connection.SendPacket(new PacketBuyGachaTicketRsp(rsp));
        if (rsp.Retcode == BuyGachaTicketRsp.Types.Retcode.Succ)
        {
            await connection.SendPacket(new PacketGetMainDataRsp(player));
            await player.SyncInventory();
        }
    }
}
