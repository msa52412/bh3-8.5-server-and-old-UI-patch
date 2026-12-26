using KianaBH.GameServer.Game.Gacha;
using KianaBH.GameServer.Server.Packet.Send.Gacha;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Gacha;

/// <summary>可选补给选池（4716）：记录 sub_gacha_id 并回包。</summary>
[Opcode(CmdIds.ChooseOptionalGachaReq)]
public class HandlerChooseOptionalGachaReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = ChooseOptionalGachaReq.Parser.ParseFrom(data);
        var player = connection.Player!;
        await connection.SendPacket(new PacketChooseOptionalGachaRsp(GachaService.ChooseOptional(player, req)));
    }
}
