using KianaBH.GameServer.Game.Gacha;
using KianaBH.GameServer.Server.Packet.Send.Gacha;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Gacha;

/// <summary>领取扩充补给碎片里程碑奖励（4714）：对齐 7.0apk，成功后推装备 + 角色数据。</summary>
[Opcode(CmdIds.TakeGachaExRewardReq)]
public class HandlerTakeGachaExRewardReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = TakeGachaExRewardReq.Parser.ParseFrom(data);
        var player = connection.Player!;

        var rsp = GachaService.TakeExReward(player, req);
        await connection.SendPacket(new PacketTakeGachaExRewardRsp(rsp));
        if (rsp.Retcode == TakeGachaExRewardRsp.Types.Retcode.Succ)
        {
            await player.SyncInventory();
            await player.SyncValk();
        }
    }
}
