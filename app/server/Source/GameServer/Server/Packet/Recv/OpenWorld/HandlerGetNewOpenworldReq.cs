using KianaBH.GameServer.Server.Packet.Send.OpenWorld;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.OpenWorld;

[Opcode(CmdIds.GetNewOpenworldReq)]
public class HandlerGetNewOpenworldReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = GetNewOpenworldReq.Parser.ParseFrom(data);
        await connection.SendPacket(new PacketGetNewOpenworldRsp(connection.Player, req.DataType));
    }
}
