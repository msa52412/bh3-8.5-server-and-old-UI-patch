using KianaBH.GameServer.Game.GodWar;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Test;

[Opcode(CmdIds.SelectGodWarChallengeAvatarReq)]
public class HandlerSelectGodWarChallengeAvatarReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.SelectGodWarChallengeAvatarReq, SelectGodWarChallengeAvatarReq.Parser.ParseFrom(data));
}
