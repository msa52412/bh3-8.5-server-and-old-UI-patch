using KianaBH.Proto;
using KianaBH.GameServer.Server.Packet.Send.DLC;

namespace KianaBH.GameServer.Server.Packet.Recv.DLC;

[Opcode(CmdIds.GetDLCTowerReq)]
public class HandlerGetDLCTowerReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        await connection.SendPacket(new PacketGetDLCTowerRsp(connection.Player));
    }
}
