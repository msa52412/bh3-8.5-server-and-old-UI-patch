using KianaBH.GameServer.Server.Packet.Send.Adventure;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Adventure;

[Opcode(CmdIds.GetAdventureGroupReq)]
public class HandlerGetAdventureGroupReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        uint uid = (uint)connection.Player!.Data.Uid;
        await connection.SendPacket(new PacketGetAdventureGroupRsp(uid));
    }
}
