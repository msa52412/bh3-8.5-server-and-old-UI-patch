using KianaBH.GameServer.Game.ExBoss;
using KianaBH.GameServer.Server.Packet.Send.ExBoss;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.ExBoss;

[Opcode(CmdIds.ExBossStageBeginReq)]
public class HandlerExBossStageBeginReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = ExBossStageBeginReq.Parser.ParseFrom(data);
        var rsp = ExBossService.Begin(connection.Player!, req);
        await connection.SendPacket(new PacketExBossStageBeginRsp(rsp));
    }
}
