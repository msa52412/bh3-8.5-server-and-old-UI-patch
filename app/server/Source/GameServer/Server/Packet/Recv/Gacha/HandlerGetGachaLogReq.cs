using KianaBH.GameServer.Game.Gacha;
using KianaBH.GameServer.Server.Packet.Send.Gacha;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Gacha;

/// <summary>补给历史记录（4706）：按 gacha_type 分组回最近 100 条。</summary>
[Opcode(CmdIds.GetGachaLogReq)]
public class HandlerGetGachaLogReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var player = connection.Player!;
        await connection.SendPacket(new PacketGetGachaLogRsp(GachaService.BuildLog(player)));
    }
}
