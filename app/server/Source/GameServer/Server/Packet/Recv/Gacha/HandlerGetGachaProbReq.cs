using KianaBH.GameServer.Game.Gacha;
using KianaBH.GameServer.Server.Packet.Send.Gacha;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Gacha;

/// <summary>补给概率公示（4708）：按池内 drops 权重算三段总览 + 前 50 条明细（对齐 7.0apk）。</summary>
[Opcode(CmdIds.GetGachaProbReq)]
public class HandlerGetGachaProbReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = GetGachaProbReq.Parser.ParseFrom(data);
        await connection.SendPacket(new PacketGetGachaProbRsp(GachaService.BuildProb(req.GachaType)));
    }
}
