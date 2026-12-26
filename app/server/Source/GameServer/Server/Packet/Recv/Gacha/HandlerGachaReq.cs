using KianaBH.GameServer.Game.Gacha;
using KianaBH.GameServer.Server.Packet.Send.Gacha;
using KianaBH.GameServer.Server.Packet.Send.Item;
using KianaBH.GameServer.Server.Packet.Send.Player;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Gacha;

/// <summary>
/// 补给抽卡（4700）。抽卡算法见 GachaService.Draw（7.0 权重 + 两档保底）。
/// 回包顺序对齐 7.0apk：GachaRsp → GetEquipmentDataRsp → GetAvatarDataRsp →（用水晶时）GetMainDataRsp。
/// </summary>
[Opcode(CmdIds.GachaReq)]
public class HandlerGachaReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = GachaReq.Parser.ParseFrom(data);
        var player = connection.Player!;

        var rsp = await GachaService.Draw(player, req);
        await connection.SendPacket(new PacketGachaRsp(rsp));

        if (rsp.Retcode == GachaRsp.Types.Retcode.Succ)
        {
            await player.SyncInventory();
            await player.SyncValk();
            if (req.IsUseHcoin)
                await connection.SendPacket(new PacketGetMainDataRsp(player));
        }
    }
}
