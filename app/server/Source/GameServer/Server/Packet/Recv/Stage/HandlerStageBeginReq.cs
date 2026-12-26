using KianaBH.GameServer.Game.GodWar;
using KianaBH.GameServer.Server.Packet.Send.Stage;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Stage;

[Opcode(CmdIds.StageBeginReq)]
public class HandlerStageBeginReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = StageBeginReq.Parser.ParseFrom(data);
        List<GodWarPacket> pre = new(), post = new();
        var player = connection.Player;
        if (player != null && GodWar70Realm.IsGodWarStage((int)req.StageId))
            (pre, post) = GodWar70Realm.OnStageBegin(player, (int)req.StageId, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        foreach (var p in pre) await GodWar70Net.SendPush(connection, p.CmdId, p.Fields);
        await connection.SendPacket(new PacketStageBeginRsp(req.StageId));
        foreach (var p in post) await GodWar70Net.SendPush(connection, p.CmdId, p.Fields);
    }
}
