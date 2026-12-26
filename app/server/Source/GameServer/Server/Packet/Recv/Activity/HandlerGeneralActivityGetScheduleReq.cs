using KianaBH.GameServer.Server.Packet.Send.Activity;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Activity;

[Opcode(CmdIds.GeneralActivityGetScheduleReq)]
public class HandlerGeneralActivityGetScheduleReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        uint level = (uint)(connection.Player?.Data.Level ?? 0);
        await connection.SendPacket(new PacketGeneralActivityGetScheduleRsp(level));
    }
}
