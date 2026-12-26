using KianaBH.GameServer.Game.GodWar;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Test;

[Opcode(CmdIds.TriggerGodWarEventReq)]
public class HandlerTriggerGodWarEventReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.TriggerGodWarEventReq, TriggerGodWarEventReq.Parser.ParseFrom(data));
}
