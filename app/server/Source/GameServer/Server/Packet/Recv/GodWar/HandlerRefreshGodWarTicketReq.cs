using KianaBH.GameServer.Game.GodWar;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.GodWar;

[Opcode(CmdIds.RefreshGodWarTicketReq)]
public class HandlerRefreshGodWarTicketReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.RefreshGodWarTicketReq, RefreshGodWarTicketReq.Parser.ParseFrom(data));
}
