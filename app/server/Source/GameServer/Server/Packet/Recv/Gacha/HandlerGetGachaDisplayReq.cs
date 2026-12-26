using KianaBH.GameServer.Game.Gacha;
using KianaBH.GameServer.Server.Packet.Send.Gacha;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Gacha;

/// <summary>补给页展示数据（4702）：按 Config/Data/gacha_85.json 下发全部启用卡池。</summary>
[Opcode(CmdIds.GetGachaDisplayReq)]
public class HandlerGetGachaDisplayReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var player = connection.Player!;
        await connection.SendPacket(new PacketGetGachaDisplayRsp(GachaService.BuildDisplay(player)));
    }
}
