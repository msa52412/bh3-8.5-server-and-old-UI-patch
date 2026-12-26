using KianaBH.GameServer.Server.Packet.Send.GodWar;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.GodWar;

/// <summary>761 神之键对比：本地服直接回 SUCC（UniqueId 原样带回）。</summary>
[Opcode(CmdIds.GrandKeyContrastReq)]
public class HandlerGrandKeyContrastReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = GrandKeyContrastReq.Parser.ParseFrom(data);
        await connection.SendPacket(new PacketGrandKeyContrastRsp(
            GrandKeyContrastRsp.Types.Retcode.Succ, req.UniqueId, req.UniqueId));
    }
}
