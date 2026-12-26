using KianaBH.GameServer.Game.ExBoss;
using KianaBH.GameServer.Server.Packet.Send.ExBoss;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.ExBoss;

[Opcode(CmdIds.ExBossStageEndReq)]
public class HandlerExBossStageEndReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = ExBossStageEndReq.Parser.ParseFrom(data);
        var rsp = ExBossService.End((uint)connection.Player!.Uid, req);
        await connection.SendPacket(new PacketExBossStageEndRsp(rsp));
    }
}
