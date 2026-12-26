using KianaBH.GameServer.Server.Packet.Send.OpenWorld;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.OpenWorld;

[Opcode(CmdIds.GetOpenworldEndlessDataReq)]
public class HandlerGetOpenworldEndlessDataReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = GetOpenworldEndlessDataReq.Parser.ParseFrom(data);
        if (connection.Player == null) return;
        // 当前深渊模式以 GM 页面 / 3462 / abyss_ow.json selected_type 为准（照抄 7.0），
        // 不再按 3419 的 req.type 反向覆盖，避免客户端旧请求把 GM 切换冲掉。
        await connection.SendPacket(new PacketGetOpenworldEndlessDataRsp(connection.Player, req.Type, req.Level));
    }
}
