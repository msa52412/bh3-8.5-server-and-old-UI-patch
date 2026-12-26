using KianaBH.Database;
using KianaBH.GameServer.Server.Packet.Send.Player;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Player;

/// <summary>
/// 修改玩家简介。对齐 7.0：写库后先推部分 GetMainDataRsp（TypeList=16），再回 SetSelfDescRsp。
/// </summary>
[Opcode(CmdIds.SetSelfDescReq)]
public class HandlerSetSelfDescReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = SetSelfDescReq.Parser.ParseFrom(data);
        var player = connection.Player!;
        var selfDesc = req.SelfDesc ?? string.Empty;

        if (selfDesc.Length > 128)
        {
            await connection.SendPacket(new PacketSetSelfDescRsp(SetSelfDescRsp.Types.Retcode.FormatError));
            return;
        }

        player.Data.Signature = selfDesc;
        DatabaseHelper.MarkDirty(player.Uid);

        await connection.SendPacket(new PacketGetMainDataRsp(new GetMainDataRsp
        {
            Retcode = GetMainDataRsp.Types.Retcode.Succ,
            SelfDesc = selfDesc,
            TypeList = { 16 }
        }));
        await connection.SendPacket(new PacketSetSelfDescRsp());
    }
}
