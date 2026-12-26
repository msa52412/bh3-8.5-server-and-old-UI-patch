using KianaBH.GameServer.Game.ExBoss;
using KianaBH.GameServer.Server.Packet.Send.ExBoss;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.ExBoss;

[Opcode(CmdIds.ExBossSweepReq)]
public class HandlerExBossSweepReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = ExBossSweepReq.Parser.ParseFrom(data);
        await connection.SendPacket(new PacketExBossSweepRsp(ExBossService.Sweep(req.BossId)));
    }
}
